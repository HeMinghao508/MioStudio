# Run independently from the timed trials. WDDM and process sampling add overhead.
[CmdletBinding()]
param(
    [ValidateSet('Export','Preview','Decode')][string]$Scenario = 'Export',
    [switch]$Hardware,
    [int]$IntervalMs = 250
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = if ($Scenario -eq 'Preview') { 'UiSmoke' } else { 'MediaSmoke' }
$bin = if ($Scenario -eq 'Preview') { 'bin/x64' } else { 'bin' }
$test = Join-Path $root "tests/$project/$bin/Release/net10.0-windows/win-x64/$project.dll"
if (!(Test-Path -LiteralPath $test)) { throw "Build tests/$project in Release first." }
$dotnet = Join-Path $root '.tools/dotnet/dotnet.exe'
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = (Get-Command dotnet.exe).Source }
$info = [Diagnostics.ProcessStartInfo]::new($dotnet)
$info.WorkingDirectory = $root
$info.UseShellExecute = $false
$info.CreateNoWindow = $true
$info.RedirectStandardOutput = $true
$info.RedirectStandardError = $true
$info.ArgumentList.Add($test)
switch ($Scenario) {
    'Preview' { $info.ArgumentList.Add('--preview-4k') }
    'Decode' { $info.ArgumentList.Add('--decode-benchmark') }
    'Export' {
        $info.ArgumentList.Add('--studio-benchmark')
        $info.ArgumentList.Add('--uhd')
        if ($Hardware) { $info.ArgumentList.Add('--hardware') }
    }
}
function Get-MioGpuMemory {
    Get-CimInstance -ClassName Win32_PerfRawData_GPUPerformanceCounters_GPUProcessMemory -Property Name,DedicatedUsage,SharedUsage
}
function Get-MioProcessRole([Diagnostics.Process]$Process) {
    if ($Process.Id -eq $testProcess.Id) { return 'Host' }
    # Inspect only this benchmark's children. Never print media paths or arguments.
    $command = $Process.CommandLine
    if ($command -match '-f rawvideo -pix_fmt bgra -video_size') {
        if ($command -match '-c:v (libx264|h264_nvenc|h264_qsv|h264_amf)') { return "Encode/$($Matches[1])" }
        return 'Encode'
    }
    if ($command -match '-pix_fmt bgra .*?-f rawvideo') { return 'Decode' }
    return 'FFmpeg/other'
}
# Start the counter provider before launching the test.
$null = Get-MioGpuMemory
$testProcess = [Diagnostics.Process]::Start($info)
$stdout = $testProcess.StandardOutput.ReadToEndAsync()
$stderr = $testProcess.StandardError.ReadToEndAsync()
$peaks = @{}
try {
    while (!$testProcess.HasExited) {
        $children = @(Get-Process -Name ffmpeg -ErrorAction SilentlyContinue |
            Where-Object { $_.Parent.Id -eq $testProcess.Id })
        try {
            $memory = Get-MioGpuMemory
            foreach ($child in @($testProcess) + $children) {
                $child.Refresh()
                if ($child.HasExited) { continue }
                $rows = @($memory | Where-Object { $_.Name -like "pid_$($child.Id)_*" })
                $peak = $peaks[$child.Id] ??= [pscustomobject]@{
                    Role = Get-MioProcessRole $child
                    ProcessId = $child.Id
                    Samples = 0
                    PeakWorkingSetMiB = 0.0
                    PeakDedicatedMiB = 0.0
                    PeakSharedMiB = 0.0
                }
                $peak.Samples++
                try { $workingSet = $child.PeakWorkingSet64 }
                catch [InvalidOperationException] { continue }
                $peak.PeakWorkingSetMiB = [Math]::Max($peak.PeakWorkingSetMiB, [Math]::Round($workingSet / 1MB, 1))
                $dedicated = ($rows | Measure-Object DedicatedUsage -Sum).Sum
                $shared = ($rows | Measure-Object SharedUsage -Sum).Sum
                $peak.PeakDedicatedMiB = [Math]::Max($peak.PeakDedicatedMiB, [Math]::Round($dedicated / 1MB, 1))
                $peak.PeakSharedMiB = [Math]::Max($peak.PeakSharedMiB, [Math]::Round($shared / 1MB, 1))
            }
        }
        finally { foreach ($child in $children) { $child.Dispose() } }
        $null = $testProcess.WaitForExit([Math]::Max(100, $IntervalMs))
    }
    $stdout.GetAwaiter().GetResult()
    $errors = $stderr.GetAwaiter().GetResult()
    if ($testProcess.ExitCode) { throw "Benchmark failed. $errors" }
    $peaks.Values | Sort-Object Role, Samples -Descending
}
finally { $testProcess.Dispose() }
