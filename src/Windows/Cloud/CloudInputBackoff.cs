namespace Apap.Windows;

// Accessed under the device lifecycle lock. An idle interval ends a burst, but
// a successful surface probe alone is not evidence of working game input.
internal struct CloudInputBackoff
{
    private long _last;
    public int Count { get; private set; }

    public int Fail(long now, int? networkMs)
    {
        Count = now - _last > 30000 ? 1 : Math.Min(Count + 1, 6);
        _last = now;
        int settle = Math.Clamp(450 + (networkMs ?? 0), 450, 1000);
        return Math.Min(10000, settle << (Count - 1));
    }
}
