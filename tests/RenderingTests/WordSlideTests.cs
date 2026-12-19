using MioStudio.Core;
using MioStudio.Rendering;
using SkiaSharp;

internal static class WordSlideTests
{
    public static void Run()
    {
        static void Check(bool ok, string why)
        {
            if (!ok) throw new Exception("Word slide: " + why);
        }
        var sample = new Caption(0, 1.5, "Look at this.") { Beats = [new(0, 0), new(5, .25), new(8, .4)] };
        var track = CaptionSequence.Build([sample, new(1.5, 2.8, "5.5, 70%"), new(3.5, 5, "物理阴影，光标")]);
        Check(track.Select(x => x.Text).SequenceEqual(["Look", "at", "this.", "5.5,", "70%", "物理", "阴影，", "光标"]),
            "tokens, decimals, punctuation or Chinese");
        Check(!track[0].Linked && track[3].Linked && !track[5].Linked && track[1].Start == .375 &&
            Math.Abs(track[2].Start - .6) < 1e-8, "gaps and actual token timings");
        Check(CaptionSequence.Build([new(0, .1, "too many words")]).Single().Text == "too many words", "short cue");
        var phrase = new Caption(0, 3, "大家好,欢迎") { Beats = [new(0, .08), new(4, .7)] };
        var chinese = CaptionSequence.Build([phrase]);
        Check(chinese[^1].Text == "欢迎" && Math.Abs(chinese[0].Start - .24) < .0001 &&
            Math.Abs(chinese[^1].Start - 2.1) < .0001, "Chinese speech after a comma");
        var p = new Project
        {
            Source = "generated", Width = 810, Height = 1080, Fps = 60, SourceDuration = 7.5, Clips = [new(0, 7.5)],
            Captions = [
                new(.30, .48, "Look"), new(.48, .717, "at"), new(.717, 1.55, "this."),
                new(1.81, 2.18, "Sonnet"), new(2.25, 2.6, "5"), new(2.6, 3.02, "scored"), new(3.02, 3.55, "10%"),
                new(3.55, 4.0, "here,"), new(4.28, 4.49, "but"), new(4.49, 4.90, "Sonnet"), new(4.90, 5.93, "5.5,"),
                new(6.55, 7.28, "70%")
            ],
            CaptionStyle = new() { WordSlide = true }
        };
        using var painter = new TypePainter();
        using var pixels = new SKBitmap(810, 168, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var c = new SKCanvas(pixels);
        void Draw(int n, Project? source = null)
        {
            c.Clear(new SKColor(176, 177, 181));
            c.Save();
            c.Translate(0, -618);
            painter.Subtitles(c, source ?? p, n / 60d, 810, 1080, .75f);
            c.Restore();
        }
        Draw(120);
        var held = pixels.GetPixelSpan().ToArray();
        int Width() => Enumerable.Range(0, 810).Count(x => pixels.GetPixel(x, 119).Red > 235);
        int wide = Width();
        Draw(150);
        Check(wide is > 185 and < 226 && Width() is > 87 and < 115, "wide and narrow plate widths");
        Draw(136);
        Check(pixels.GetPixel(405, 119).Red > 235, "card disappeared between words");
        Draw(120);
        Check(held.AsSpan().SequenceEqual(pixels.GetPixelSpan()), "random access changed a held word");
        Draw(15);
        var blank = pixels.GetPixelSpan().ToArray();
        Draw(444);
        Check(blank.AsSpan().SequenceEqual(pixels.GetPixelSpan()), "trailing ghost");
        Draw(120, p with { Captions = [new(0, 5, "物理阴影")] });
        Check(!blank.AsSpan().SequenceEqual(pixels.GetPixelSpan()), "changed track ignored");
        var motion = p with { Captions = [new(0, 1, "Look")] };
        double InkX(int frame)
        {
            Draw(frame, motion);
            double sum = 0, weight = 0;
            for (int y = 35; y < 119; y++)
            for (int x = 215; x < 595; x++)
            {
                int ink = Math.Max(0, 155 - pixels.GetPixel(x, y).Red);
                weight += ink;
                sum += x * ink;
            }
            return sum / weight;
        }
        var center = InkX(30);
        Check(InkX(4) > center + 10 && InkX(56) < center - 10, "entry and exit must travel left");
        Draw(30, motion with { CaptionStyle = new() { WordSlide = true, Card = new(90, "#FFFFFF", .65f, 1) } });
        Check(pixels.GetPixel(405, 119).Red < 45, "light text lost contrast against the plate");
        Console.WriteLine("PASS word slide: speech anchors, text, plate, motion, gap, seek and track replacement");

        var cueTrack = CaptionSequence.Build([new(3, 5, "next\nline"), phrase, new(7, 8, " ")], byWord: false);
        Check(cueTrack.Length == 2 && cueTrack[0].Text == phrase.Text && cueTrack[0].Start == 0 && cueTrack[0].End == 3 &&
            cueTrack[1].Linked && cueTrack[1].Text == "next\nline", "whole cues must ignore word anchors and retain line breaks");
        var sentence = p with { Captions = [sample], CaptionStyle = new() { Slide = true } };
        Draw(30, sentence);
        var sentencePixels = pixels.GetPixelSpan().ToArray();
        int sentenceWidth = Width();
        Draw(63, sentence);
        Check(sentenceWidth > wide && sentencePixels.AsSpan().SequenceEqual(pixels.GetPixelSpan()),
            "speech anchors advanced a full cue");
        Draw(63, sentence with { CaptionStyle = sentence.CaptionStyle with { WordSlide = true } });
        Check(Width() < sentenceWidth, "word toggle reused the sentence track");
        Draw(90, sentence);
        Check(blank.AsSpan().SequenceEqual(pixels.GetPixelSpan()), "exclusive end of sentence");
        Draw(30, sentence);
        Check(sentencePixels.AsSpan().SequenceEqual(pixels.GetPixelSpan()), "revisiting the same cues after a mode change");

        foreach (bool byWord in new[] { false, true })
        {
            SKColor SamplePlate(float opacity)
            {
                var card = sentence.CaptionStyle.Card with { BackgroundColor = "#2040C0", Background = opacity };
                Draw(63, sentence with { CaptionStyle = sentence.CaptionStyle with { WordSlide = byWord, Card = card } });
                return pixels.GetPixel(405, 119);
            }
            Check(SamplePlate(1) == new SKColor(32, 64, 192), "custom background color");
            var blend = SamplePlate(.5f);
            Check(Math.Abs(blend.Red - 104) <= 1 && Math.Abs(blend.Green - 120) <= 1 && Math.Abs(blend.Blue - 187) <= 1,
                "half transparent background was darkened by the rim");
            Check(SamplePlate(0) == new SKColor(176, 177, 181) && !blank.AsSpan().SequenceEqual(pixels.GetPixelSpan()),
                "transparent card should keep the text");
        }

        using var full = new SKBitmap(810, 1080);
        using var screen = new SKCanvas(full);
        int CardHeight(string text)
        {
            screen.Clear(SKColors.Transparent);
            painter.Subtitles(screen, sentence with { Captions = [new(0, 2, text)] }, 1, 810, 1080, .75f);
            return Enumerable.Range(0, full.Height).Count(y => full.GetPixel(405, y).Alpha > 225);
        }
        int lineHeight = CardHeight("短句");
        Check(CardHeight("上行\n下行") > lineHeight * 1.5 && CardHeight("这是一条足够长的字幕，应该自动换行显示全部内容。") > lineHeight * 1.5,
            "multiline and long captions must grow vertically");
        Check(Enumerable.Range(0, full.Height).All(y => full.GetPixel(0, y).Alpha == 0 && full.GetPixel(809, y).Alpha == 0),
            "a long sentence exceeds the horizontal bounds");
        Console.WriteLine("PASS slide: complete cues, switching, seeking, custom color, opacity and multiline layout");
    }
}
