namespace Darwinbots.Desktop.Services;

// A snapshot reports the engine's processing rate. Only the game clock includes
// the frame limit, UI work and deliberate waits between mission cycles.
internal sealed class PondClock(TimeProvider? provider = null)
{
    private readonly TimeProvider _time = provider ?? TimeProvider.System;
    private long _start;
    private ulong _cycle;
    public double? Rate { get; private set; }

    public void Reset(ulong cycle)
    {
        _cycle = cycle;
        _start = _time.GetTimestamp();
        Rate = null;
    }

    public void Sample(ulong cycle)
    {
        if (cycle < _cycle)
        {
            Reset(cycle);
            return;
        }
        var now = _time.GetTimestamp();
        var seconds = _time.GetElapsedTime(_start, now).TotalSeconds;
        if (seconds < .75) return;
        Rate = (cycle - _cycle) / seconds;
        _cycle = cycle;
        _start = now;
    }
}
