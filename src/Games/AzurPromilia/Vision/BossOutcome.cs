namespace Apap.Games.AzurPromilia.Vision;

public readonly record struct BossReading(int Dots, double? Ratio)
{
    internal const int Left = 651, Right = 1271, Top = 92, Bottom = 103;

    // EnemyBars estimates the full slot from height. Only the left edge and
    // visible fill can be compared to the native reading in 1080p coordinates.
    internal bool MatchesFill(double left, double y, int width) =>
        Ratio is > 0 && y is >= Top and <= Bottom && Math.Abs(left - Left) <= 8 &&
        Math.Abs(left + width - (Left + Ratio.Value * (Right - Left))) <= 8;
}

public static class BossOutcome
{
    public const int TargetGraceMs = 1600;

    // Search within the current fight. Never advance the last target timestamp on a probe.
    public static bool SearchAgain(long gapMs, long remainingMs) =>
        gapMs is >= TargetGraceMs and < 10000 && remainingMs > 0;

    // A single-bar boss has no pips. A positive reading still belongs to
    // the current encounter when the generic enemy contour gets too short.
    public static bool Continues(BossReading? bar, bool fought, bool locked) =>
        fought && bar is { Ratio: > 0 } hp && (hp.Dots > 0 || locked);

    // Only a terminal reading can skip the facing and lock check.
    public static bool Terminal(int dots, double? fraction) =>
        dots is 0 or 1 && fraction is >= 0 and <= .25;

    public static bool KeepFinalFill(BossReading measured, BossReading current, long elapsed) =>
        elapsed is >= 0 and <= 900 && measured.Dots == current.Dots && current.Ratio == null &&
        measured.Dots is 0 or 1 && measured.Ratio is >= 0 and <= 1;

    public static int ClearTime(int dots, double? fraction) =>
        Terminal(dots, fraction) ? 1600 : 3000;

    public static bool MayReview(int dots, double? fraction, bool fought, bool uninterrupted,
        bool inCombat, long missingMs, bool checkedLock = false, bool panelHit = false)
    {
        if (!fought || !uninterrupted || inCombat) return false;
        if (fraction is not (>= 0 and <= 1) && !(fraction == null && panelHit && checkedLock)) return false;
        int required = ClearTime(dots, fraction);
        return missingMs >= required && missingMs < required + 3800 &&
            (Terminal(dots, fraction) || checkedLock && dots is 0 or 1);
    }
}

// A short-lived lock on the fixed boss UI can precede the first combat frame.
// A combo on that frame or just after it supplies hit evidence. Neither the
// attack command nor an isolated pip, star or empty screen can start a review.
internal struct BossOpening
{
    internal const int WindowMs = 1200;
    private long? _lockedAt;
    public bool Hit { get; private set; }

    public void Read(long at, BossReading bar, bool locked, bool panel, bool combo)
    {
        if (!Recent(at)) this = default;
        if (bar.Dots is not (0 or 1) || !(bar.Ratio > 0 || panel))
        {
            this = default;
            return;
        }
        if (locked && !Hit) _lockedAt = at;
        Hit |= combo && _lockedAt.HasValue;
    }

    public readonly bool Recent(long at) => _lockedAt is long seen && at - seen is >= 0 and <= WindowMs;
    public void Missing(long at, bool combo) => Hit |= combo && Recent(at);
}

// A short loss of the world HUD can interrupt the kill check without ending
// the fight. Never use this memory as proof of a lock or a defeat.
public struct BossContact
{
    private long? _last;
    private bool _hadLock;

    public readonly bool Recent(long at) =>
        _last is long seen && at - seen is >= 0 and < BossOutcome.TargetGraceMs;

    // A cracked fill can leave just the pips. Bridge only an existing fight.
    // Neither a pip nor a lock refreshes the timestamp of a real HP reading.
    public readonly bool BridgePips(long at, BossReading? bar, bool locked) =>
        bar is { Dots: > 0, Ratio: null } && _last is long seen && at >= seen &&
        (locked || at - seen < 4000);

    public readonly bool CanResume(long at, BossReading? bar) =>
        BossOutcome.Continues(bar, Recent(at), _hadLock);

    // The skill sequence bounds this pause. It can extend a live contact,
    // never start one or add a lock observation.
    public void WaitForSkill(long at)
    {
        if (Recent(at)) _last = at;
    }

    public void Observe(long at, BossReading bar, bool locked)
    {
        if (bar.Ratio is not > 0 || _last > at) return;
        _hadLock = locked || Recent(at) && _hadLock;
        _last = at;
    }
}

