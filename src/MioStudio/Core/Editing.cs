namespace MioStudio.Core;

public enum Lane { Video, Zoom, Caption, Mark, Sound }
public readonly record struct Item(Lane Lane, int Index);
public readonly record struct SpanAt(Item Id, double Start, double End);
public sealed record TrackRow(Lane Lane, SpanAt[] Items);
public enum Grip { Body, Left, Right }

public static partial class Editing
{
    public const double Minimum = .04;
    const double Epsilon = 1e-8;

    public static double FrameTime(this Project p, double time)
    {
        if (time >= p.Duration) return p.Duration;
        var fps = p.Fps is >= 1 and <= 240 ? p.Fps : 30;
        return Math.Clamp(Math.Round(time * fps, MidpointRounding.AwayFromZero) / fps, 0, p.Duration);
    }

    // Assign overlapping cues to separate rows. Free row numbers are reused
    // in ascending order so unrelated edits do not scatter the remaining clips.
    public static TrackRow[] Rows(this Project p)
    {
        List<TrackRow> rows = [];
        foreach (var lane in p.Spans().GroupBy(s => s.Id.Lane))
        {
            if (lane.Key == Lane.Video) { rows.Add(new(lane.Key, lane.ToArray())); continue; }
            PriorityQueue<int, double> active = new();
            PriorityQueue<int, int> free = new();
            List<List<SpanAt>> stacks = [];
            foreach (var item in lane.OrderBy(s => s.Start))
            {
                while (active.TryPeek(out int done, out double end) && end <= item.Start + Epsilon)
                {
                    active.Dequeue();
                    free.Enqueue(done, done);
                }
                int row = free.Count == 0 ? stacks.Count : free.Dequeue();
                if (row == stacks.Count) stacks.Add([]);
                stacks[row].Add(item);
                active.Enqueue(row, item.End);
            }
            rows.AddRange(stacks.Select(items => new TrackRow(lane.Key, [.. items])));
        }
        if (p.Zooms.Length == 0) rows.Insert(Math.Min(1, rows.Count), new(Lane.Zoom, []));
        return [.. rows];
    }

    public static IEnumerable<SpanAt> Spans(this Project p)
    {
        double t = 0;
        for (int i = 0; i < p.Clips.Length; i++)
        {
            var end = t + p.Clips[i].Duration;
            yield return new(new(Lane.Video, i), t, end);
            t = end;
        }
        for (int i = 0; i < p.Zooms.Length; i++) yield return new(new(Lane.Zoom, i), p.Zooms[i].Start, p.Zooms[i].End);
        for (int i = 0; i < p.Captions.Length; i++) yield return new(new(Lane.Caption, i), p.Captions[i].Start, p.Captions[i].End);
        for (int i = 0; i < p.Annotations.Length; i++) yield return new(new(Lane.Mark, i), p.Annotations[i].Start, p.Annotations[i].End);
        for (int i = 0; i < p.Audio.Length; i++) yield return new(new(Lane.Sound, i), p.Audio[i].Start, p.Audio[i].End);
    }

    public static T[] Replace<T>(this T[] source, int index, T value)
    {
        var copy = (T[])source.Clone();
        copy[index] = value;
        return copy;
    }
    static T[] Insert<T>(T[] array, int index, params T[] items) => [.. array.Take(index), .. items, .. array.Skip(index)];

    // Ripple the visual tracks with edits to the master. Music stays on the output clock.
    static Project Retime(Project p, VideoClip[] clips, Func<double, double> mapStart,
        Func<double, double>? mapEnd = null, Func<double, double?>? mapBeat = null)
    {
        var duration = clips.Sum(c => c.Duration);
        double Start(double t) => Math.Clamp(mapStart(t), 0, duration);
        double End(double t) => Math.Clamp((mapEnd ?? mapStart)(t), 0, duration);
        Caption MoveCaption(Caption cue)
        {
            double start = Start(cue.Start), end = End(cue.End);
            var beats = mapBeat == null ? cue.Beats : RebaseBeats(cue, start, end, mapBeat);
            return cue with { Start = start, End = end, Beats = beats };
        }
        return p with
        {
            Clips = clips,
            Zooms = p.Zooms.Select(c => c with { Start = Start(c.Start), End = End(c.End) }).Where(c => c.End > c.Start).ToArray(),
            Captions = p.Captions.Select(MoveCaption).Where(c => c.End > c.Start).ToArray(),
            Annotations = p.Annotations.Select(c => c with { Start = Start(c.Start), End = End(c.End) }).Where(c => c.End > c.Start).ToArray()
        };
    }

