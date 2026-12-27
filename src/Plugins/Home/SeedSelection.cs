namespace Apap.Plugins.Home;

internal struct SeedApproach
{
    private long? _since;
    private int _samples;
    public int Reentries { get; private set; }

    public void ResetArrival()
    {
        _since = null;
        _samples = 0;
    }

    public bool Stable(long captured, bool ready)
    {
        if (!ready) { ResetArrival(); return false; }
        _since ??= captured;
        return ++_samples >= 3 && captured - _since.Value >= 1000;
    }

    public bool TryReenter()
    {
        if (Reentries >= 2) return false;
        Reentries++;
        return true;
    }
}

// Only before checkout. A missing receipt must never trigger another transaction.
internal struct SeedSelection
{
    private long _after;
    public int Attempts { get; private set; }

    public void Sent(long now) => _after = now + 1800;

    public string? Retry(long now, bool confirming, bool offer, bool max, bool buy)
    {
        if (now < _after || Attempts >= 2 || buy || offer == max || max && !confirming) return null;
        Attempts++;
        Sent(now);
        return offer ? "offer" : "max";
    }
}