// Once extra bars have been seen, losing pips during the old bar's last
// hit is ambiguous. Require a refill before trusting a low final bar.
public struct BossPhase
{
    private double? _lastMulti;
    private bool _extraPip, _sawFinalRefill;
    public bool AwaitingRefill { get; private set; }

    // After a confirmed final refill the fill can still move a few columns
    // during a one-frame pip flash. Never bridge gaps or two multi-pip frames.
    public bool ObserveStation(BossReading? previous, BossReading bar)
    {
        bool stable = previous?.Ratio is double before && before > 0 && bar.Ratio is double after &&
            (before == after || _sawFinalRefill && before > .25 && after > .25 && Math.Abs(before - after) <= .02);
        if (_extraPip && stable && previous is { Dots: 2 } && bar.Dots == 1)
        {
            _extraPip = AwaitingRefill = false;
            _lastMulti = null;
            return false;
        }
        bool multi = AwaitingRefill;
        _extraPip = !multi && stable && previous is { Dots: 1 } && bar.Dots == 2;
        Observe(bar.Dots, bar.Ratio);
        if (!multi || AwaitingRefill) return false;
        _sawFinalRefill = true;
        return true;
    }

    public void Observe(int dots, double? ratio)
    {
        if (dots >= 2)
        {
            AwaitingRefill = true;
            // A pip-only frame must not erase the last measured fill.
            if (ratio.HasValue) _lastMulti = ratio;
        }
        // Losing a pip plus a few brighter columns is not a refill.
        else if (AwaitingRefill && ratio is > .25 and <= 1 &&
            (dots == 1 && (_lastMulti is double previous ? ratio - previous >= .25 : ratio > .5) ||
             dots == 0 && _lastMulti is < .15 && ratio > .5))
            this = default;
    }
}

// S reuses the three residual probes for the final lock check. A burst
// still requires a visible hit, a longer clear interval and a clean exit.
public struct ShinyBossEvidence
{
    private long _seen, _sample;
    private bool _unlocked, _fought;
    private int _dots;
    private double? _ratio;
    private BossOpening _opening;
    private BossReviewClock _clock;
    private BossPhase _phase;
    public bool Pending { get; private set; }

    // The fixed strip can establish a phase even while an add is selected.
    // Only a new visit or session reset forgets that the boss had multiple bars.
    public void BreakObservation(BossReading? visible = null)
    {
        var phase = _phase;
        if (visible is { } hp) phase.Observe(hp.Dots, hp.Ratio);
        this = default;
        _phase = phase;
    }

    public readonly bool Burst => _opening.Hit && !BossOutcome.Terminal(_dots, _ratio);
    public readonly bool Watching => Pending || _opening.Recent(_sample);
    public readonly bool WaitForClear => Pending && _clock.ClearMs < BossOutcome.ClearTime(_dots, _ratio);

    public void Read(long at, int dots, double? ratio, bool fighting, bool locked, bool combo = false, bool panel = false, bool opening = false)
    {
        // The generic combat contour disappears below 110 pixels. Keep its
        // evidence only across consecutive locked readings of this same bar.
        bool continued = _fought && at > _sample && at - _sample <= 1200 &&
            dots == _dots && ratio <= _ratio;
        _phase.Observe(dots, ratio);
        _clock = default;
        _fought = _unlocked = Pending = false;
        if (_sample != _seen) _opening = default;
        if (opening && !_phase.AwaitingRefill) _opening.Read(at, new(dots, ratio), locked, panel, combo);
        else _opening = default;
        _fought = locked && ratio.HasValue && (fighting || continued);
        Pending = _opening.Hit || !_phase.AwaitingRefill && _fought && BossOutcome.Terminal(dots, ratio);
        _seen = _sample = at;
        _dots = dots;
        _ratio = ratio;
    }

    public void Missing(long at, bool fighting, bool locked, bool combo)
    {
        _fought = false;
        if (at <= _sample || !Watching) return;
        if (locked && _unlocked || at - _sample > 1200 || at - _seen >= BossOutcome.ClearTime(_dots, _ratio) + 3800)
        {
            BreakObservation();
            return;
        }
        _opening.Missing(at, combo);
        Pending |= _opening.Hit;
        _unlocked |= !locked;
        _clock.Advance(at - _sample, true, fighting, locked, combo);
        _sample = at;
    }

    public readonly bool Confirmed(long at, int probes, bool sawStar) =>
        Pending && at == _sample && probes == 3 && !sawStar &&
        BossOutcome.MayReview(_dots, _ratio, true, true, false, _clock.ClearMs,
            checkedLock: _opening.Hit, panelHit: _opening.Hit);
}