    // The drop slot is a boundary in the original sequence, before removing the
    // moving clips. Coalesce contiguous runs so most moves need only four ranges.
    public static Project Reorder(Project p, IEnumerable<Item> selection, int slot, out Item[] moved)
    {
        var picked = selection.Where(id => id.Lane == Lane.Video).Select(id => id.Index).ToHashSet();
        int[] all = Enumerable.Range(0, p.Clips.Length).ToArray();
        var remaining = all.Where(i => !picked.Contains(i)).ToList();
        int target = remaining.Count(i => i < slot);
        var group = all.Where(picked.Contains).ToArray();
        remaining.InsertRange(target, group);
        moved = Enumerable.Range(target, group.Length).Select(i => new Item(Lane.Video, i)).ToArray();
        if (remaining.SequenceEqual(all)) return p;

        var starts = new double[p.Clips.Length + 1];
        foreach (var index in all) starts[index + 1] = starts[index] + p.Clips[index].Duration;
        List<(double Left, double Right, double Offset)> ranges = [];
        double now = 0;
        for (int i = 0; i < remaining.Count;)
        {
            var begin = starts[remaining[i]];
            while (i + 1 < remaining.Count && remaining[i + 1] == remaining[i] + 1) i++;
            var end = starts[remaining[i++] + 1];
            ranges.Add((begin, end, now - begin));
            now += end - begin;
        }

        T[] Follow<T>(T[] items, Func<T, (double, double)> span, Func<T, double, double, T> move)
        {
            var output = new List<T>(items.Length);
            foreach (var item in items)
            {
                var (start, end) = span(item);
                double s = 0, e = 0;
                foreach (var (left, right, offset) in ranges)
                {
                    double x = Math.Max(start, left) + offset, y = Math.Min(end, right) + offset;
                    if (x >= y) continue;
                    if (e <= s || x - e > Epsilon)
                    {
                        if (s < e) output.Add(move(item, s, e));
                        s = x;
                    }
                    e = y;
                }
                if (s < e) output.Add(move(item, s, e));
            }
            return output.ToArray();
        }

        return p with
        {
            Clips = remaining.Select(i => p.Clips[i]).ToArray(),
            Zooms = Follow(p.Zooms, z => (z.Start, z.End), (z, s, e) => z with { Start = s, End = e }),
            Captions = Follow(p.Captions, t => (t.Start, t.End), (t, s, e) => t with { Start = s, End = e }),
            Annotations = Follow(p.Annotations, m => (m.Start, m.End), (m, s, e) => m with { Start = s, End = e })
        };
    }

    public static Project Speed(Project p, int i, double speed)
    {
        var c = p.Clips[i];
        var start = p.StartOf(i);
        var replacement = c with { Speed = Math.Clamp(speed, VideoClip.MinSpeed, VideoClip.MaxSpeed) };
        var ratio = c.Speed / replacement.Speed;
        return Retime(p, p.Clips.Replace(i, replacement), t => t + Math.Clamp(t - start, 0, c.Duration) * (ratio - 1));
    }

    public static Project Split(Project p, Item id, double time) => SplitItems(p, [id], time, out _);

    public static Project SplitAt(Project p, IReadOnlyCollection<Item> selected, double time, out Item[] right)
    {
        HashSet<Item> targets = selected.Count == 0 || selected.All(id => id.Lane == Lane.Video)
            ? [new(Lane.Video, p.Locate(time).Index)]
            : selected.ToHashSet();
        return SplitItems(p, targets, time, out right);
    }

