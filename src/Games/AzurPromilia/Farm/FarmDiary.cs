using Apap.Core;

namespace Apap.Games.AzurPromilia;

// One game session per actual line. A circuit, its retries and its search vertices share the centre visit.
public sealed class FarmDiary
{
    private RunContext? _run;
    private ActivityRecord? _line, _visit;
    private long _last, _capture, _active, _arrival, _checkpoint;
    private bool _scan, _searched, _cleared;
    private string? _lastHit;
    public long? RunId => _run?.Id;

    private DateTimeOffset _nextDay;

    public void Start(RunContext run, Route route, string version)
    {
        _run = run;
        _checkpoint = run.NowMs + 15000;
        var now = DateTimeOffset.Now;
        _nextDay = GameDay.Start(GameDay.Of(now).AddDays(1));
        _line = new(run.Id, run.NextActivity(), route.Id, route.Name, version, now, now, 0, "running");
        run.Journal.SaveActivity(_line);
    }

    internal void Break() => _last = 0;

    internal void Observe(long capture, long at, bool usable)
    {
        if (_line == null || _run == null) return;
        if (!usable) { Break(); return; }
        if (capture == _capture && at <= _last) return;
        var now = DateTimeOffset.UtcNow;
        if (now >= _nextDay) SplitDay(now);
        long gap = at - _last;
        if (capture == _capture && _last > 0 && gap is > 0 and <= 1500) _active += gap;
        (_capture, _last) = (capture, at);
        if (_run.NowMs < _checkpoint) return;
        _checkpoint = _run.NowMs + 15000;
        _run.Journal.SaveActivity(_line with { Ended = now, ActiveMs = _active });
    }

    // Split time at the reset while leaving the search open. Only its final segment can settle it.
    private void SplitDay(DateTimeOffset now)
    {
        if (_line == null || _run == null || now < _nextDay) return;
        var end = _nextDay.AddMilliseconds(-1);
        _run.Journal.SaveActivity(_line with { Ended = end, ActiveMs = _active, Result = "segment" });
        _line = _line with { Sequence = _run.NextActivity(), Started = _nextDay, Ended = now };
        _run.Journal.SaveActivity(_line);
        if (_visit != null)
        {
            _run.Journal.SaveActivity(_visit with { Ended = end, ActiveMs = _active - _arrival, Result = "segment" });
            _visit = _visit with { Sequence = _run.NextActivity(), Started = _nextDay, Ended = now };
            _run.Journal.SaveActivity(_visit);
        }
        _active = _arrival = 0;
        _nextDay = GameDay.Start(GameDay.Of(now).AddDays(1));
    }

    public void Enter(Waypoint point, string mode, string? subject = null)
    {
        if (_line == null || _run == null) return;
        if (_visit is { } open && open.Position == point.Position && open.Layer == point.Layer && open.Mode == mode)
        {
            if (subject != null) _visit = open with { Subject = subject };
            return;
        }
        Leave(false);
        SplitDay(DateTimeOffset.Now);
        _arrival = _active;
        _scan = _searched = _cleared = false;
        _visit = _line with { Sequence = _run.NextActivity(), Position = point.Position, Layer = point.Layer,
            Started = DateTimeOffset.Now, Mode = mode, Subject = subject, Result = "interrupted" };
        _run.Journal.SaveActivity(_visit with { Ended = _visit.Started });
    }

    internal void Scanned() { if (_visit != null) _scan = true; }
    internal void Searched() { if (_visit != null) _searched = true; }
    public void Cleared() { if (_visit is { Subject: null }) _cleared = true; }

    public void Boss(Waypoint point, string subject, DateTimeOffset time, string mode, long cooldownMs)
    {
        Enter(point, mode, subject);
        Finish("boss", _scan, time, subject, cooldownMs);
    }

    public void UnverifiedBoss(Waypoint point, string subject, string mode)
    {
        // Close the visit before route advancement can settle it as an empty search.
        Enter(point, mode, subject);
        Finish("unverified", false, DateTimeOffset.Now, null, 0);
    }

    public void Found(string evidence)
    {
        if (_run == null || _line == null || _lastHit == evidence) return;
        _lastHit = evidence;
        var now = DateTimeOffset.Now;
        SplitDay(now);
        // A confirmed find on the way to a station belongs to the line only.
        _visit ??= _line with { Sequence = _run.NextActivity(), Started = now, Mode = "travel" };
        Finish("found", _visit.Position != null && _scan && _searched, now, evidence, 0);
    }

    public void Leave(bool completed, long cooldownMs = 0)
    {
        if (_visit == null) return;
        bool cleared = completed && _cleared;
        bool searched = completed && _scan && (_searched || cleared);
        Finish(cleared ? "clear" : searched ? "empty" : completed && !_scan ? "unobserved" : "interrupted",
            searched, DateTimeOffset.Now, null, cooldownMs);
    }

    private void Finish(string result, bool searched, DateTimeOffset now, string? evidence, long cooldownMs)
    {
        if (_run == null || _visit == null) return;
        SplitDay(now);
        _run.Journal.SaveActivity(_visit with { Result = result, Ended = now, Searched = searched,
            ActiveMs = _visit.Position.HasValue ? _active - _arrival : 0, Evidence = evidence, CooldownMs = cooldownMs });
        _visit = null;
    }

    public void End(string result)
    {
        if (_line == null || _run == null) return;
        Leave(false);
        var now = DateTimeOffset.Now;
        SplitDay(now);
        _run.Journal.SaveActivity(_line with { Ended = now, ActiveMs = _active, Result = result });
        _line = null;
        _run = null;
    }
}