// Per-session timing applies only to the optional read. Normal screen matches
// remain authoritative on every observation, including during the cooldown.
internal sealed class RevivalProbe
{
    private const int EarlyIntervalMs = 2500, PanelIntervalMs = 1200;
    private long _riskUntil, _nextHud;
    private long? _lastRead;

    public void Reset()
    {
        _riskUntil = _nextHud = 0;
        _lastRead = null;
    }

    public void Observe(long at, bool atRisk) => _riskUntil = atRisk ? at + 4000 : 0;

    public bool CheckHud(long at)
    {
        if (at >= _riskUntil || at < _nextHud || _lastRead is long last && at - last < EarlyIntervalMs) return false;
        _nextHud = at + 500;
        return true;
    }

    public bool TryRead(long at, bool panel = false, bool missingHud = false, bool title = false,
        bool button = false, bool blocked = false)
    {
        if (blocked || title && button) return false;
        bool likely = panel || title || button;
        if (!likely && (!missingHud || at >= _riskUntil)) return false;
        if (_lastRead is long last && at - last < (likely ? PanelIntervalMs : EarlyIntervalMs)) return false;
        _lastRead = at;
        return true;
    }
}

public struct PartyEvidence
{
    public static bool Recovered(double first, double second, double third) =>
        Mask(first, second, third, .20) != 0;

    private int _known;
    private int _pending;
    private long _lastSample, _firstAt, _lastAt;
    private int _samples, _survivors;
    public int HealingSlots { get; private set; }
    public readonly bool CheckingPartial => _pending != 0;
    public int Fallen { get; private set; }
    public readonly bool Alive => _known != Fallen;
    public bool NearWipe { get; private set; }
    public static bool RecoveredSlots(int slots, double first, double second, double third) =>
        slots != 0 && (slots & Mask(first, second, third, .20)) == slots;

    public readonly bool Partial(int count, int members = 7, int main = 0)
    {
        // Teleport is only safe with positive evidence of a surviving party member.
        // An actual wipe must wait for the game's revival dialog.
        int lost = Fallen & members;
        return count >= 0 && _survivors != 0 && lost != 0 && (lost == members || (lost & main) != 0 ||
            count is 1 or 2 && System.Numerics.BitOperations.PopCount((uint)lost) >= count);
    }

    public void CancelPartial() => _pending = _samples = HealingSlots = 0;

    public bool ConfirmPartial(int count, long sample, long at, int members = 7, int main = 0)
    {
        if (!Partial(count, members, main))
        {
            CancelPartial();
            return false;
        }
        if (_pending != 0 && (sample <= _lastSample || at <= _lastAt)) return false;
        int lost = Fallen & members;
        if (_pending != lost || at - _lastAt > 1500)
        {
            _pending = lost;
            _firstAt = at;
            _samples = 0;
        }
        (_lastSample, _lastAt) = (sample, at);
        if (++_samples < 4 || at - _firstAt < 1800) return false;
        CancelPartial();
        HealingSlots = lost;
        return true;
    }

    public static bool LiveCombatHud(bool fighting, bool bossBar, bool transition, int active) =>
        !transition && (fighting || bossBar) && active is >= 1 and <= 3;

    public bool SuspectWipe(double first, double second, double third)
    {
        _survivors = Mask(first, second, third, .08);
        _known |= _survivors;
        int remaining = Mask(first, second, third, .03);
        Fallen = _known & ~remaining;
        // Use the whole HUD, not the rotation. A single known slot may just be a solo party.
        NearWipe = remaining == 0 || System.Numerics.BitOperations.IsPow2((uint)remaining) &&
            (Fallen != 0 || Mask(first, second, third, .25) == 0);
        return _known == 0 ? Mask(first, second, third, .02) == 0 : Fallen == _known;
    }

    private static int Mask(double a, double b, double c, double threshold) =>
        (a > threshold ? 1 : 0) | (b > threshold ? 2 : 0) | (c > threshold ? 4 : 0);
}

public struct BossReviewClock
{
    internal const int ComboHoldMs = 1800;
    private bool _visible;
    private long _comboHoldMs;
    public long ClearMs { get; private set; }

    public void Advance(long elapsed, bool visible, bool fighting, bool locked = false, bool combo = false)
    {
        _comboHoldMs = combo ? ComboHoldMs : Math.Max(0, _comboHoldMs - Math.Max(0, elapsed));
        if (fighting || locked || _comboHoldMs > 0)
        {
            _visible = false;
            ClearMs = 0;
        }
        else
        {
            if (_visible && visible && elapsed > 0) ClearMs += elapsed;
            _visible = visible;
        }
    }
}
