using System.Runtime.InteropServices;
using TerraFX.Interop.DirectX;
using static TerraFX.Interop.DirectX.DirectX;

namespace MioStudio.Rendering;

// The only shader input is this built-in program. No file access, macros,
// includes or runtime-generated source. Integer math matches ShutterFilter.
internal static unsafe class ShutterShader
{
    private static ReadOnlySpan<byte> Source => """
        Texture2D<uint4> image : register(t0);
        Texture2D<uint2> maps : register(t1);
        RWTexture2D<uint4> result : register(u0);

        int4 sampleAt(uint x, uint y)
        {
            uint2 pos = uint2(x, y) & 65535;
            int wx = x >> 16, wy = y >> 16;
            int4 a = image[pos] * (64 - wx) + image[pos + uint2(1,0)] * wx;
            int4 b = image[pos + uint2(0,1)] * (64 - wx) + image[pos + uint2(1,1)] * wx;
            return a + (((b - a) * wy + 16384) >> 15);
        }

        [numthreads(16,16,1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            uint w, h;
            image.GetDimensions(w, h);
            if (id.x >= w || id.y >= h) return;
            uint2 x = maps[uint2(id.x, 0)], y = maps[uint2(id.y, 1)];
            int4 sum = sampleAt(x.x, y.x) + sampleAt(x.y, y.y);
            result[id.xy] = (sum + 63 + ((sum >> 7) & 1)) >> 7;
        }
        """u8;

    internal static ID3D11ComputeShader* Create(ID3D11Device* device)
    {
        ID3DBlob* code = null;
        ID3DBlob* errors = null;
        try
        {
            fixed (byte* text = Source, entry = "main"u8, target = "cs_5_0"u8)
            {
                var status = D3DCompile(text, (nuint)Source.Length, null, null, null,
                    (sbyte*)entry, (sbyte*)target, 0, 0, &code, &errors);
                if (status.FAILED)
                    throw new InvalidOperationException(errors == null ? "Cannot compile camera shutter." :
                        Marshal.PtrToStringAnsi((nint)errors->GetBufferPointer()));
            }
            ID3D11ComputeShader* shader;
            Marshal.ThrowExceptionForHR(device->CreateComputeShader(code->GetBufferPointer(),
                code->GetBufferSize(), null, &shader));
            return shader;
        }
        finally
        {
            if (code != null) code->Release();
            if (errors != null) errors->Release();
        }
    }
}
