#requires -Version 7.2
[CmdletBinding()]
param([string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts'))

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$dest = [IO.Path]::GetFullPath($OutputDirectory, $PWD.ProviderPath)
$version = ([xml](Get-Content -Raw "$root/src/MioStudio/MioStudio.csproj")).Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Unexpected version' }
$name = "MioStudio-$version-source"
$archive = Join-Path $dest "$name.zip"
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath "$archive.sha256")) { throw 'Use a fresh output directory.' }

# Only individually reviewed source files. No recursion through a developer's working tree.
$files = Get-Content -LiteralPath "$PSScriptRoot/SourceFiles.txt" -Encoding utf8
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$secrets = @(
    '(?i)(?:[a-z]:[\\/]+users[\\/]+[^\\/\s]+|/[h]ome/[^/\s]+/|/[U]sers/[^/\s]+/)',
    '-----BEGIN (?:[A-Z]+ )?PRIVATE KEY-----',
    '(?:gh[pors]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{40,}|AKIA[0-9A-Z]{16}|AIza[0-9A-Za-z_-]{35}|sk-(?:proj-)?[a-zA-Z0-9_-]{32,})',
    '(?i)(?:password|client_secret|api[_-]?key|access_token|authorization)\s*["'']?\s*[:=]\s*["''][^"''\r\n]{8,}["'']',
    '(?i)https?://[^/\s]+:[^/\s@]+@'
)
foreach ($path in $files) {
    if (!$seen.Add($path) -or $path -match '(?:^|/)(?:\.{1,2}|\.git|\.tools|bin|obj|artifacts|UserData|website|\.env[^/]*)(?:/|$)|[:\\*?]' -or
        [IO.Path]::IsPathRooted($path) -or $path -notmatch '^(?:\.gitignore|\.gitattributes|LICENSE|README(?:\.en)?\.md|THIRD_PARTY\.md|docs/editor-(?:zh|en)\.webp|licenses/[\w.-]+\.txt|(?:src|tests|build|docs)/.+\.(?:cs|csproj|xaml|props|manifest|ps1|iss|md|txt)|src/MioStudio/(?:MioStudio\.ico|packages\.lock\.json)|src/MioStudio/Assets/Wallpapers/(?:Thumbs/)?\w+\.jpg|assets/Sounds/[\w-]+\.pcm|assets/Tour/(?:cover\.jpg|camera\.png|示例工程\.(?:mp4|miopointer|miostudio)))$') {
        throw "Not an approved source path: $path"
    }
    $file = Get-Item -LiteralPath (Join-Path $root $path) -Force
    if ($file.PSIsContainer -or $file.Length -gt 95MB) { throw "Invalid source file: $path" }
    for ($parent = $file; $parent.FullName -ne $root; $parent = Get-Item -LiteralPath (Split-Path -Parent $parent.FullName) -Force) {
        if ($parent.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Linked source: $path" }
    }
    if ($file.Extension -in '.jpg','.webp','.png','.ico','.pcm','.mp4','.miopointer') { continue }
    $text = [IO.File]::ReadAllText($file.FullName)
    foreach ($pattern in $secrets) {
        if ($text -match $pattern) { throw "Inspect possible private data in $path" }
    }
}

$demo = Get-Content -LiteralPath "$root/assets/Tour/示例工程.miostudio" -Raw | ConvertFrom-Json
if ($demo.Source -cne './示例工程.mp4' -or $demo.Webcam.Replacement.Path -cne './camera.png' -or
    $demo.PointerPath -cne './示例工程.miopointer' -or $demo.Audio.Count -or $demo.Microphone -or
    $demo.Webcam.Path -or $demo.Scene.ImagePath) { throw 'Unexpected sample media' }
$stream = [IO.Compression.GZipStream]::new([IO.File]::OpenRead("$root/assets/Tour/示例工程.miopointer"), [IO.Compression.CompressionMode]::Decompress)
try {
    $bytes = [byte[]]::new(2MB)
    $length = 0
    while ($length -lt $bytes.Length) {
        $read = $stream.Read($bytes, $length, $bytes.Length - $length)
        if (!$read) { break }
        $length += $read
    }
    if ($length -eq $bytes.Length) { throw 'Oversized pointer data' }
    $track = [Text.Encoding]::UTF8.GetString($bytes,0,$length) | ConvertFrom-Json
    if ($track.Keys.Count -or $track.Taps.Count -or $track.Assets.Count) { throw 'Private sample track data' }
} finally { $stream.Dispose() }

[void][IO.Directory]::CreateDirectory($dest)
$temp = Join-Path $dest ([IO.Path]::GetRandomFileName())
try {
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($path in $files) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, (Join-Path $root $path), "$name/$path")
        }
    } finally { $zip.Dispose() }
    [IO.File]::Move($temp,$archive)
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
$digest = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
"$digest  $name.zip" | Set-Content -LiteralPath "$archive.sha256" -Encoding ascii
Write-Output "$archive ($($files.Count) files, SHA-256 $digest)"
