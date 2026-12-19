using System.Runtime.InteropServices;
using SkiaSharp;
using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;
using static TerraFX.Interop.DirectX.DirectX;
using static TerraFX.Interop.DirectX.D3D11_BIND_FLAG;
using static TerraFX.Interop.DirectX.DXGI_FORMAT;

namespace MioStudio.Rendering;

// One immediate context per sequential renderer. Upload the scene once,
// ping-pong the entire exposure on the GPU and read the final pass once.
// The caller's original raster remains intact until Map has succeeded.
internal sealed unsafe class GpuShutter : IDisposable
{
    private ID3D11Device* _device;
    private IDXGIAdapter3* _adapter;
    private ID3D11DeviceContext* _context;
    private ID3D11ComputeShader* _shader;
    private Texture _first, _second, _readback, _lookup;
    private uint[] _coordinates = [];
    private int _width, _height;

    // Limit concurrent reservations (typically editor + export). Never queue a
    // render behind a busy GPU owner or a closing editor.
    private static int _owners;
    private bool _reserved;
    private GpuShutter() { }

    internal static GpuShutter? TryReserve()
    {
        if (Interlocked.Increment(ref _owners) > 2)
        {
            Interlocked.Decrement(ref _owners);
            return null;
        }
        return new GpuShutter { _reserved = true };
    }

