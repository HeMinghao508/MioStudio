using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using static MioStudio.UI.Kit;

namespace MioStudio.UI;

public sealed partial class StudioWindow
{
    CancellationTokenSource? speechJob;

    sealed class SpeechProgress
    {
        readonly TextBlock phase = Txt("", 12), percent = Txt("", 12, "Muted");
        readonly ProgressBar bar = new() { Minimum = 0, Maximum = 100, Height = 6 };
        readonly StackPanel activity;
        readonly TextBlock message = Note("");
        public StackPanel View { get; }
        int generation;

        public SpeechProgress(Action abort)
        {
            bar.SetResourceReference(Control.TemplateProperty, "SpeechProgress");
            var cancel = Btn(L("取消", "Cancel"), () =>
            {
                generation++;
                phase.Text = L("正在取消…", "Cancelling…");
                abort();
            }, "Field");
            AutomationProperties.SetName(cancel, (string)cancel.Content);
            activity = Stack(Pair(phase, percent), bar.Pad(0, 9, 0, 12), cancel);
            View = Stack(activity, message);
            Reset();
        }

        public void Reset()
        {
            generation++;
            activity.Visibility = message.Visibility = Visibility.Collapsed;
            bar.Value = 0;
        }

        public void Finish(string text, bool complete = true)
        {
            generation++;
            if (complete) bar.Value = 100;
            activity.Visibility = Visibility.Collapsed;
            message.Text = text;
            message.Visibility = Visibility.Visible;
        }

        public IProgress<double> VadStage(string title) => Stage("", detail: value => value >= .1 ? title
            : value > 0 ? L("下载 Silero VAD", "Downloading Silero VAD") : L("准备 Silero VAD", "Preparing Silero VAD"));

        // Bound dispatcher traffic and discard notifications from a previous stage or cancelled job.
        public IProgress<double> Stage(string label, double start = 0, double end = 100,
            Func<double, string>? detail = null)
        {
            int id = ++generation;
            void Update(double fraction)
            {
                if (generation != id) return;
                double value = Math.Min(99, Math.Floor(start + fraction * (end - start)));
                if (value < bar.Value) return;
                phase.Text = detail?.Invoke(fraction) ?? label;
                bar.Value = value;
                percent.Text = $"{value:0}%";
            }
            activity.Visibility = Visibility.Visible;
            Update(0);
            View.Dispatcher.InvokeAsync(() => { if (id == generation) View.BringIntoView(); });
            return new Reports(new Progress<double>(Update));
        }

        sealed class Reports(IProgress<double> target) : IProgress<double>
        {
            int last;
            public void Report(double value)
            {
                if (!double.IsFinite(value)) return;
                int step = (int)(Math.Clamp(value, 0, 1) * 1000);
                int seen;
                do
                {
                    seen = Volatile.Read(ref last);
                    if (step <= seen) return;
                } while (Interlocked.CompareExchange(ref last, step, seen) != seen);
                target.Report(step / 1000d);
            }
        }
    }

    async Task<bool> RunSpeechJob(SpeechProgress progress, Func<CancellationToken, Task> work)
    {
        if (working) return false;
        Pause();
        working = true;
        using var cancel = speechJob = new CancellationTokenSource();
        var blocked = editingControls.Where(c => c.IsEnabled && !c.IsAncestorOf(progress.View)).ToArray();
        foreach (var item in blocked) item.IsEnabled = false;
        progress.Reset();
        try
        {
            await work(cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            return true;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            progress.Finish(L("已取消，工程未更改。", "Cancelled. Project unchanged."), false);
        }
        catch (Exception error)
        {
            App.Log(error);
            progress.Finish(L("处理失败，工程未更改。", "No changes were made. ") + error.Message, false);
        }
        finally
        {
            foreach (var item in blocked) item.ClearValue(IsEnabledProperty);
            speechJob = null;
            working = false;
        }
        return false;
    }
}
