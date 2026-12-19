using Microsoft.ML.OnnxRuntime;
using MioStudio.Core;
using MioStudio.Media;

namespace MioStudio.Transcription;

// Silero v6.3 16 kHz opset 15. The model reads 32 ms at a time and needs
// both the previous 4 ms of waveform and the previous recurrent state.
internal static class SileroVad
{
    internal const int Rate = SpeechAudio.Rate, Frame = 512;
    private const int Context = 64;

    internal static void Analyze(byte[] model, Project project, Action<float, int> consume,
        IProgress<double> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        OrtEnv.Instance().DisableTelemetryEvents();
        using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
        using var session = new InferenceSession(model, options);
        using var run = new RunOptions();
        var samples = new float[Context + Frame];
        var score = new float[1];
        using var input = OrtValue.CreateTensorValueFromMemory(samples, [1, samples.Length]);
        using var state = OrtValue.CreateTensorValueFromMemory(new float[256], [2, 1, 128]);
        using var rate = OrtValue.CreateTensorValueFromMemory(new long[] { Rate }, []);
        using var output = OrtValue.CreateTensorValueFromMemory(score, [1, 1]);
        using var next = OrtValue.CreateTensorValueFromMemory(new float[256], [2, 1, 128]);
        string[] inputNames = ["input", "state", "sr"], outputNames = ["output", "stateN"];
        OrtValue[] inputs = [input, state, rate], outputs = [output, next];
        long total = checked((long)Math.Round(project.Duration * Rate)), processed = 0;
        int buffered = 0, reported = -1;

        void Evaluate()
        {
            token.ThrowIfCancellationRequested();
            session.Run(run, inputNames, inputs, outputNames, outputs);
            consume(score[0], buffered);
            (inputs[1], outputs[1]) = (outputs[1], inputs[1]);
            samples.AsSpan(Frame, Context).CopyTo(samples);
            processed += buffered;
            buffered = 0;
            int percent = (int)(processed * 100 / Math.Max(1, total));
            if (percent <= reported) return;
            reported = percent;
            progress.Report(percent / 100d);
        }

        SpeechAudio.Read(project, block =>
        {
            var rest = block.Span;
            while (!rest.IsEmpty)
            {
                int count = Math.Min(rest.Length, Frame - buffered);
                rest[..count].CopyTo(samples.AsSpan(Context + buffered));
                rest = rest[count..];
                buffered += count;
                if (buffered == Frame) Evaluate();
            }
        }, token);
        if (buffered != 0)
        {
            samples.AsSpan(Context + buffered).Clear();
            Evaluate();
        }
        if (processed != total) throw new InvalidDataException("Incomplete speech analysis.");
    }
}
