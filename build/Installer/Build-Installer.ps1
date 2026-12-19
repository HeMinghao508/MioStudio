#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$ToolsDirectory = (Join-Path $PSScriptRoot '../../.tools/installer')
)

$ErrorActionPreference = 'Stop'
$base = (Resolve-Path -LiteralPath $Directory).ProviderPath
$output = [IO.Path]::GetFullPath($OutputDirectory, $PWD.ProviderPath)
$tools = [IO.Path]::GetFullPath($ToolsDirectory, $PWD.ProviderPath)
foreach ($path in $output, $tools) {
    $relative = [IO.Path]::GetRelativePath($base, $path)
    if ($relative -ne '..' -and !$relative.StartsWith('..\') -and ![IO.Path]::IsPathRooted($relative)) {
        throw 'Installer output and tools must be outside the application directory.'
    }
}
if ($base -match '[{}]') { throw 'Use a publish path without Inno Setup braces.' }
& (Join-Path $PSScriptRoot '../Verify-Distribution.ps1') -Directory $base -Quiet
if (Test-Path -LiteralPath (Join-Path $base 'portable.flag')) {
    throw 'The installed version must not use a portable profile.'
}
if (Get-ChildItem -LiteralPath $base -Recurse -Force -Attributes ReparsePoint | Select-Object -First 1) {
    throw 'The installer payload cannot include links or junctions.'
}
$app = (Get-Item -LiteralPath (Join-Path $base 'MioStudio.exe')).VersionInfo
$version = $app.ProductVersion.Split('+')[0]
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $app.FileVersion -ne "$version.0") {
    throw 'Unexpected MioStudio product/file version.'
}
$name = "MioStudio-$version-win-x64-setup.exe"
$target = Join-Path $output $name
if ((Test-Path -LiteralPath $target) -or (Test-Path -LiteralPath "$target.sha256")) {
    throw 'Output already exists. Choose a new output directory.'
}

# Pinned upstream compiler. Extract to a fresh portable directory to avoid
# trusting cached DLLs or changing file associations on the build machine.
$url = 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
$hash = '8A5A6711C3766A6E5FB74F280BA0E3551E719CE94538D901FDBD1F8F9920B3F0'
$archive = Join-Path $tools 'innosetup-7.1.1-x64.exe'
$stage = Join-Path $tools ("stage-" + [guid]::NewGuid().ToString('N'))
$compiler = Join-Path $stage 'is'
[IO.Directory]::CreateDirectory($stage) | Out-Null
if (!(Test-Path -LiteralPath $archive -PathType Leaf)) {
    $partial = Join-Path $stage 'download.part'
    Invoke-WebRequest -Uri $url -OutFile $partial -TimeoutSec 180
    if ((Get-FileHash -LiteralPath $partial).Hash -ne $hash) { throw 'Inno Setup download hash mismatch.' }
    [IO.File]::Move($partial, $archive)
}
if ((Get-FileHash -LiteralPath $archive).Hash -ne $hash) { throw 'Inno Setup compiler cache hash mismatch.' }
$signature = Get-AuthenticodeSignature -LiteralPath $archive
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.GetNameInfo('SimpleName', $false) -ne 'Pyrsys B.V.') {
    throw 'Inno Setup publisher verification failed.'
}

function Invoke-SetupTool([string]$File, [string[]]$Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new($File)
    $start.WorkingDirectory = $stage
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = 'Hidden'
    $start.Environment['TEMP'] = $stage
    $start.Environment['TMP'] = $stage
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) { throw "Installer tool failed ($($process.ExitCode)): $File" }
    } finally { $process.Dispose() }
}

Invoke-SetupTool $archive @('/PORTABLE=1', '/CURRENTUSER', '/VERYSILENT', '/SP-', '/SUPPRESSMSGBOXES',
    '/NORESTART', '/NOCLOSEAPPLICATIONS', '/NOICONS', '/TASKS=', "/DIR=$compiler")
Invoke-SetupTool (Join-Path $compiler 'ISCC.exe') @('/Q', "/O$stage", "/DPayload=$base",
    "/DRelease=$version", (Join-Path $PSScriptRoot 'MioStudio.iss'))
$built = Get-Item -LiteralPath (Join-Path $stage $name)
# Inno Setup pads its text resources with spaces.
if ($built.VersionInfo.ProductVersion.Trim() -ne $version -or $built.VersionInfo.FileVersion.Trim() -ne $app.FileVersion) {
    throw 'Installer version mismatch.'
}
$digest = (Get-FileHash -LiteralPath $built.FullName).Hash.ToLowerInvariant()
[IO.Directory]::CreateDirectory($output) | Out-Null
[IO.File]::Move($built.FullName, $target)
"$digest  $name" | Set-Content -LiteralPath "$target.sha256" -Encoding ascii
Write-Output $target
