# Opt-in end-to-end test using a synthetic Mandarin voice and a private profile.
# Without -ModelFile the test exercises the same verified, first-use download.
param([string]$ModelFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$qa = Join-Path $root ('.tools/speech-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $qa | Out-Null
$dotnet = Join-Path $root '.tools/dotnet/dotnet.exe'
if (!(Test-Path $dotnet)) { $dotnet = 'dotnet' }
& "$root/build/Get-FFmpeg.ps1"
$ffmpeg = Join-Path $root '.tools/ffmpeg/ffmpeg.exe'
if ($ModelFile) { Copy-Item -LiteralPath $ModelFile -Destination "$qa/silero_vad_16k_op15.onnx" }

$voice = New-Object -ComObject SAPI.SpVoice
$voices = $voice.GetVoices('Language=804')
if (!$voices.Count) { throw 'This synthetic test requires a local Mandarin desktop voice.' }
$voice.Voice = $voices.Item(0)
$lines = @('这是第一句话', '这里要自然停顿', '好', '最后一句话要说完')
$prefix = @(.95, .20, 1.50, 1.10)
$pcm = [IO.MemoryStream]::new()
$spans = @()
try {
    for ($i = 0; $i -lt $lines.Length; $i++) {
        $stream = New-Object -ComObject SAPI.SpFileStream
        $stream.Format.Type = 18
        $stream.Open("$qa/test$i.wav", 3, $false)
        try {
            $voice.AudioOutputStream = $stream
            $null = $voice.Speak($lines[$i], 0)
        }
        finally { $stream.Close() }
        # Remove TTS lead/trail silence to establish independent ground truth.
        $trim = 'silenceremove=start_periods=1:start_duration=0.01:start_threshold=-54dB'
        $effects = "$trim,areverse,$trim,areverse"
        if ($i -eq 2) { $effects += ',volume=-9dB' }
        & $ffmpeg -v error -nostdin -i "$qa/test$i.wav" -af $effects -ar 16000 -ac 1 -f s16le "$qa/test$i.pcm"
        if ($LASTEXITCODE) { throw 'Could not prepare speech audio.' }
        $pcm.Write([byte[]]::new([int]($prefix[$i] * 32000)))
        $spans += $pcm.Length / 32000
        $pcm.Write([IO.File]::ReadAllBytes("$qa/test$i.pcm"))
        $spans += $pcm.Length / 32000
    }
    $pcm.Write([byte[]]::new(32000))
    [IO.File]::WriteAllBytes("$qa/test.pcm", $pcm.ToArray())
}
finally { $pcm.Dispose() }
[IO.File]::WriteAllLines("$qa/spans.txt", [string[]]$spans)
& $ffmpeg -v error -nostdin -f s16le -ar 16000 -ac 1 -i "$qa/test.pcm" -f lavfi -i 'color=c=0x3A507A:s=640x360:r=30' -c:v libx264 -preset ultrafast -c:a pcm_s16le -shortest "$qa/voice.mkv"
if ($LASTEXITCODE) { throw 'Could not create the test video.' }
& $ffmpeg -v error -nostdin -f lavfi -i 'anullsrc=channel_layout=mono:sample_rate=16000:d=3' -c:a pcm_s16le "$qa/silent.wav"
if ($LASTEXITCODE) { throw 'Could not create the silent test track.' }
Push-Location $qa
try {
    & $dotnet run -c Release --project "$root/tests/UiSmoke" -- --speech-cut --vad-fixture $qa
    if ($LASTEXITCODE) { throw 'Silero VAD test failed.' }
}
finally { Pop-Location }
