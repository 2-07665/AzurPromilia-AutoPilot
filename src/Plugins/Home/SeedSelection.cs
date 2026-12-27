namespace Apap.Plugins.Home;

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
