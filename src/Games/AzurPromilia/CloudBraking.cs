using Apap.Core;

namespace Apap.Games.AzurPromilia;

// One release per trial. Store equivalent coasting seconds separately for walk, mount and flight.
public sealed record CloudStop(double Seconds, double Speed, DateTimeOffset Measured)
{
    internal double Extra(double speed, DateTimeOffset now) =>
        Seconds is > 0 and <= 2 && Speed is > 0 and < 60 && speed is > 0 and < 60 && Math.Abs(speed - Speed) <= Speed * .4
            ? Math.Min(2, speed * Seconds) * CloudEstimate.MotionDecay(now, Measured) : 0;
}

internal sealed class CloudBraking(CloudHistory? history = null, string profile = "")
{
    private const double Noise = .35;
    private readonly (double Seconds, double Speed, DateTimeOffset Measured, bool Verified)[] _samples =
        new (double, double, DateTimeOffset, bool)[3];
    private CloudEstimate? Prior => history is { Paused: false, Estimate: { } saved } &&
        string.Equals(saved.Profile, profile, StringComparison.OrdinalIgnoreCase) ? saved : null;

    internal void Forget() => Array.Clear(_samples);
    private int _mode = -1, _responseMs;
    private WorldPoint _from, _axis, _settled;
    private long _start, _last, _settledAt;
    private double _speed, _furthest;

    internal void Begin(WorldPoint p, long at, double heading, double speed, int feedbackMs, int mode, long frameAgeMs = 0)
    {
        Cancel();
        if (mode is < 0 or > 2 || feedbackMs <= 0 || frameAgeMs is < 0 or > 250 || !(speed > 0 && speed < 60) ||
            !double.IsFinite(heading) || !double.IsFinite(p.X) || !double.IsFinite(p.Y)) return;
        _mode = mode;
        _from = p;
        _axis = Geometry.Offset(default, heading, 1);
        _speed = speed;
        // The reference position precedes command submission by the age of the capture.
        _responseMs = feedbackMs + (int)frameAgeMs;
        _start = _last = at;
        _settledAt = -1;
        _furthest = 0;
    }

    internal void Cancel() => _mode = -1;

    internal void Observe(WorldPoint p, long at, int mode)
    {
        if (_mode < 0) return;
        long elapsed = at - _start;
        if (mode != _mode || at < _last || at - _last > 500 || elapsed > _responseMs + 1500L)
        {
            Cancel();
            return;
        }
        if (at == _last) return;
        _last = at;
        double x = p.X - _from.X, y = p.Y - _from.Y;
        double forward = x * _axis.X + y * _axis.Y;
        double lateral = Math.Abs(x * _axis.Y - y * _axis.X);
        if (!double.IsFinite(forward) || lateral > Noise + forward * .15 ||
            forward < _furthest - Noise || forward > _speed * elapsed / 1000 * 1.25 + Noise)
        {
            Cancel();
            return;
        }
        _furthest = Math.Max(_furthest, forward);
        if (elapsed < _responseMs) return;
        if (_settledAt < 0 || _settled.DistanceTo(p) > Noise)
        {
            _settled = p;
            _settledAt = at;
            return;
        }
        if (at - _settledAt < 200) return;
        Cancel();

        // Subtract the full feedback travel once, even when steering uses a capped horizon.
        double residual = forward - _speed * _responseMs / 1000;
        double seconds = residual > Noise ? residual / _speed : 0;
        ref var sample = ref _samples[mode];
        var now = DateTimeOffset.UtcNow;
        bool agrees = seconds > 0 && sample.Seconds > 0 && Math.Abs(seconds - sample.Seconds) <= sample.Seconds * .4 &&
            Math.Abs(_speed - sample.Speed) <= sample.Speed * .4 && (now - sample.Measured).TotalSeconds is >= 0 and <= 120;
        sample = (agrees ? (sample.Seconds + seconds) / 2 : seconds, _speed, now, agrees);
        if (Prior is not { } saved) return;
        var old = Stop(saved, mode);
        // A compatible single observation cannot renew a persisted pair. A contradiction withdraws it.
        if (!agrees && (old == null || old.Extra(_speed, now) > 0 && Math.Abs(seconds - old.Seconds) <= old.Seconds * .4)) return;
        CloudStop? stop = agrees ? new(sample.Seconds, _speed, now) : null;
        history!.Estimate = mode switch
        {
            0 => saved with { Walk = stop },
            1 => saved with { Mount = stop },
            _ => saved with { Flight = stop }
        };
    }

    private static CloudStop? Stop(CloudEstimate saved, int mode) => mode switch
    {
        0 => saved.Walk, 1 => saved.Mount, _ => saved.Flight
    };

    internal double Extra(int mode, double speed)
    {
        if (mode is < 0 or > 2 || !(speed > 0 && speed < 60)) return 0;
        if (history != null) return Prior is { } saved ? Stop(saved, mode)?.Extra(speed, DateTimeOffset.UtcNow) ?? 0 : 0;
        return _samples[mode].Verified ? Math.Min(2, speed * _samples[mode].Seconds) : 0;
    }
}