    static Project SplitItems(Project p, HashSet<Item> targets, double time, out Item[] right)
    {
        double minimum = Math.Min(Minimum, 1 / Math.Max(p.Fps, 1)) - Epsilon;
        var added = new List<Item>();
        var cuts = p.Spans().Where(s => targets.Contains(s.Id)).Take(targets.Count)
            .Where(s => time - s.Start >= minimum && s.End - time >= minimum);
        foreach (var lane in cuts.GroupBy(s => s.Id.Lane))
        {
            // Spans are in source array order within each lane. Copy runs of
            // untouched items once, rather than rebuilding an array for each cut.
            T[] Divide<T>(T[] source, Func<T, double, (T Left, T Right)> divide)
            {
                var result = new T[source.Length + lane.Count()];
                int read = 0, write = 0;
                foreach (var span in lane)
                {
                    int count = span.Id.Index - read;
                    Array.Copy(source, read, result, write, count);
                    write += count;
                    read = span.Id.Index;
                    var pair = divide(source[read++], time - span.Start);
                    result[write++] = pair.Left;
                    added.Add(new(lane.Key, write));
                    result[write++] = pair.Right;
                }
                Array.Copy(source, read, result, write, source.Length - read);
                return result;
            }

            p = lane.Key switch
            {
                Lane.Video => p with { Clips = Divide(p.Clips, (v, elapsed) =>
                {
                    var cut = v.In + elapsed * v.Speed;
                    return (v with { Out = cut }, v with { In = cut });
                }) },
                Lane.Zoom => p with { Zooms = Divide(p.Zooms, (z, _) => (z with { End = time }, z with { Start = time })) },
                Lane.Caption => p with { Captions = Divide(p.Captions, (c, _) => (c with { End = time }, c with { Start = time })) },
                Lane.Mark => p with { Annotations = Divide(p.Annotations, (m, _) => (m with { End = time }, m with { Start = time })) },
                Lane.Sound => p with { Audio = Divide(p.Audio, (a, elapsed) =>
                {
                    var cut = a.In + elapsed * a.Speed;
                    return (a with { Out = cut }, a with { In = cut, Start = time });
                }) },
                _ => p
            };
        }
        right = [.. added];
        return p;
    }

    // Clipboard contents are immutable project snapshots. The primary strip
    // inserts at a source cut, while independent cues retain their relative gaps.
    public static Project Paste(Project p, Project source, IEnumerable<Item> ids, double at, out Item[] added)
    {
        added = [];
        var group = ids.ToHashSet();
        var spans = source.Spans().Where(s => group.Contains(s.Id)).ToArray();
        if (spans.Length == 0) return p;
        if (spans[0].Id.Lane == Lane.Video)
        {
            if (p.Source != source.Source) return p;
            var insert = spans.Where(s => s.Id.Lane == Lane.Video).Select(s => source.Clips[s.Id.Index]).ToArray();
            int index = p.Locate(at).Index;
            var item = new Item(Lane.Video, index);
            var split = Split(p, item, at);
            double left = p.StartOf(index);
            if (split != p || at - left > p.Clips[index].Duration * .5) index++;
            double cut = split.StartOf(index), length = insert.Sum(c => c.Duration);
            added = Enumerable.Range(index, insert.Length).Select(i => new Item(Lane.Video, i)).ToArray();
            return Retime(split, Insert(split.Clips, index, insert),
                t => t < cut ? t : t + length, t => t <= cut ? t : t + length);
        }
        double start = spans.Min(s => s.Start);
        double width = spans.Max(s => s.End) - start;
        if (width > p.Duration + Epsilon) return p;
        double delta = Math.Clamp(at, 0, Math.Max(0, p.Duration - width)) - start;
        var placed = new List<Item>();
        T[] Append<T>(Lane lane, T[] existing, T[] input, Func<T, T> shift)
        {
            var items = spans.Where(s => s.Id.Lane == lane).ToArray();
            if (items.Length == 0) return existing;
            var result = new T[existing.Length + items.Length];
            existing.CopyTo(result, 0);
            for (int i = 0; i < items.Length; i++)
            {
                result[existing.Length + i] = shift(input[items[i].Id.Index]);
                placed.Add(new(lane, existing.Length + i));
            }
            return result;
        }
        var next = p with
        {
            Zooms = Append(Lane.Zoom, p.Zooms, source.Zooms, z => z with { Start = z.Start + delta, End = z.End + delta }),
            Captions = Append(Lane.Caption, p.Captions, source.Captions, t => t with { Start = t.Start + delta, End = t.End + delta }),
            Annotations = Append(Lane.Mark, p.Annotations, source.Annotations, m => p.Reframe(m, source) with { Start = m.Start + delta, End = m.End + delta }),
            Audio = Append(Lane.Sound, p.Audio, source.Audio, a => a with { Start = a.Start + delta })
        };
        added = [.. placed];
        return next;
    }

