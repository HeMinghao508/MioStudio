# Read-only check. Use -FFmpegOnly with the codec folder rather than the application folder.
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Directory,
    [switch]$FFmpegOnly,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$base = (Resolve-Path -LiteralPath $Directory).ProviderPath
$tools = if ($FFmpegOnly) { $base } else { Join-Path $base 'ffmpeg' }

function Assert-MioFileHash([string]$File, [string]$Expected) {
    if (!(Test-Path -LiteralPath $File -PathType Leaf)) { throw "Missing file: $File" }
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $File).Hash -ne $Expected) {
        throw "SHA-256 mismatch: $File"
    }
}

# Hash the unmodified members of the verified FFmpeg 9.1 essentials archive.
# A valid ZIP alone does not attest to files left in a cache by a previous run.
$members = @{
    'ffmpeg.exe'  = 'ED8F66CB877087A96F5BBB40A2944F0E764F2AD8870D5CB647360D912E62BC07'
    'ffprobe.exe' = 'DF0199F606FAA88E9AD192732A7C3987ACFB647663534C297772E17730611A08'
    'LICENSE'     = '8CEB4B9EE5ADEDDE47B31E975C1D90C73AD27B6B165A1DCD80C7C545EB65B903'
    'README.txt'  = '693A04EB542211FCEB84169B073578311C0FED751D716FF90806E0818C71E780'
}
foreach ($member in $members.GetEnumerator()) {
    Assert-MioFileHash (Join-Path $tools $member.Key) $member.Value
}
$source = Get-Content -LiteralPath (Join-Path $tools 'SOURCE.txt') -Encoding UTF8
foreach ($line in @(
    'Upstream source: https://github.com/FFmpeg/FFmpeg/tree/74e4393595',
    'Package: https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip',
    'SHA-256: b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
)) {
    if ($source -notcontains $line) { throw "Missing or outdated FFmpeg SOURCE.txt entry: $line" }
}

