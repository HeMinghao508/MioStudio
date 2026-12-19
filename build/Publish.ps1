#requires -Version 7.2
[CmdletBinding()]
param([switch]$SkipZip, [switch]$Installer, [string]$OutputDirectory, [string]$ToolsDirectory)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = if ($OutputDirectory) { [IO.Path]::GetFullPath($OutputDirectory, $PWD.ProviderPath) } else { Join-Path $root 'artifacts' }
Push-Location $root
try {
    $dotnet = if (Test-Path '.tools/dotnet/dotnet.exe') { '.tools/dotnet/dotnet.exe' } else { 'dotnet' }
    $version = ([xml](Get-Content src/MioStudio/MioStudio.csproj -Raw)).Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
    $name = "MioStudio-$version-win-x64"
    $out = Join-Path $output $name
    $archive = "$out-portable.zip"
    $targets = @($out)
    if (!$SkipZip) { $targets += @($archive, "$archive.sha256") }
    if ($Installer) { $targets += @("$out-setup.exe", "$out-setup.exe.sha256") }
    foreach ($path in $targets) {
        if (Test-Path -LiteralPath $path) { throw "Choose a fresh output directory. Already exists: $path" }
    }

    & ./build/Get-FFmpeg.ps1
    & ./build/Get-VCRuntime.ps1
    # A clean intermediate directory also keeps a developer's old CodeView record out of the PE.
    $scratch = Join-Path $root ('.tools/publish-' + [Guid]::NewGuid().ToString('N'))
    & $dotnet publish src/MioStudio -c Release --self-contained true -r win-x64 --artifacts-path $scratch -o $out -p:RestoreLockedMode=true -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed' }
    foreach ($file in 'concrt140','msvcp140','msvcp140_1','vcruntime140','vcruntime140_1','vcomp140') {
        Copy-Item -LiteralPath ".tools/vc-runtime/$file.dll" -Destination $out
    }
    # The sample lives under assets/Tour in the repository and Tour in the app.
    foreach ($readme in 'README.md','README.en.md') {
        $text = [IO.File]::ReadAllText((Join-Path $root $readme)).Replace('](assets/Tour/cover.jpg)', '](Tour/cover.jpg)')
        [IO.File]::WriteAllText((Join-Path $out $readme), $text)
    }
    $docs = [IO.Directory]::CreateDirectory((Join-Path $out 'docs')).FullName
    foreach ($doc in 'USER_GUIDE.md','BUILD.md','motion-0.3.md','editing-0.4.md') {
        Copy-Item -LiteralPath "docs/$doc" -Destination $docs
    }
    & ./build/Verify-Distribution.ps1 -Directory $out

    if (!$SkipZip) {
        $temporary = Join-Path $scratch 'portable.zip'
        [IO.Compression.ZipFile]::CreateFromDirectory($out, $temporary, [IO.Compression.CompressionLevel]::Optimal, $true)
        $zip = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Update)
        try { [void]$zip.CreateEntry("$name/portable.flag") } finally { $zip.Dispose() }
        [IO.File]::Move($temporary, $archive)
        $digest = (Get-FileHash -LiteralPath $archive).Hash.ToLowerInvariant()
        "$digest  $name-portable.zip" | Set-Content -LiteralPath "$archive.sha256" -Encoding Ascii
        Write-Output "$archive ($digest)"
    }
    if ($Installer) {
        $params = @{Directory=$out; OutputDirectory=$output}
        if ($ToolsDirectory) { $params.ToolsDirectory = $ToolsDirectory }
        & ./build/Installer/Build-Installer.ps1 @params
    }
}
finally { Pop-Location }
