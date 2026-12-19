using System.Runtime.InteropServices;

namespace MioStudio.Rendering;

// Each worker keeps one index per layer array. Edits replace the array, so a
// seek, an undo and an export never depend on a previous playback position.
internal sealed class LayerIndex<T>(Func<T, double> start, Func<T, double> end) where T : class
{
    private T[] _source = [];
    private int[]? _order;
    private double[] _maxEnd = [];
    private readonly List<int> _hits = [];
    private readonly List<T> _visible = [];

    internal void Clear()
    {
        _source = [];
        _order = null;
        _maxEnd = [];
        _hits.Clear();
        _visible.Clear();
        _hits.TrimExcess();
        _visible.TrimExcess();
    }

    internal ReadOnlySpan<T> Candidates(T[] source, double time)
    {
        if (_source != source)
        {
            Clear();
            _source = source;
            // Transient drag snapshots often appear for only one frame.
            // The painters already filter short or unindexed ranges exactly.
            return source;
        }
        if (source.Length < 32) return source;
        if (_maxEnd.Length == 0) Build();
        _hits.Clear();
        _visible.Clear();
        Visit(0, source.Length, time);
        if (_order != null)
        {
            // An imported track need not be in chronological order. Restore
            // source order for blending and shortcut/caption placement.
            _hits.Sort();
            foreach (int index in _hits) _visible.Add(source[index]);
        }
        return CollectionsMarshal.AsSpan(_visible);
    }

    private void Build()
    {
        // Reuse the subtree buffer for sort keys. Already chronological tracks
        // need no second array or sort, even with overlapping intervals.
        _maxEnd = new double[_source.Length];
        bool ordered = true;
        for (int i = 0; i < _source.Length; i++)
        {
            _maxEnd[i] = start(_source[i]);
            if (i > 0 && _maxEnd[i] < _maxEnd[i - 1]) ordered = false;
        }
        if (!ordered)
        {
            _order = Enumerable.Range(0, _source.Length).ToArray();
            Array.Sort(_maxEnd, _order);
        }
        Fill(0, _source.Length);
    }

    // A midpoint stores the latest end in its entire subtree. A single very
    // long cue therefore cannot force a scan of every earlier short cue.
    private double Fill(int lo, int hi)
    {
        if (lo >= hi) return double.NegativeInfinity;
        int mid = lo + ((hi - lo) >> 1);
        double last = end(_source[_order?[mid] ?? mid]);
        return _maxEnd[mid] = Math.Max(last, Math.Max(Fill(lo, mid), Fill(mid + 1, hi)));
    }

    private void Visit(int lo, int hi, double time)
    {
        if (lo >= hi) return;
        int mid = lo + ((hi - lo) >> 1);
        if (time >= _maxEnd[mid]) return;
        Visit(lo, mid, time);
        int index = _order?[mid] ?? mid;
        var item = _source[index];
        if (time < start(item)) return;
        if (time < end(item))
        {
            if (_order == null) _visible.Add(item);
            else _hits.Add(index);
        }
        Visit(mid + 1, hi, time);
    }
}
