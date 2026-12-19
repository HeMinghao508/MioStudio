using System.Globalization;
using System.Text;
using MioStudio.Core;

namespace MioStudio.Rendering;

// Build an immutable, seekable slide track. Caption text and cue timings stay
// intact, so a style change does not split the timeline or alter SRT output.
internal static class CaptionSequence
{
    internal readonly record struct Word(string Text, double Start, double End, bool Linked);
    private readonly record struct Part(int Start, int End, double Weight);

    internal static Word[] Build(Caption[] cues, bool byWord = true)
    {
        List<Word> words = [];
        foreach (var cue in cues)
        {
            if (string.IsNullOrWhiteSpace(cue.Text) || !(cue.End > cue.Start)) continue;
            if (!byWord)
            {
                words.Add(new(cue.Text.Trim().ReplaceLineEndings("\n"), cue.Start, cue.End, false));
                continue;
            }
            var parts = Tokenize(cue.Text);
            if (parts.Count == 0) continue;
            var boundaries = Times(cue, parts);
            // If a subtitle is unusually dense, keep adjacent words together
            // instead of showing them for less than one handoff.
            const double shortest = .16;
            for (int i = 0; i < parts.Count;)
            {
                int j = i + 1;
                while (j < parts.Count && (boundaries[j] - boundaries[i] < shortest ||
                                           cue.End - boundaries[j] < shortest)) j++;
                string text = cue.Text[parts[i].Start..parts[j - 1].End].ReplaceLineEndings(" ");
                double at = boundaries[i];
                words.Add(new(text, at, boundaries[j], false));
                i = j;
            }
        }
        // Overlapping imported cues share one card. The most recently
        // started word wins; seeking must not depend on playback order.
        var sorted = words.OrderBy(x => x.Start).ToArray();
        for (int i = 1; i < sorted.Length; i++)
            sorted[i] = sorted[i] with { Linked = sorted[i].Start - sorted[i - 1].End <= .18 };
        return sorted;
    }

    internal static bool IsEastAsian(int value) => value is >= 0x2E80 and <= 0x9FFF
        or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF or >= 0xFF01 and <= 0xFFEF
        or >= 0x20000 and <= 0x323AF;

    private static List<Part> Tokenize(string text)
    {
        List<Part> parts = [];
        int start = -1, length = 0;
        bool east = false, stop = false;
        void Finish(int end)
        {
            if (start < 0) return;
            double weight = east ? .6 + length * .32 : .62 + Math.Min(9, length) * .095;
            parts.Add(new(start, end, weight + (stop ? .32 : 0)));
            start = -1;
            length = 0;
            stop = false;
        }
        for (int i = 0; i < text.Length;)
        {
            int count = StringInfo.GetNextTextElementLength(text.AsSpan(i));
            var c = text[i];
            if (char.IsWhiteSpace(c)) { Finish(i); i += count; continue; }
            bool cjk = Rune.TryGetRuneAt(text, i, out var rune) && IsEastAsian(rune.Value);
            var punctuation = char.IsPunctuation(c) || c is '%' or '％' or '°';
            // Keep decimals, apostrophes, percentages and punctuation attached.
            if (!punctuation && length > 0 && (stop || east != cjk || cjk && length >= 2)) Finish(i);
            if (start < 0) start = i;
            if (!punctuation) { east = cjk; length++; }
            if (c is '。' or '，' or '；' or '！' or '？' or '、' or '：' or '!' or '?' ||
                east && c is ',' or ';' or ':') stop = true;
            i += count;
        }
        Finish(text.Length);
        return parts;
    }

    private static double[] Times(Caption cue, List<Part> parts)
    {
        // Interpolate only between trustworthy speech anchors. Manually
        // edited cues have no token timings and use the same weighted fallback.
        var times = new double[parts.Count + 1];
        times[0] = cue.Start;
        times[^1] = cue.End;
        int prior = 0;
        void SpanTo(int next)
        {
            double total = 0;
            for (int k = prior; k < next; k++) total += parts[k].Weight;
            double rate = (times[next] - times[prior]) / total;
            for (int k = prior + 1; k < next; k++) times[k] = times[k - 1] + rate * parts[k - 1].Weight;
            prior = next;
        }
        if (cue.Beats is { Length: > 0 } beats)
        {
            int i = 0;
            foreach (var beat in beats)
            {
                if (!(beat.Fraction >= 0 && beat.Fraction < 1) || beat.Offset >= cue.Text.Length) continue;
                while (i < parts.Count && parts[i].End <= beat.Offset) i++;
                if (i >= parts.Count || beat.Offset != parts[i].Start) continue;
                double at = cue.Start + beat.Fraction * (cue.End - cue.Start);
                if (at <= times[prior]) continue;
                if (i == 0 && cue.End - at >= .16) { times[0] = at; continue; }
                if (i <= prior) continue;
                times[i] = at;
                SpanTo(i);
            }
        }
        SpanTo(parts.Count);
        return times;
    }
}
