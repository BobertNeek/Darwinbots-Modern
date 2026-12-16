namespace Darwinbots.Desktop.Services;

// Avalonia can deliver frames less often than the selected mission speed.
// Carry fractional cycles into the next frame and cap catch-up after a stall.
internal sealed class MissionPace(TimeProvider? provider = null)
{
    private readonly TimeProvider _time = provider ?? TimeProvider.System;
    private long? _last;
    private double _remainder;
    private int _speed;

    internal void Reset()
    {
        _last = null;
        _remainder = 0;
    }

    internal uint Batch(int speed)
    {
        if (speed != _speed) { Reset(); _speed = speed; }
        if (speed == 0) return 1;
        if (speed >= 3) return 16;
        var now = _time.GetTimestamp();
        var elapsed = _last is { } last ? _time.GetElapsedTime(last, now).TotalSeconds : .04;
        _last = now;
        var rate = speed == 1 ? 25 : 100;
        var due = _remainder + Math.Min(.2, elapsed) * rate;
        var whole = Math.Floor(due);
        _remainder = due - whole;
        return (uint)Math.Max(1, whole);
    }
}
