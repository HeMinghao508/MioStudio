#requires -Version 7.0
# App-local x64 runtime, Visual Studio 2026 stable, 14.53.37101.0.
# https://learn.microsoft.com/en-us/visualstudio/releases/2026/redistribution
# Distributors must have the applicable Visual Studio license. Keep these DLLs unmodified.
[CmdletBinding()]
param([ValidateNotNullOrEmpty()][string]$VerifyDirectory)

$ErrorActionPreference = 'Stop'
$hashes = [ordered]@{
    'concrt140.dll'      = '076ae915018379512b49525f8923edf8e387525e96be3d0e6bc5d0ee72228427'
    'msvcp140.dll'       = '4dba8c2b637f2da60c84e48af62404afd2744b25157b1b966e678627d5097f01'
    'msvcp140_1.dll'     = '171c2f6c23a3937494cf21b0f774b165bc3071ad2cac2686386852b8f16c150e'
    'vcruntime140.dll'   = '1d2d871e4333b7f820c06a90b5a59061c285e8ce37f38f1688c535e824f9d62f'
    'vcruntime140_1.dll' = '635bb03b77bf75686a337f78aad38d6f94c74b7bcfc6fb389816e95f9bd97d47'
    'vcomp140.dll'       = '3d2a3d720538857006dc426ccc59e1454520cbdf091fcefc9a9d394f0ad32a88'
}

function Assert-VCRuntimeFiles([string]$Directory) {
    foreach ($name in $hashes.Keys) {
        $file = Join-Path $Directory $name
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing VC++ runtime file $name" }
        if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $hashes[$name]) {
            throw "VC++ runtime SHA-256 mismatch for $name"
        }
    }
}

# Verification never creates directories, performs a network request or repairs files.
if ($PSBoundParameters.ContainsKey('VerifyDirectory')) {
    Assert-VCRuntimeFiles $VerifyDirectory
    return
}

$cache = Join-Path (Split-Path -Parent $PSScriptRoot) '.tools/vc-runtime'
try {
    Assert-VCRuntimeFiles $cache
    return
} catch {
    Write-Verbose "Refreshing the VC++ runtime cache. $_"
}

$sha256 = 'c8e576595e76c04bbba7ebe3e37a8312ae16ec1280c368a8c0df650ed110366a'
$url = "https://download.visualstudio.microsoft.com/download/pr/445e601d-e571-4267-8470-4d36c88c1105/$sha256/Microsoft.VC.14.53.CRT.Redist.X64.base.vsix"
$prefix = 'Contents/VC/Redist/MSVC/14.53/x64/Microsoft.VC145'
New-Item -ItemType Directory -Path $cache -Force | Out-Null
$archive = Join-Path $cache ([System.IO.Path]::GetRandomFileName())
$temporary = Join-Path $cache ([System.IO.Path]::GetRandomFileName())
try {
    & curl.exe --disable --fail --show-error --silent --location --retry 3 --proto '=https' --max-filesize 3437545 --output $archive $url
    if ($LASTEXITCODE -ne 0) { throw 'Could not download the Microsoft VC++ runtime package' }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sha256) {
        throw 'Microsoft VC++ runtime package SHA-256 mismatch'
    }
    $zip = [System.IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($name in $hashes.Keys) {
            $group = if ($name -eq 'vcomp140.dll') { 'OpenMP' } else { 'CRT' }
            $entry = $zip.GetEntry("$prefix.$group/$name")
            if (!$entry -or $entry.Length -gt 2MB) { throw "Invalid VC++ runtime entry $name" }
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $temporary)
            if ((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $hashes[$name]) {
                throw "VC++ runtime SHA-256 mismatch for $name"
            }
            [System.IO.File]::Move($temporary, (Join-Path $cache $name), $true)
        }
    } finally { $zip.Dispose() }
} finally {
    [System.IO.File]::Delete($temporary)
    [System.IO.File]::Delete($archive)
}
Assert-VCRuntimeFiles $cache
