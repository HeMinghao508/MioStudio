# Extract the unmodified, standalone GPLv3 programs (not linked into MioStudio).
# This script is intentionally pinned. Never execute an unverified download.
$ErrorActionPreference = 'Stop'
$cache = Join-Path (Split-Path -Parent $PSScriptRoot) '.tools'
$destination = Join-Path $cache 'ffmpeg'
$archive = Join-Path $cache 'ffmpeg-9.1.zip'
$folder = 'ffmpeg-9.1-essentials_build'
$url = "https://www.gyan.dev/ffmpeg/builds/packages/$folder.zip"
$sha256 = 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
if (Test-Path -LiteralPath (Join-Path $destination 'SOURCE.txt')) {
    try {
        & "$PSScriptRoot/Verify-Distribution.ps1" -Directory $destination -FFmpegOnly -Quiet
        return
    }
    catch { Write-Verbose "Refreshing the FFmpeg cache. $_" }
}
if (!(Test-Path -LiteralPath $archive) -or (Get-FileHash -LiteralPath $archive).Hash -ne $sha256) {
    & curl.exe --fail --show-error --location --retry 3 --proto '=https' --output $archive $url
    if ($LASTEXITCODE -ne 0) { throw 'Could not download FFmpeg' }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $sha256) { throw 'FFmpeg SHA-256 mismatch' }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
try {
    foreach ($relative in 'bin/ffmpeg.exe', 'bin/ffprobe.exe', 'LICENSE', 'README.txt') {
        $entry = $zip.GetEntry("$folder/$relative")
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $destination $entry.Name), $true)
    }
}
finally { $zip.Dispose() }
@"
FFmpeg 9.1 essentials, Windows x64, by Gyan Doshi. GPLv3, see LICENSE.
Unmodified ffmpeg.exe and ffprobe.exe are invoked only as standalone programs.
Build and third-party component information: https://www.gyan.dev/ffmpeg/builds/
Upstream source: https://github.com/FFmpeg/FFmpeg/tree/74e4393595
Package: $url
SHA-256: $sha256
"@ | Set-Content -LiteralPath (Join-Path $destination 'SOURCE.txt') -Encoding ASCII
& "$PSScriptRoot/Verify-Distribution.ps1" -Directory $destination -FFmpegOnly -Quiet