    public static Project Delete(Project p, IEnumerable<Item> ids)
    {
        var selected = ids.ToHashSet();
        if (selected.Count == 0) return p;
        T[] Keep<T>(Lane lane, T[] source) => selected.Any(i => i.Lane == lane)
            ? source.Where((_, i) => !selected.Contains(new(lane, i))).ToArray() : source;
        p = p with
        {
            Captions = Keep(Lane.Caption, p.Captions),
            Annotations = Keep(Lane.Mark, p.Annotations),
            Zooms = Keep(Lane.Zoom, p.Zooms),
            Audio = Keep(Lane.Sound, p.Audio)
        };
        if (p.Clips.Length <= 1 || !selected.Any(i => i.Lane == Lane.Video)) return p;
        if (p.Clips.Select((_, i) => new Item(Lane.Video, i)).All(selected.Contains))
            selected.Remove(new(Lane.Video, 0));
        var cuts = new double[p.Clips.Length + 1];
        var removed = new double[p.Clips.Length + 1];
        for (int i = 0; i < p.Clips.Length; i++)
        {
            double length = p.Clips[i].Duration;
            cuts[i + 1] = cuts[i] + length;
            removed[i + 1] = removed[i] + (selected.Contains(new(Lane.Video, i)) ? length : 0);
        }
        if (removed[^1] <= 0) return p;
        double Map(double t)
        {
            int i = Array.BinarySearch(cuts, t);
            if (i < 0) i = Math.Max(0, ~i - 1);
            return (selected.Contains(new(Lane.Video, i)) ? cuts[i] : t) - removed[i];
        }
        return Retime(p, Keep(Lane.Video, p.Clips), Map);
    }

    public static Project Duplicate(Project p, Item id)
    {
        int i = id.Index;
        var span = p.Spans().First(s => s.Id == id);
        if (id.Lane == Lane.Video) return Paste(p, p, [id], span.End, out _);
        var delta = Math.Min(span.End - span.Start, p.Duration - span.End);
        if (delta <= 0) delta = -Math.Min(span.Start, span.End - span.Start);
        var copy = id.Lane switch
        {
            Lane.Zoom => p with { Zooms = Insert(p.Zooms, i + 1, p.Zooms[i]) },
            Lane.Caption => p with { Captions = Insert(p.Captions, i + 1, p.Captions[i]) },
            Lane.Mark => p with { Annotations = Insert(p.Annotations, i + 1, p.Annotations[i]) },
            Lane.Sound => p with { Audio = Insert(p.Audio, i + 1, p.Audio[i]) },
            _ => p
        };
        return Drag(copy, [new(id.Lane, i + 1)], Grip.Body, delta);
    }

    public static double Constrain(Project p, IReadOnlyList<SpanAt> selected, Grip grip, double delta)
    {
        if (selected.Count == 0) return 0;
        double duration = p.Duration, low = double.NegativeInfinity, high = double.PositiveInfinity;
        foreach (var s in selected)
        {
            var available = Math.Max(0, s.End - s.Start - Minimum);
            double before = s.Start, after = Math.Max(0, duration - s.End);
            if (s.Id.Lane == Lane.Video)
            {
                var clip = p.Clips[s.Id.Index];
                before = clip.In / clip.Speed;
                after = Math.Max(0, (p.SourceDuration - clip.Out) / clip.Speed);
            }
            if (s.Id.Lane == Lane.Sound && grip != Grip.Body)
            {
                var clip = p.Audio[s.Id.Index];
                before = Math.Min(before, clip.In / clip.Speed);
                after = Math.Min(after, Math.Max(0, (clip.SourceDuration - clip.Out) / clip.Speed));
            }
            low = Math.Max(low, grip == Grip.Right ? -available : -before);
            high = Math.Min(high, grip == Grip.Left ? available : after);
        }
        return Math.Clamp(delta, low, high);
    }