if (!$FFmpegOnly) {
    & "$PSScriptRoot/Get-VCRuntime.ps1" -VerifyDirectory $base
    $version = ([xml](Get-Content -Raw "$root/src/MioStudio/MioStudio.csproj")).Project.PropertyGroup.Version
    $identity = ([xml](Get-Content -Raw "$root/src/MioStudio/app.manifest")).assembly.assemblyIdentity
    if ($identity.version -ne "$version.0") { throw 'Manifest version does not match the application.' }
    foreach ($file in 'MioStudio.exe','MioStudio.dll') {
        $binary = Get-Item -LiteralPath (Join-Path $base $file)
        $info = $binary.VersionInfo
        if ($info.ProductVersion -ne $version -or $info.FileVersion -ne "$version.0" -or
            $info.ProductName -ne 'MioStudio' -or $info.CompanyName -ne 'He Mio') { throw "Incorrect version information in $file" }
        $reader = [Reflection.PortableExecutable.PEReader]::new($binary.OpenRead())
        try {
            if ($reader.PEHeaders.CoffHeader.Machine -ne 'Amd64') { throw "Expected x64 in $file" }
            foreach ($record in $reader.ReadDebugDirectory()) {
                if ($record.Type -ne 'CodeView') { continue }
                $debugPath = $reader.ReadCodeViewDebugDirectoryData($record).Path
                # Microsoft ships its own build-agent path in the native SDK apphost.
                if ($file -eq 'MioStudio.exe' -and $debugPath -match '^C:\\a\\_work\\\d+\\s\\src\\runtime\\artifacts\\obj\\win-x64\.Release\\corehost\\apphost\\standalone\\apphost\.pdb$') { continue }
                if ([IO.Path]::IsPathRooted($debugPath)) {
                    throw "Absolute debug path in $file"
                }
            }
        } finally { $reader.Dispose() }
    }
    foreach ($file in 'hostfxr.dll','coreclr.dll','PresentationFramework.dll','ScreenRecorderLib.dll','NWaves.dll',
        'libSkiaSharp.dll','runtimes/win-x64/whisper.dll','MioStudio.runtimeconfig.json') {
        if (!(Test-Path -LiteralPath (Join-Path $base $file) -PathType Leaf)) { throw "Missing $file" }
    }
    $documents = @('README.md','README.en.md','LICENSE','docs/USER_GUIDE.md','docs/BUILD.md','docs/motion-0.3.md','docs/editing-0.4.md')
    foreach ($file in $documents) {
        if ($file -in 'README.md','README.en.md') {
            $expected = [IO.File]::ReadAllText((Join-Path $root $file)).Replace('](assets/Tour/cover.jpg)', '](Tour/cover.jpg)')
            $hash = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($expected))
            Assert-MioFileHash (Join-Path $base $file) ([Convert]::ToHexString($hash))
            continue
        }
        Assert-MioFileHash (Join-Path $base $file) (Get-FileHash -LiteralPath (Join-Path $root $file)).Hash
    }
    $interop = Join-Path $base 'TerraFX.Interop.Windows.dll'
    Assert-MioFileHash $interop 'BD40445EBECE5AA98EEF4C625C168E434B703041E43BC5D492B7687F92ABE2FC'
    $dependencies = Get-Content -LiteralPath (Join-Path $base 'MioStudio.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $package = ([xml](Get-Content -Raw (Join-Path $root 'src/MioStudio/Directory.Packages.props'))).Project.ItemGroup.PackageVersion |
        Where-Object Include -eq 'TerraFX.Interop.Windows'
    if (!$package -or !$dependencies.libraries.Contains("TerraFX.Interop.Windows/$($package.Version)")) {
        throw 'Unexpected Direct3D binding version.'
    }
    $inference = @{
        'Microsoft.ML.OnnxRuntime.dll' = 'E05BC3AF19364B5CB8DA143A3E0F295E1A277F035DB52DF6AA3FDA3CE4202158'
        'onnxruntime.dll' = '348C3D29D6995EEE37E3451825EADDB7EA7400BE3AFDA6CA2286B12BC775F042'
        'onnxruntime_providers_shared.dll' = '6CAF57AC07C9CF72FB4E73C5BB0FE156F02DD60BBBD7385530C9A5654F10F950'
        'System.Numerics.Tensors.dll' = '9D96DC759FDB54CBC3C26EE65CFD78FF32E3745F418119CC0811E63D3F29ECB9'
    }
    foreach ($item in $inference.GetEnumerator()) {
        Assert-MioFileHash (Join-Path $base $item.Key) $item.Value
    }
    $tour = @('cover.jpg','camera.png','示例工程.miopointer','示例工程.miostudio','示例工程.mp4')
    foreach ($item in $tour) {
        $original = Join-Path (Join-Path $root 'assets/Tour') $item
        Assert-MioFileHash (Join-Path (Join-Path $base 'Tour') $item) (Get-FileHash -LiteralPath $original).Hash
    }
    # Use the notice links as the inventory. A missing original, a dangling
    # link and a modified or omitted copy in the output must all fail.
    $notice = Join-Path $root 'THIRD_PARTY.md'
    Assert-MioFileHash (Join-Path $base 'THIRD_PARTY.md') (Get-FileHash -LiteralPath $notice).Hash
    $markdown = Get-Content -LiteralPath $notice -Raw -Encoding UTF8
    $links = [regex]::Matches($markdown, '\]\((licenses/[\w.-]+\.txt)\)')
    if (!$links.Count) { throw 'THIRD_PARTY.md has no license links.' }
    $files = @($links | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
    foreach ($file in $files) {
        $original = Get-Item -LiteralPath (Join-Path $root $file)
        if (!$original.Length) { throw "Empty notice: $file" }
        Assert-MioFileHash (Join-Path $base $file) (Get-FileHash -LiteralPath $original.FullName).Hash
    }
    foreach ($item in Get-ChildItem -LiteralPath (Join-Path $root 'licenses') -File -Filter '*.txt') {
        if ($files -notcontains "licenses/$($item.Name)") { throw "Unlisted notice: $($item.Name)" }
    }
    $allowed = $documents + $files + @($tour | ForEach-Object { "Tour/$_" }) + @(
        'ffmpeg/ffmpeg.exe','ffmpeg/ffprobe.exe','ffmpeg/LICENSE','ffmpeg/README.txt','ffmpeg/SOURCE.txt',
        'THIRD_PARTY.md','MioStudio.exe','createdump.exe','MioStudio.deps.json','MioStudio.runtimeconfig.json',
        'concrt140.dll','msvcp140.dll','msvcp140_1.dll','vcruntime140.dll','vcruntime140_1.dll','vcomp140.dll',
        'runtimes/win-x64/ggml-base-whisper.dll','runtimes/win-x64/ggml-cpu-whisper.dll',
        'runtimes/win-x64/ggml-whisper.dll','runtimes/win-x64/whisper.dll')
    foreach ($package in $dependencies.targets[$dependencies.runtimeTarget.name].psbase.Values) {
        foreach ($kind in 'runtime','native','resources') {
            foreach ($path in $package[$kind].psbase.Keys) {
                if ($path -like '*.dll') {
                    $allowed += if ($path -like 'zh-Hans/*') { $path } else { [IO.Path]::GetFileName($path) }
                }
            }
        }
    }
    # Localized WPF satellites are not enumerated in the self-contained deps.json.
    foreach ($dll in 'PresentationCore','PresentationFramework','PresentationUI','ReachFramework',
        'System.Windows.Controls.Ribbon','System.Windows.Input.Manipulations','System.Xaml','UIAutomationClient',
        'UIAutomationClientSideProviders','UIAutomationProvider','UIAutomationTypes','WindowsBase') {
        $allowed += "zh-Hans/$dll.resources.dll"
    }
    foreach ($entry in Get-ChildItem -LiteralPath $base -Force -Recurse) {
        $path = [IO.Path]::GetRelativePath($base, $entry.FullName).Replace('\','/')
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Link in package: $path" }
        if ($entry.PSIsContainer) {
            if ($path -notin @('docs','Tour','licenses','ffmpeg','runtimes','runtimes/win-x64','zh-Hans')) { throw "Unexpected folder: $path" }
        } elseif ($path -notin $allowed -and !($path -eq 'portable.flag' -and !$entry.Length)) {
            throw "Unexpected file in distribution: $path"
        }
    }
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $base 'MioStudio.dll')))
    $count = 0
    foreach ($resource in $assembly.GetManifestResourceNames()) {
        if ($resource -eq 'MioStudio.g.resources') { continue }
        $original = switch -Regex ($resource) {
            '^MioStudio\.Wallpapers\.(\w+\.jpg)$' { "src/MioStudio/Assets/Wallpapers/$($Matches[1])" }
            '^MioStudio\.Thumbs\.(\w+\.jpg)$' { "src/MioStudio/Assets/Wallpapers/Thumbs/$($Matches[1])" }
            '^MioStudio\.Sounds\.([\w-]+\.pcm)$' { "assets/Sounds/$($Matches[1])" }
            default { throw "Unexpected resource: $resource" }
        }
        $stream = $assembly.GetManifestResourceStream($resource)
        try { $actual = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
        Assert-MioFileHash (Join-Path $root $original) $actual
        $count++
    }
    if ($count -ne 28) { throw 'Expected 10 backgrounds, 10 thumbnails and 8 sounds.' }
    if (!$Quiet) { Write-Output "Verified x64 version $version, embedded resources, sample and $($files.Count) license files." }
}
if (!$Quiet) { Write-Output 'Verified FFmpeg tools, license, build notes and source references.' }
