namespace MioStudio.Rendering;

// A worker reuses its dispatch slots across scene draws and
// exposure passes. No dedicated threads and no allocation per scanline.
internal sealed class RowWorkers
{
    private sealed class Part(RowWorkers owner, int index) : IThreadPoolWorkItem
    {
        public void Execute() => owner.Process(index);
    }

    private readonly object _gate = new();
    private readonly List<Part> _slots = [];
    private Action<int>? _action;
    private Exception? _failure;
    private int _remaining;

    public void Run(int count, Action<int> draw)
    {
        if (count == 1) { draw(0); return; }
        while (_slots.Count < count - 1) _slots.Add(new(this, _slots.Count + 1));
        _remaining = count;
        _failure = null;
        _action = draw;
        for (int i = 0; i < count - 1; i++)
            if (!ThreadPool.UnsafeQueueUserWorkItem(_slots[i], preferLocal: false)) Process(i + 1);
        Process(0);
        // Even on a failed row every other reader must finish before the
        // bitmaps are reused or disposed by the caller.
        lock (_gate)
        {
            while (_remaining != 0) Monitor.Wait(_gate);
            _action = null;
            if (_failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(_failure);
        }
    }

    private void Process(int index)
    {
        try { _action!(index); }
        catch (Exception ex) { Interlocked.CompareExchange(ref _failure, ex, null); }
        finally
        {
            lock (_gate)
                if (--_remaining == 0) Monitor.Pulse(_gate);
        }
    }
}
