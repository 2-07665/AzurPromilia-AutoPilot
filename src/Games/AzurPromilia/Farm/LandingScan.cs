using Apap.Core;
using Apap.Games.AzurPromilia.Base;

namespace Apap.Games.AzurPromilia.Farm;

internal enum LandingDecision { Wait, Dismount, Released, Landed, StillMounted, Timeout }

internal sealed class LandingSettle
{
    private readonly ConfirmTracker _remounted = new(2, 2);
    private long? _since, _started, _released;
    private long _lastPress;
    public long? Since => _since;
    public int Attempts { get; private set; }
    public void Reset()
    {
        _started = _released = null;
        Attempts = 0;
        _lastPress = 0;
        LoseView();
    }

    public void LoseView()
    {
        _since = null;
        _remounted.Reset();
    }

    // A release starts a bounded confirmation window. A new press after a
    // confirmed remount can start another one, a flickering icon cannot.
    public LandingDecision Observe(long now, long capturedMs, bool visible, bool mounted)
    {
        _started ??= now;
        bool expired = now - (_released ?? _started.Value) >= 6000;
        if (!visible || capturedMs < _lastPress)
        {
            LoseView();
            return expired ? LandingDecision.Timeout : LandingDecision.Wait;
        }
        if (Ready(capturedMs, mounted)) return LandingDecision.Landed;
        if (!mounted)
        {
            _remounted.Reset();
            if (_released == null)
            {
                _released = now;
                return LandingDecision.Released;
            }
            return expired ? LandingDecision.Timeout : LandingDecision.Wait;
        }
        if (_released != null && !_remounted.ConfirmCurrent(true, capturedMs, 120))
            return expired ? LandingDecision.Timeout : LandingDecision.Wait;
        if (expired || Attempts == 3 && capturedMs - _lastPress >= 1800) return LandingDecision.StillMounted;
        if (Attempts == 3 || Attempts > 0 && capturedMs - _lastPress < 1400) return LandingDecision.Wait;
        Attempts++;
        _lastPress = now;
        _released = null;
        _remounted.Reset();
        return LandingDecision.Dismount;
    }

    public bool Ready(long capturedMs, bool mounted)
    {
        if (mounted) { _since = null; return false; }
        _since ??= capturedMs;
        return capturedMs - _since >= 2500;
    }
}

// One pass per combat landing. A late frame never causes two switches to be sent together.
internal sealed class LandingScan(long lastSwitchAt, long arrivedAt, int partySize, bool stopped = false)
{
    public const int BrakeMs = 55;
    private long? _brakeAt = stopped ? null : arrivedAt + 80;
    private long _observeAfter = stopped ? arrivedAt : 0;
    private long _anchorAt, _anchorCapture;
    private WorldPoint _anchor;
    public double? DriftMeters { get; private set; }

    // A stopped mixed route is sampling a stationary scene. The special-icon
    // check can be expensive, so distinguish capture lag from processing time.
    public bool FreshStopFix(long captured, long received, long now) =>
        FarmGuard.LaunchFix(stopped ? received : now, captured, 0) && now - captured is >= 0 and <= 1200;

    private bool Comparable(long gap) => stopped
        ? PositionContinuity.Continuous(landing: true, gap)
        : gap <= (Rechecks > 0 ? 1200 : 500);

    public bool Settled { get; private set; }
    public int Rechecks { get; private set; }
    public int Samples { get; private set; }
    public long GapMs { get; private set; }
    public bool TimedOut(long now) => _brakeAt == null && !Settled && now - _observeAfter >= (Rechecks == 0 ? 2200 : 3200);

    // Only restart the measurement window. Do not restart the party rotation,
    // repeat the W tap, or let a pre-brake observation prove that it worked.
    public bool Recheck(long now, bool brake)
    {
        if (!TimedOut(now) || Rechecks >= 2) return false;
        Rechecks++;
        // An observation timeout is not another brake. A late fix can still
        // form a pair with the next frame, subject to the original gap limit.
        if (brake || !stopped || !Comparable(now - _anchorAt)) _anchorAt = 0;
        GapMs = 0;
        DriftMeters = null;
        Samples = _anchorAt == 0 ? 0 : 1;
        _observeAfter = now + (brake ? BrakeMs + 120 : 0);
        return true;
    }

    // Forecast only the release of W. Never use this projection as an arrival fix.
    public static bool Approaching(WorldPoint here, WorldPoint target, WorldPoint velocity, long ageMs, double radius)
    {
        if (ageMs is < 0 or > 300) return false;
        double speed = velocity.DistanceTo(default);
        if (speed < 3) return false;
        double seconds = Math.Min((ageMs + 150) / 1000d, 4 / speed);
        var projected = new WorldPoint(here.X + velocity.X * seconds, here.Y + velocity.Y * seconds);
        return projected.DistanceTo(target) <= radius;
    }

    public void ObserveStop(WorldPoint here, long capturedMs, long capture = 0)
    {
        if (_brakeAt != null || Settled || capturedMs < _observeAfter) return;
        if (capture != _anchorCapture)
        {
            _anchorCapture = capture;
            _anchorAt = 0;
            Samples = 0;
        }
        if (capturedMs <= _anchorAt) return;
        Samples++;
        GapMs = _anchorAt == 0 ? 0 : capturedMs - _anchorAt;
        DriftMeters = _anchorAt == 0 ? null : here.DistanceTo(_anchor);
        if (!Comparable(GapMs) || DriftMeters is not <= .65)
            (_anchor, _anchorAt) = (here, capturedMs);
        else if (GapMs >= 180) Settled = true;
    }

    private const int IntervalMs = 1500;
    private readonly int[] _slots = partySize == 2 ? [0, 1, 0] : [0, 1, 2, 0];
    private int _index;
    private long _nextAt = lastSwitchAt + IntervalMs;
    private readonly PartyChange _change = new();
    private bool _retried;
    private int _retryFrom;

    public void Requested(long now, int active, int wanted) => _change.Request(now, active, wanted);

    public ChangeResult Observe(long captured, int active)
    {
        var result = _change.Observe(captured, active);
        if (result == ChangeResult.Missed && !_retried)
        {
            _retryFrom = active;
            _nextAt += PartyChange.RetryMs - IntervalMs;
        }
        return result;
    }

    public void Log(RunContext run, int active, ChangeResult result) => _change.Log(run, active, result);

    // Give the cruise key time to come up before tapping it to cancel auto-forward.
    public bool TakeBrake(long now)
    {
        if (_brakeAt is not { } due || now < due) return false;
        _brakeAt = null;
        _observeAfter = now + BrakeMs;
        _nextAt = Math.Max(_nextAt, now + BrakeMs + 80);
        return true;
    }

    public bool Complete(long now) => _index == _slots.Length && now >= _nextAt && _retryFrom == 0;
    public void Resume(long now)
    {
        _nextAt = now + IntervalMs;
        _retryFrom = 0;
        _change.Cancel();
        if (_index != 0) return;
        _observeAfter = now;
        _anchorAt = GapMs = 0;
        DriftMeters = null;
        Samples = 0;
        Settled = false;
    }

    public int? NextSlot(long now, int active = 0)
    {
        if (_brakeAt != null || now < _nextAt) return null;
        _retried = _retryFrom > 0 && active == _retryFrom;
        _retryFrom = 0;
        if (_retried)
        {
            _nextAt = now + IntervalMs;
            return _slots[_index - 1];
        }
        if (_index == _slots.Length) return null;
        _nextAt = now + IntervalMs;
        return _slots[_index++];
    }
}
