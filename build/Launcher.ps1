$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ '/out:启动 MioStudio.exe' /win32icon:src\MioStudio\MioStudio.ico build\Launcher.cs
    if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed' }
}
finally { Pop-Location }
