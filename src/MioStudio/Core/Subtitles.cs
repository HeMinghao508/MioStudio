using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MioStudio.Core;

public static partial class Subtitles
{
    // Require a non-empty first line, otherwise a blank cue can consume the
    // next cue's number, timestamp and text.
    [GeneratedRegex(@"(?m)^(?:([0-9]{1,6}):)?([0-5][0-9]):([0-5][0-9])[,.]([0-9]{3})[ \t]+-->[ \t]+(?:([0-9]{1,6}):)?([0-5][0-9]):([0-5][0-9])[,.]([0-9]{3})[^\n]*\n(?![ \t]*\n)([^\n]+(?:\n(?![ \t]*\n)[^\n]+)*)")]
    private static partial Regex Cue();

    public static Caption[] Parse(string text, double duration)
    {
        List<Caption> result = [];
        foreach (Match m in Cue().Matches(text.TrimStart('\uFEFF').ReplaceLineEndings("\n").Trim()))
        {
            int N(int i) => int.TryParse(m.Groups[i].Value, out var n) ? n : 0;
            double T(int i) => N(i) * 3600d + N(i + 1) * 60 + N(i + 2) + N(i + 3) / 1000d;
            var start = T(1);
            var end = Math.Min(duration, T(5));
            var value = m.Groups[9].Value.Trim();
            if (start < end && value.Length > 0) result.Add(new(start, end, value));
        }
        return result.OrderBy(s => s.Start).ToArray();
    }

    public static string Format(IEnumerable<Caption> captions, bool vtt)
    {
        var buffer = new StringBuilder(vtt ? "WEBVTT\n\n" : "");
        string Stamp(double seconds)
        {
            var t = TimeSpan.FromMilliseconds(Math.Round(seconds * 1000));
            return FormattableString.Invariant($"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}{(vtt ? '.' : ',')}{t.Milliseconds:000}");
        }
        int n = 0;
        foreach (var c in captions.OrderBy(c => c.Start))
        {
            if (!vtt) buffer.Append(++n).Append('\n');
            buffer.Append(Stamp(c.Start)).Append(" --> ").Append(Stamp(c.End)).Append('\n').Append(c.Text.Trim()).Append("\n\n");
        }
        return buffer.ToString();
    }

    public static IEnumerable<Caption> Segment(string input, double start, double end,
        IEnumerable<(string? Text, double Start)>? tokens = null)
    {
        var text = input.Trim();
        var points = StringInfo.ParseCombiningCharacters(text);
        var anchors = tokens == null ? null : Align(text, tokens);
        int nextAnchor = 0;
        int limit = text.Any(c => c >= 0x3000) ? 20 : 48;
        for (int i = 0; i < points.Length;)
        {
            int j = Math.Min(i + limit, points.Length);
            if (j < points.Length)
            {
                for (int k = j; k > i + limit / 2; k--)
                    if ("，、。？！,.!? ".Contains(text[points[k - 1]])) { j = k; break; }
            }
            var part = text[points[i]..(j == points.Length ? text.Length : points[j])];
            var value = part.Trim();
            if (value.Length > 0 && end > start)
            {
                var cue = new Caption(start + (end - start) * i / points.Length, start + (end - start) * j / points.Length, value);
                if (anchors != null)
                {
                    int offset = points[i] + part.Length - part.TrimStart().Length;
                    List<CaptionBeat> beats = [];
                    // Align returns text offsets in order. A token can belong
                    // to only one cue, even when timestamps are out of order.
                    while (nextAnchor < anchors.Count && anchors[nextAnchor].Offset < offset + value.Length)
                    {
                        var (index, time) = anchors[nextAnchor++];
                        if (index < offset || !(time >= cue.Start && time < cue.End)) continue;
                        double fraction = (time - cue.Start) / (cue.End - cue.Start);
                        if (beats.Count == 0 || fraction > beats[^1].Fraction)
                            beats.Add(new(index - offset, fraction));
                    }
                    if (beats.Count > 1) cue = cue with { Beats = [.. beats] };
                }
                yield return cue;
            }
            i = j;
        }
    }

    // Token strings can split one UTF-8 character into several replacement
    // characters. Skip the unreadable fragments and only realign within
    // their span. A different transcript must never inherit guessed offsets.
    private static List<(int Offset, double Start)>? Align(string text, IEnumerable<(string? Text, double Start)> tokens)
    {
        List<(int, double)> anchors = [];
        int cursor = 0, gap = 0;
        foreach (var (raw, time) in tokens)
        {
            var token = raw.AsSpan().Trim();
            if (token.IsEmpty || token.StartsWith("[_") && token.EndsWith("]")) continue;
            if (token.Contains('\uFFFD')) { gap += token.Length; continue; }
            while (cursor < text.Length && char.IsWhiteSpace(text[cursor])) cursor++;
            int skip = text.AsSpan(cursor).IndexOf(token, StringComparison.Ordinal);
            if (skip < 0 || skip > gap) return null;
            int offset = cursor + skip;
            cursor = offset + token.Length;
            gap = 0;
            if (!char.IsLetterOrDigit(text, offset)) continue;
            // Ignore continuations of a Latin word. CJK tokens need no separating space.
            if (offset > 0 && text[offset] < 0x3000 && text[offset - 1] < 0x3000 &&
                char.IsLetterOrDigit(text[offset - 1])) continue;
            anchors.Add((offset, time));
        }
        return text.Length - cursor <= gap ? anchors : null;
    }
}
