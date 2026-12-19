# Comparable source inventory for a clean checkout or a pre-change snapshot.
param([string]$Directory = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $Directory).ProviderPath
$files = @(
    Get-ChildItem -LiteralPath $root -File -Force | Where-Object { $_.Extension -eq '.md' -or $_.Name -eq '.gitignore' }
    foreach ($folder in 'src','tests','assets','build','docs','licenses') {
        Get-ChildItem -LiteralPath (Join-Path $root $folder) -File -Recurse |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' -and $_.Name -notlike '*_wpftmp.csproj' }
    }
)
$code = foreach ($file in $files) {
    if ($file.Extension -in '.cs','.xaml','.ps1') {
        $name = [IO.Path]::GetRelativePath($root, $file.FullName)
        [pscustomobject]@{ Name = $name; Area = ($name -split '[\\/]')[0]; Lines = [IO.File]::ReadAllLines($file.FullName).Length }
    }
}
$app = @($code | Where-Object Area -eq 'src')
$tests = @($code | Where-Object Area -eq 'tests')
$longest = $app | Sort-Object Lines -Descending | Select-Object -First 1
$lock = Get-Content -LiteralPath (Join-Path $root 'src/MioStudio/packages.lock.json') -Raw | ConvertFrom-Json
$packages = foreach ($target in $lock.dependencies.PSObject.Properties) {
    foreach ($package in $target.Value.PSObject.Properties) {
        [pscustomobject]@{ Name = $package.Name; Kind = $package.Value.type }
    }
}
[pscustomobject]@{
    Files = $files.Count
    Bytes = ($files | Measure-Object Length -Sum).Sum
    CodeFiles = $code.Count
    PhysicalLines = ($code | Measure-Object Lines -Sum).Sum
    AppFiles = $app.Count
    AppLines = ($app | Measure-Object Lines -Sum).Sum
    LongestAppFile = $longest.Name
    LongestAppLines = $longest.Lines
    TestFiles = $tests.Count
    TestLines = ($tests | Measure-Object Lines -Sum).Sum
    DirectPackages = @($packages | Where-Object Kind -eq Direct | Sort-Object Name -Unique).Count
    TransitivePackages = @($packages | Where-Object Kind -eq Transitive | Sort-Object Name -Unique).Count
}
