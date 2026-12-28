using Apap.Games.AzurPromilia.Base;

namespace Apap.Games.AzurPromilia.Vision;

public readonly record struct BossReading(int Dots, double? Ratio)
{
    internal const int Left = 651, Right = 1271, Top = 92, Bottom = 103;

    // A generic red contour aligned with the fixed HUD is not an independent
    // target. Keep ordinary floating bars elsewhere available for combat.
    internal static bool AtSlot(double left, double y) =>
        y is >= Top - 3 and <= Bottom + 3 && Math.Abs(left - Left) <= 12;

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

    // A real hit may remove a healthy bar. It still requires an active re-lock.
    public static bool Terminal(int dots, double? fraction) =>
        dots is 0 or 1 && fraction is >= 0 and <= .25;

    public const int ReviewMs = 9500;
    internal const int ProbeClearMs = 3000;
    public static int ClearTime(int dots, double? fraction) =>
        Terminal(dots, fraction) ? TargetGraceMs : ProbeClearMs;

    public static bool MayReview(int dots, double? fraction, bool fought, bool uninterrupted,
        bool inCombat, long missingMs, bool checkedLock = false, bool panelHit = false)
    {
        if (!fought || !uninterrupted || inCombat) return false;
        if (fraction is not (>= 0 and <= 1) && !(fraction == null && panelHit && checkedLock)) return false;
        int required = ClearTime(dots, fraction);
        return missingMs >= required && missingMs < ReviewMs &&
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

// Count the extra bars, not momentary changes between zero and one pip.
// Keep an unresolved transition through a HUD loss, even when hit history expires.
internal sealed class BossPhase
{
    private readonly ConfirmTracker _multi = new(5, 3);
    private readonly ConfirmTracker _refill = new(2, 2);
    private int _single, _extras;
    private double? _lastMulti;
    private bool _suspect;
    public bool AwaitingRefill { get; private set; }
    public bool Uncertain => AwaitingRefill || _suspect;

    public bool Observe(BossReading bar)
    {
        bool extra = bar.Dots >= 2;
        bool confirmed = _multi.ConfirmCurrent(extra);
        if (extra)
        {
            _refill.Reset();
            _extras++;
            _suspect = _single < 3 || _extras >= 2;
            // A first glimpse of several bars is unsafe for an opening kill.
            // Once a single bar is established, use a 3-of-5 vote to change phase.
            if (confirmed || _single < 3 && _extras >= 2)
                AwaitingRefill = true;
            if (bar.Ratio.HasValue) _lastMulti = bar.Ratio;
            return false;
        }
        _extras = 0;
        _single = Math.Min(3, _single + 1);
        if (!AwaitingRefill)
        {
            if (_single >= 3) { _suspect = false; _lastMulti = null; }
            return false;
        }
        // When the last hit removes most of the previous bar in one go, two
        // readings near full with fewer pips can confirm a smaller visible rise.
        bool rise = bar.Ratio is double hp && hp > .25 &&
            (bar.Dots == 1 && (_lastMulti is double old ? hp - old >= .25 || hp >= .90 && hp - old >= .10 : hp > .50)
             || bar.Dots == 0 && _lastMulti < .15 && hp > .50);
        if (!rise && bar.Ratio is double lower && (_lastMulti == null || lower < _lastMulti))
            _lastMulti = lower;
        if (!_refill.ConfirmCurrent(rise)) return false;
        Reset();
        _single = 3;
        return true;
    }

    // Preserve the known phase and its safety veto across blind intervals,
    // but never join votes from opposite sides of an interruption.
    public void BreakSamples()
    {
        _multi.Reset();
        _refill.Reset();
        _extras = 0;
        if (_single < 3) _single = 0;
    }

    public void Reset()
    {
        BreakSamples();
        _single = 0;
        _lastMulti = null;
        AwaitingRefill = _suspect = false;
    }
}

// One encounter per station and spawn. The two combat loops own their inputs;
// both feed observations here and ask the same question before writing a kill.
internal sealed class BossEncounter
{
    private readonly BossPhase _phase = new();
    private BossOpening _opening;
    private BossReviewClock _clock;
    private long _sample, _measured, _hidden, _missing, _phaseAt;
    private double? _previous, _rise;
    private long _hitAt, _lockAt, _riseAt;
    private double? _drop;
    private bool _clean, _resetting, _reacquired;
    private long _probeAt;
    private readonly ConfirmTracker _tail = new(2, 2);
    private bool _low;
    private readonly ConfirmTracker _drops = new(4, 2);
    private bool _damage, _comboHit, _ultimate;
    private bool _freshHit;
    public bool Fought { get; private set; }
    public bool Locked { get; private set; }
    public bool Multi => _phase.Uncertain;
    public bool Hit => _damage || _comboHit || _opening.Hit || _low && Fought && Health <= .05;
    public bool Watching => LastSeen != 0;
    public bool CanSearch => Pending && _clean && ClearMs >= BossOutcome.TargetGraceMs;
    public bool Reviewing => _missing != 0;
    public string Reason => _reacquired ? "relocked" : Multi ? "phase" : _resetting ? "refill" : !Locked ? "no-lock" :
        !Fought ? "no-fight" : !Hit ? "no-hit" : !StrongTail && (!_freshHit || !EnoughDamage) ? "stale-hit" :
        !Health.HasValue && !_opening.Hit ? "no-fill" : !_clean ? "not-clear" : "review";
    public bool Burst => _opening.Hit && !Terminal;
    public double? Health { get; private set; }
    public int Dots { get; private set; }
    public bool Terminal => !Multi && BossOutcome.Terminal(Dots, Health);
    private bool StrongTail => Terminal && _low && (Health <= .05 || _freshHit);
    private bool EnoughDamage => _opening.Hit || _damage || Health is < .90 && _comboHit;
    public long ClearMs => _clock.ClearMs;
    public bool SawLock => _clock.SawLock;
    public long LastSeen { get; private set; }
    public string Describe() => $"reason={Reason} dots={Dots} hp={Health:P1} fought={Fought} locked={Locked} " +
        $"hit={Hit} clear={ClearMs}ms star={SawLock}";
    public bool Probed => _probeAt != 0;
    public void Probe(long at) => _probeAt = at;
    public bool Pending => Reviewing && !_reacquired && !Multi && !_resetting && Locked && Fought && Hit &&
        (StrongTail || _freshHit && EnoughDamage) && (Health.HasValue || _opening.Hit);
    public long Deadline => _missing + BossOutcome.ReviewMs;
    public bool NeedsProbe => Pending && !Probed && !StrongTail && ClearMs >= BossOutcome.ProbeClearMs;
    public bool Ready(long at) => CanSearch && _hidden == 0 && at == _sample && at < Deadline &&
        (!Probed || at - _probeAt >= 330) && (StrongTail || Probed && ClearMs >= BossOutcome.ProbeClearMs) &&
        BossOutcome.MayReview(Dots, Health, Fought, true, false, ClearMs, Probed, _opening.Hit);

    public void Reset(bool keepPhase = false)
    {
        if (keepPhase) _phase.BreakSamples();
        else
        {
            _phaseAt = 0;
            _phase.Reset();
        }
        _sample = _measured = _hidden = _missing = LastSeen = 0;
        ResetFill();
        Dots = 0;
        _lockAt = 0;
        _probeAt = 0;
        _reacquired = _clean = Fought = Locked = _ultimate = false;
        _clock = default;
        _opening = default;
    }

    // Only a known cinematic may bridge a long gap. Hidden time never counts
    // as a clean view. Repeated calls cannot extend the animation indefinitely.
    public void Hide(long at, bool ultimate)
    {
        if (_sample == 0 || at <= _sample) return;
        if (_hidden == 0)
        {
            _hidden = _sample;
            _ultimate = ultimate;
            _phase.BreakSamples();
            _rise = null;
        }
        _clean = false;
        _clock = default;
        if (at - _hidden > (_ultimate ? 6000 : 1200)) Reset(keepPhase: true);
    }

    private bool Sample(long at, out long elapsed)
    {
        elapsed = at - _sample;
        if (elapsed <= 0) return false;
        if (_sample != 0 && at - (_hidden == 0 ? _sample : _hidden) > (_ultimate ? 6000 : 1200))
            Reset(keepPhase: true);
        if (_hidden != 0)
        {
            if (_ultimate)
            {
                if (_missing != 0) _missing += at - _hidden;
                if (_hitAt != 0) _hitAt += at - _hidden;
            }
            _hidden = 0;
            _ultimate = false;
            elapsed = 0;
        }
        _sample = at;
        return true;
    }

    public bool ObservePhase(long at, BossReading bar)
    {
        if (_phaseAt >= at) return false;
        if (_phaseAt != 0 && at - _phaseAt > 1200) _phase.BreakSamples();
        _phaseAt = at;
        return _phase.Observe(bar);
    }

    public bool Read(long at, BossReading bar, bool fighting, bool locked, bool combo, bool opening)
    {
        if (!Sample(at, out _)) return false;
        if (Reviewing && !_opening.Recent(at)) _opening = default;
        _probeAt = 0;
        _reacquired = false;
        _missing = 0;
        _clock = default;
        _clean = false;
        LastSeen = at;
        bool shifted = ObservePhase(at, bar);
        Dots = Multi ? Math.Max(2, bar.Dots) : Math.Min(1, bar.Dots);
        if (shifted)
        {
            ResetFill();
            _opening = default;
        }
        if (bar.Ratio is double hp) Measure(at, hp);
        else if (at - _measured > (Terminal ? 6000 : 1200)) ResetFill();
        if (locked) _lockAt = at;
        Locked |= locked;
        Fought |= fighting || locked && combo;
        if (opening && !Multi && !_resetting) _opening.Read(at, bar, locked, true, combo);
        else _opening = default;
        if (combo && locked && bar.Ratio is > 0 && !_resetting)
        {
            _comboHit = true;
            _hitAt = at;
        }
        Fought |= Locked && (_damage || _comboHit || _opening.Hit);
        return shifted;
    }

    private void ResetFill()
    {
        Health = _previous = _rise = _drop = null;
        _damage = _comboHit = _freshHit = _resetting = false;
        _hitAt = _measured = _riseAt = 0;
        _low = false;
        _tail.Reset();
        _drops.Reset();
    }

    private void Measure(long at, double hp)
    {
        // Keep a confirmed sliver through unreadable frames, but do not use
        // a single old sample as the first half of a new two-frame decision.
        if (_measured != 0 && at - _measured > 1200)
        {
            _drops.Reset();
            _drop = _previous = null;
            if (!_low) _tail.Reset();
        }
        // The first bright flash cannot replace a reliable sliver. A possible
        // respawn blocks review immediately. Confirm the new fill on a second frame.
        if (Health is double last && hp - last > .04)
        {
            _resetting = hp > .25 && (hp - last >= .20 || hp > .90 || last <= .25);
            if (_rise is not double prior || at - _riseAt > 1200 || Math.Abs(prior - hp) > .06)
            {
                _riseAt = at;
                _rise = hp;
                return;
            }
            if (_resetting)
            {
                ResetFill();
                Locked = Fought = false;
                _lockAt = 0;
                _opening = default;
            }
        }
        _rise = null;
        _resetting = false;
        _measured = at;
        // Require a step down with a second lower reading, or two separate
        // decreases. One spurious high column must not create lasting damage.
        bool fall = Health - hp >= .01;
        bool stepped = _drops.ConfirmCurrent(fall);
        if (stepped || _drop is double before && before - hp >= .025)
        {
            _damage = true;
            _hitAt = at;
        }
        _drop = fall && _previous - hp >= .025 && Health - hp >= .025 ? Health : null;
        _previous = Health;
        Health = hp;
        _low = _tail.ConfirmCurrent(Terminal);
        if (_low && _previous - hp >= .025)
        {
            _hitAt = at;
            _damage = true;
        }
    }

    // True only on the observation that expires the review. Do not renew the
    // timeout on a star, a combo, a probe, or a failed position measurement.
    public bool Missing(long at, bool fighting, bool locked, bool combo, bool readable = true)
    {
        if (!Sample(at, out long elapsed) || LastSeen == 0) return false;
        if (_missing == 0)
        {
            _missing = at;
            _phase.BreakSamples();
            _rise = null;
            if (!_opening.Recent(at)) _opening = default;
            _freshHit = _opening.Hit || _hitAt != 0 && at - _hitAt <= 2200;
        }
        if (at >= Deadline)
        {
            Reset(keepPhase: true);
            return true;
        }
        // A star after an active probe is stronger than a residual lock at
        // disappearance. Require a live panel again before reconsidering.
        if (Probed && (fighting || locked || combo)) _reacquired = true;
        if (readable && combo)
        {
            _opening.Missing(at, true);
            if (Locked && at - _lockAt <= BossOpening.WindowMs && Health.HasValue)
                _freshHit = _comboHit = true;
            _freshHit |= _opening.Hit;
            Fought |= Locked && Hit;
        }
        _clean = readable && !fighting && !locked && !combo;
        _clock.Advance(elapsed, readable, fighting, locked, combo);
        return false;
    }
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
    internal bool SawLock { get; private set; }

    public void Advance(long elapsed, bool visible, bool fighting, bool locked = false, bool combo = false)
    {
        SawLock |= locked;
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