    public static Project Drag(Project p, IReadOnlyCollection<Item> ids, Grip grip, double delta)
    {
        if (ids.Count == 0 || !double.IsFinite(delta) || Math.Abs(delta) < Epsilon) return p;
        var set = ids as HashSet<Item> ?? ids.ToHashSet();
        var selected = p.Spans().Where(s => set.Contains(s.Id)).ToArray();
        if (selected.Length == 0) return p;
        var master = selected[0].Id.Lane == Lane.Video;
        if (master && grip == Grip.Body)
        {
            var source = selected[0];
            int target = p.Locate((source.Start + source.End) / 2 + delta).Index;
            return Reorder(p, ids, target > source.Id.Index ? target + 1 : target, out _);
        }
        delta = Constrain(p, selected, grip, delta);
        if (Math.Abs(delta) < Epsilon) return p;
        if (master)
        {
            bool left = grip == Grip.Left;
            var clips = (VideoClip[])p.Clips.Clone();
            var cuts = selected.Where(s => s.Id.Lane == Lane.Video).Select(s => left ? s.Start : s.End).ToArray();
            foreach (var s in selected.Where(s => s.Id.Lane == Lane.Video))
            {
                int index = s.Id.Index;
                var clip = p.Clips[index];
                clips[index] = left
                    ? clip with { In = Math.Max(0, clip.In + delta * clip.Speed) }
                    : clip with { Out = Math.Min(p.SourceDuration, clip.Out + delta * clip.Speed) };
            }
            // Apply all selected edge changes in one pass. A cue ending at a
            // join stays on its left, while one beginning there follows the right.
            double Map(double t, bool end)
            {
                int k = Array.BinarySearch(cuts, t);
                k = k < 0 ? ~k : end ? k : k + 1;
                if (left)
                    return k == 0 ? t : Math.Max(cuts[k - 1] - (k - 1) * delta, t - k * delta);
                return k == cuts.Length ? t + k * delta : Math.Min(cuts[k] + (k + 1) * delta, t + k * delta);
            }
            return Retime(p, clips, t => Map(t, false), t => Map(t, true));
        }
        // Copy only touched lane arrays, once per gesture.
        T[] Copy<T>(Lane lane, T[] items) => selected.Any(s => s.Id.Lane == lane) ? [.. items] : items;
        var result = p with
        {
            Zooms = Copy(Lane.Zoom, p.Zooms),
            Captions = Copy(Lane.Caption, p.Captions),
            Annotations = Copy(Lane.Mark, p.Annotations),
            Audio = Copy(Lane.Sound, p.Audio)
        };
        foreach (var s in selected)
        {
            double a = grip == Grip.Right ? s.Start : s.Start + delta;
            double b = grip == Grip.Left ? s.End : s.End + delta;
            int i = s.Id.Index;
            switch (s.Id.Lane)
            {
                case Lane.Zoom: result.Zooms[i] = p.Zooms[i] with { Start = a, End = b }; break;
                case Lane.Caption: result.Captions[i] = p.Captions[i] with { Start = a, End = b }; break;
                case Lane.Mark: result.Annotations[i] = p.Annotations[i] with { Start = a, End = b }; break;
                case Lane.Sound:
                    var audio = p.Audio[i];
                    var limit = Math.Max(audio.SourceDuration, audio.Out);
                    result.Audio[i] = audio with
                    {
                        Start = a,
                        SourceDuration = limit,
                        In = grip == Grip.Left ? Math.Max(0, audio.In + delta * audio.Speed) : audio.In,
                        Out = grip == Grip.Right ? Math.Min(limit, audio.Out + delta * audio.Speed) : audio.Out
                    };
                    break;
            }
        }
        return result;
    }
}

public sealed class History(Project initial)
{
    readonly List<Project> states = [initial];
    int index;
    string? merging;
    long changed;
    public Project Current => states[index];
    public bool CanUndo => index > 0;
    public bool CanRedo => index + 1 < states.Count;
    public void Commit(Project value, string? group = null)
    {
        if (value == Current) return;
        states.RemoveRange(index + 1, states.Count - index - 1);
        var now = Environment.TickCount64;
        if (group != null && merging == group && now - changed < 650 && index > 0) states[index] = value;
        else
        {
            states.Add(value);
            if (states.Count > 101) states.RemoveAt(0);
            else index++;
        }
        merging = group;
        changed = now;
    }
    public void Undo() { if (CanUndo) index--; merging = null; }
    public void Redo() { if (CanRedo) index++; merging = null; }
}
