param([switch]$Capture, [switch]$Stress, [switch]$ExportTour)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $dotnet = if (Test-Path '.tools/dotnet/dotnet.exe') { '.tools/dotnet/dotnet.exe' } else { 'dotnet' }
    & ./build/Get-FFmpeg.ps1
    function Invoke-MioCheck([string]$Project,[string[]]$Extra = @()) {
        & $dotnet run -c Release --project "tests/$Project" -- @Extra
        if ($LASTEXITCODE -ne 0) { throw "$Project failed, exit code $LASTEXITCODE" }
    }
    Invoke-MioCheck CoreTests
    Invoke-MioCheck RenderingTests
    Invoke-MioCheck PointerTests
    Invoke-MioCheck TimelineTests
    Invoke-MioCheck MenuTests
    Invoke-MioCheck CameraTests
    Invoke-MioCheck CaptureSmoke @('--synthetic-mic')
    Invoke-MioCheck CaptureSmoke @('--hud-only')
    if ($Capture) { Invoke-MioCheck CaptureSmoke }
    Invoke-MioCheck MediaSmoke @('--cuts')
    Invoke-MioCheck UiSmoke @('--sample-project')
    Invoke-MioCheck StudioTour
    Invoke-MioCheck UiSmoke @('--preview')
    Invoke-MioCheck UiSmoke @('--speech')
    Invoke-MioCheck UiSmoke @('--speech-cut')
    Invoke-MioCheck UiSmoke @('--modules')
    Invoke-MioCheck UiSmoke @('--recording-start')
    Invoke-MioCheck UiSmoke @('--key-display')
    Invoke-MioCheck UiSmoke @('--sliders')
    Invoke-MioCheck UiSmoke @('--cards')
    Invoke-MioCheck UiSmoke @('--voice')
    Invoke-MioCheck UiSmoke @('--lighting')
    Invoke-MioCheck UiSmoke @('--edits')
    Invoke-MioCheck UiSmoke @('--presets')
    Invoke-MioCheck UiSmoke @('--presets','--legacy-profile')
    Invoke-MioCheck UiSmoke @('--marks')
    Invoke-MioCheck UiSmoke @('--webcam-media')
    Invoke-MioCheck UiSmoke @('--home')
    Invoke-MioCheck UiSmoke @('--feedback')
    if ($Stress) { Invoke-MioCheck MediaSmoke @('--stress') } else { Invoke-MioCheck MediaSmoke }
    if ($ExportTour) { Invoke-MioCheck UiSmoke @('--export') } else { Invoke-MioCheck UiSmoke }
}
finally { Pop-Location }