    internal void Initialize()
    {
        if (!_reserved || _device != null) throw new InvalidOperationException();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134))
            throw new PlatformNotSupportedException();
        IDXGIFactory6* factory = null;
        IDXGIAdapter3* adapter = null;
        try
        {
            var factoryId = IID.IID_IDXGIFactory6;
            var adapterId = IID.IID_IDXGIAdapter3;
            Marshal.ThrowExceptionForHR(CreateDXGIFactory1(&factoryId, (void**)&factory));
            Marshal.ThrowExceptionForHR(factory->EnumAdapterByGpuPreference(0,
                DXGI_GPU_PREFERENCE.DXGI_GPU_PREFERENCE_HIGH_PERFORMANCE, &adapterId, (void**)&adapter));
            DXGI_ADAPTER_DESC desc;
            Marshal.ThrowExceptionForHR(adapter->GetDesc(&desc));
            // Shared-memory GPUs keep the CPU implementation. Avoid virtual
            // software adapters and allocating large textures on low-VRAM GPUs.
            if (desc.DedicatedVideoMemory < 1024u * 1024 * 1024)
                throw new NotSupportedException("No suitable dedicated adapter.");
            var level = D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0;
            ID3D11Device* device;
            ID3D11DeviceContext* context;
            Marshal.ThrowExceptionForHR(D3D11CreateDevice((IDXGIAdapter*)adapter, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_UNKNOWN,
                default, 0, &level, 1, D3D11.D3D11_SDK_VERSION, &device, null, &context));
            _device = device;
            _context = context;
            _shader = ShutterShader.Create(device);
            _adapter = adapter;
            adapter = null;
        }
        finally
        {
            if (adapter != null) adapter->Release();
            if (factory != null) factory->Release();
        }
    }

    private struct Texture
    {
        internal ID3D11Texture2D* Data;
        internal ID3D11ShaderResourceView* Input;
        internal ID3D11UnorderedAccessView* Output;

        internal static Texture Create(ID3D11Device* device, int width, int height,
            D3D11_BIND_FLAG bind, DXGI_FORMAT format = DXGI_FORMAT_R8G8B8A8_UINT)
        {
            D3D11_TEXTURE2D_DESC desc = new()
            {
                Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1,
                Format = format, BindFlags = (uint)bind, SampleDesc = new() { Count = 1 }
            };
            if (bind == 0)
            {
                desc.Usage = D3D11_USAGE.D3D11_USAGE_STAGING;
                desc.CPUAccessFlags = (uint)D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ;
            }
            Texture texture = default;
            try
            {
                Marshal.ThrowExceptionForHR(device->CreateTexture2D(&desc, null, &texture.Data));
                var resource = (ID3D11Resource*)texture.Data;
                if ((bind & D3D11_BIND_SHADER_RESOURCE) != 0)
                    Marshal.ThrowExceptionForHR(device->CreateShaderResourceView(resource, null, &texture.Input));
                if ((bind & D3D11_BIND_UNORDERED_ACCESS) != 0)
                    Marshal.ThrowExceptionForHR(device->CreateUnorderedAccessView(resource, null, &texture.Output));
                return texture;
            }
            catch { texture.Release(); throw; }
        }

        internal void Release()
        {
            if (Output != null) Output->Release();
            if (Input != null) Input->Release();
            if (Data != null) Data->Release();
            this = default;
        }
    }

    private void Resize(int width, int height)
    {
        if (_width == width && _height == height) return;
        ReleaseTextures();
        // Ask WDDM about this process's allowance before committing textures.
        // Reserve headroom for the upload in addition to both working images.
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134)) throw new PlatformNotSupportedException();
        DXGI_QUERY_VIDEO_MEMORY_INFO memory;
        Marshal.ThrowExceptionForHR(_adapter->QueryVideoMemoryInfo(0,
            DXGI_MEMORY_SEGMENT_GROUP.DXGI_MEMORY_SEGMENT_GROUP_LOCAL, &memory));
        if (!FitsBudget(width, height, memory.Budget, memory.CurrentUsage))
            throw new InvalidOperationException("Insufficient local video memory budget.");
        const D3D11_BIND_FLAG both = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_UNORDERED_ACCESS;
        _first = Texture.Create(_device, width, height, both);
        _second = Texture.Create(_device, width, height, both);
        _readback = Texture.Create(_device, width, height, 0);
        int edge = Math.Max(width, height);
        _lookup = Texture.Create(_device, edge, 2, D3D11_BIND_SHADER_RESOURCE, DXGI_FORMAT_R32G32_UINT);
        _coordinates = new uint[4 * edge];
        _width = width;
        _height = height;
    }

    internal void Apply(SKBitmap source, SKBitmap target, ReadOnlySpan<ExposurePass> passes)
    {
        ObjectDisposedException.ThrowIf(_device == null, this);
        int width = source.Width, height = source.Height;
        if (width < 2 || height < 2 || width > 8192 || height > 8192 || width * height > MaxPixels ||
            width != target.Width || height != target.Height || source.BytesPerPixel != 4 || target.BytesPerPixel != 4 ||
            source.GetPixels() == 0 || target.GetPixels() == 0 || target.IsImmutable || passes.IsEmpty)
            throw new ArgumentException("Invalid shutter buffers or exposure.");
        Resize(width, height);
        var src = _first;
        var dst = _second;
        var c = _context;
        c->UpdateSubresource((ID3D11Resource*)src.Data, 0, null, (void*)source.GetPixels(), (uint)source.RowBytes, 0);
        GC.KeepAlive(source);
        c->CSSetShader(_shader, null, 0);
        var map = _lookup.Input;
        c->CSSetShaderResources(1, 1, &map);
        ID3D11UnorderedAccessView* unbound = null;
        foreach (var pass in passes)
        {
            ShutterFilter.Coordinates(_coordinates, width, height, pass.Past, pass.Future);
            fixed (uint* data = _coordinates)
                c->UpdateSubresource((ID3D11Resource*)_lookup.Data, 0, null, data, (uint)_coordinates.Length * 2, 0);
            c->CSSetShaderResources(0, 1, &src.Input);
            c->CSSetUnorderedAccessViews(0, 1, &dst.Output, null);
            c->Dispatch((uint)(width + 15) / 16, (uint)(height + 15) / 16, 1);
            c->CSSetUnorderedAccessViews(0, 1, &unbound, null);
            (src, dst) = (dst, src);
        }
        var staging = (ID3D11Resource*)_readback.Data;
        c->CopyResource(staging, (ID3D11Resource*)src.Data);
        D3D11_MAPPED_SUBRESOURCE mapped;
        Marshal.ThrowExceptionForHR(c->Map(staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped));
        try
        {
            int stride = (int)mapped.RowPitch;
            var pixels = target.GetPixelSpan();
            if (stride == width * 4 && stride == target.RowBytes)
                new ReadOnlySpan<byte>(mapped.pData, stride * height).CopyTo(pixels);
            else
                for (int y = 0; y < height; y++)
                    new ReadOnlySpan<byte>((byte*)mapped.pData + stride * y, width * 4).CopyTo(pixels[(target.RowBytes * y)..]);
            target.NotifyPixelsChanged();
        }
        finally { c->Unmap(staging, 0); }
        GC.KeepAlive(this);
    }

    internal const int MaxPixels = 8_388_608;

    internal static bool FitsBudget(int width, int height, ulong budget, ulong used) =>
        used < budget && budget - used >= (ulong)width * (ulong)height * 12 + 32 * 1024 * 1024;

    internal void ReleaseTextures()
    {
        if (_first.Data == null) return;
        if (_context != null) _context->ClearState();
        _first.Release();
        _second.Release();
        _readback.Release();
        _lookup.Release();
        // Direct3D defers destruction. Submit the unbinds on resize/idle,
        // even when this was the last animated frame in a paused editor.
        if (_context != null) _context->Flush();
        _width = _height = 0;
        _coordinates = [];
    }

    public void Dispose()
    {
        ReleaseTextures();
        if (_shader != null) { _shader->Release(); _shader = null; }
        if (_context != null) { _context->Release(); _context = null; }
        if (_device != null) { _device->Release(); _device = null; }
        if (_adapter != null) { ((IUnknown*)_adapter)->Release(); _adapter = null; }
        if (_reserved) { Interlocked.Decrement(ref _owners); _reserved = false; }
        GC.SuppressFinalize(this);
    }

    ~GpuShutter() => Dispose();
}
