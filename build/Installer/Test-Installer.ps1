#Requires -Version 7.2
# Use only with the local output of Build-Installer.ps1. Never run the app or
# close an existing instance. Use the real per-user registration temporarily.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Installer,
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][string]$TestRoot
)
$ErrorActionPreference = 'Stop'
$setup = (Get-Item -LiteralPath $Installer).FullName
$base = (Resolve-Path -LiteralPath $Directory).ProviderPath
$app = (Get-Item -LiteralPath (Join-Path $base 'MioStudio.exe')).VersionInfo
$version = $app.ProductVersion.Split('+')[0]
$name = "MioStudio-$version-win-x64-setup.exe"
$digest = (Get-FileHash -LiteralPath $setup).Hash
if ([IO.Path]::GetFileName($setup) -ne $name -or
    (Get-Content -LiteralPath "$setup.sha256" -Raw).Trim() -ne "$digest  $name") {
    throw 'Unexpected installer name or digest.'
}
$meta = [Diagnostics.FileVersionInfo]::GetVersionInfo($setup)
if ($meta.FileVersion.Trim() -ne $app.FileVersion -or $meta.ProductVersion.Trim() -ne $version) {
    throw 'Setup and application version mismatch.'
}
$reader = [IO.BinaryReader]::new([IO.File]::OpenRead($setup))
try {
    $reader.BaseStream.Position = 0x3c
    $reader.BaseStream.Position = $reader.ReadInt32()
    if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) { throw 'Expected x64 PE.' }
} finally { $reader.Dispose() }

$key = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\com.miostudio.app_is1'
$registration = "HKCU:\$key"
if ((Test-Path -LiteralPath $registration) -or (Test-Path -LiteralPath "HKLM:\$key")) {
    throw 'An installed copy exists. Use another Windows account or a clean VM.'
}
$parent = [IO.Path]::GetFullPath($TestRoot, $PWD.ProviderPath)
$sandbox = Join-Path $parent ('install-' + [guid]::NewGuid().ToString('N'))
if (Test-Path -LiteralPath $sandbox) { throw 'Test folder exists.' }
$install = Join-Path $sandbox 'MioStudio 测试'
$foreign = Join-Path $sandbox 'Existing'
[IO.Directory]::CreateDirectory($foreign) | Out-Null

function Invoke-QuietSetup([string]$Program, [string]$Step, [string[]]$Options) {
    $start = [Diagnostics.ProcessStartInfo]::new($Program)
    $start.WorkingDirectory = $sandbox
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.WindowStyle = 'Hidden'
    $start.Environment['TMP'] = $sandbox
    $start.Environment['TEMP'] = $sandbox
    $common = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/LOG=$sandbox\$Step.log")
    foreach ($option in $common + $Options) { $start.ArgumentList.Add($option) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.WaitForExit()
        return $process.ExitCode
    } finally { $process.Dispose() }
}

function Assert-TestRegistration {
    $record = Get-ItemProperty -LiteralPath $registration
    if ($record.InstallLocation.TrimEnd('\') -ne $install -or $record.DisplayVersion -ne $version) {
        throw 'Unexpected installed copy. Refusing to uninstall it.'
    }
}

$options = @('/SP-', '/NOICONS', '/TASKS=', '/NOCLOSEAPPLICATIONS', '/LANG=zh')
$sentinel = [guid]::NewGuid().ToString('N')
$existing = Join-Path $foreign 'untouched.miostudio'
Set-Content -LiteralPath $existing -Value $sentinel
$exit = Invoke-QuietSetup $setup 'refuse-existing' ($options + "/DIR=$foreign")
if ($exit -eq 0 -or (Get-Content -LiteralPath $existing) -ne $sentinel -or
    (Test-Path -LiteralPath $registration) -or @(Get-ChildItem -LiteralPath $foreign -Force).Count -ne 1) {
    throw 'Existing folder protection failed.'
}
$exit = Invoke-QuietSetup $setup 'install' ($options + "/DIR=$install")
if ($exit -ne 0) { throw "Setup failed ($exit). See $sandbox\install.log" }
try {
    Assert-TestRegistration
    $published = Get-ChildItem -LiteralPath $base -File -Force -Recurse
    foreach ($file in $published) {
        $copy = Join-Path $install ([IO.Path]::GetRelativePath($base, $file.FullName))
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $copy).Hash) {
            throw "Installed payload mismatch: $($file.Name)"
        }
    }
    if (Test-Path -LiteralPath (Join-Path $install 'portable.flag')) { throw 'Wrong application profile.' }
    $profile = [IO.Directory]::CreateDirectory((Join-Path $install 'UserData')).FullName
    $keep = @("$install\个人工程.miostudio", "$profile\settings.json", "$profile\录制.mp4")
    foreach ($path in $keep) { Set-Content -LiteralPath $path -Value $sentinel }
} finally {
    Assert-TestRegistration
    $uninstall = Join-Path $install 'unins000.exe'
    $exit = Invoke-QuietSetup $uninstall 'uninstall' @()
    if ($exit -ne 0) { throw "Uninstall failed ($exit). See $sandbox\uninstall.log" }
    # A temporary helper removes the original uninstaller after it exits.
    for ($n = 0; $n -lt 80 -and (Test-Path -LiteralPath $uninstall); $n++) {
        Start-Sleep -Milliseconds 100
    }
}
if (Test-Path -LiteralPath $registration) { throw 'Registration remains after uninstall.' }
foreach ($path in $keep) {
    if ((Get-Content -LiteralPath $path) -ne $sentinel) { throw "Sentinel lost: $path" }
}
$remaining = Get-ChildItem -LiteralPath $install -Force -File -Recurse | Where-Object FullName -NotIn $keep
if ($remaining) { throw "Unexpected leftover files: $($remaining.Name -join ', ')" }
Write-Output "MioStudio $version x64: refused occupied directory, verified $($published.Count) installed files, removed registration and binaries, preserved $($keep.Count) synthetic data files. Logs: $sandbox"
