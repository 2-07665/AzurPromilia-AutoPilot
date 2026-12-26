using Apap.Core;
using Apap.Games.AzurPromilia.Base;

namespace Apap.Games.AzurPromilia;

// Capture clock and map units only. A forecast is never fed back into the track.
internal sealed class CloudMotion
{
    private readonly MotionTrack _track = new();
    private readonly ConfirmTracker _improved = new(window: 3, required: 3);
    private (WorldPoint From, WorldPoint Position, WorldPoint Velocity, long At, int FeedbackMs)? _pending;
    private WorldPoint _last, _position, _velocity;
    private double _speed, _lead;
    private readonly (double Speed, double Trust, long At, long Aged)[] _modes = new (double, double, long, long)[3];
    private int _mode = -1;
    private long _verifiedMs = -1, _penaltyMs;
    private double _penalty = 1;
    private long _epoch, _lastMs = -1, _agedMs = -1, _movementMs = -1, _positionMs;
    internal double SpeedTrust { get; private set; }
    internal double DirectionTrust { get; private set; }
    internal double Weight { get; private set; }
    internal double Heading { get; private set; }
    internal string Reason { get; private set; } = "reset";

    // Adjust only the steering angle. The cursor, arrival and clearance always use the measured fix.
    internal static double SteeringOffset(WorldPoint p, WorldPoint aim, double heading, double lead)
    {
        if (lead <= 0 || p.DistanceTo(aim) <= lead * 2) return 0;
        double bearing = Geometry.Bearing(p, aim);
        double projected = Geometry.Bearing(Geometry.Offset(p, heading, lead), aim);
        return Math.Clamp(Geometry.Turn(bearing, projected), -4, 4);
    }

    internal static bool Brake(double distance, double radius, double lead, double yaw) =>
        lead > 0 && Math.Abs(yaw) <= 6 && distance > radius && distance - radius <= Math.Min(lead, distance * .2);

    internal (int HorizonMs, long ElapsedMs, double Raw, double Predicted, string Reason)? Comparison { get; private set; }

    internal void Reset() => Reset("reset");

    private double Reset(string reason)
    {
        Comparison = null;
        Array.Clear(_modes);
        return ClearTrack(reason);
    }

    internal void SwitchMode(int mode, long at)
    {
        if (at < _agedMs || (_movementMs >= 0 && at - _movementMs > 1000)) Reset();
        if (mode == _mode) return;
        if ((uint)_mode < _modes.Length && _verifiedMs >= 0)
            _modes[_mode] = (_speed, SpeedTrust, _verifiedMs, _agedMs);
        _mode = mode;
        Comparison = null;
        ClearTrack("mode");
        _agedMs = at;
        if ((uint)mode >= _modes.Length) return;
        var saved = _modes[mode];
        _modes[mode] = default;
        long age = at - saved.At;
        if (saved.Trust <= 0 || age is < 0 or > 1000) return;
        _speed = saved.Speed;
        SpeedTrust = saved.Trust * 1000 / (1000 + (at - saved.Aged));
        _verifiedMs = saved.At;
    }

    private double ClearTrack(string reason)
    {
        Suspend(reason, turning: true);
        _speed = SpeedTrust = 0;
        _lastMs = _agedMs = _movementMs = _verifiedMs = -1;
        return 0;
    }

    // Age from the last evidence, never from the beginning of the latest pause.
    private void Decay(long elapsed)
    {
        SpeedTrust *= 1000d / (1000 + elapsed);
        DirectionTrust *= 400d / (400 + elapsed);
    }

    internal void Freeze(long at, bool turning = false)
    {
        Comparison = null;
        // Between a mode switch and its first fix there is no live track to expire.
        long evidence = _movementMs >= 0 ? _movementMs : _verifiedMs;
        if ((evidence >= 0 && at - evidence > 1000) || at < _lastMs)
        {
            Reset();
            return;
        }
        Decay(Math.Max(0, at - _agedMs));
        _agedMs = Math.Max(at, _agedMs);
        Suspend(turning ? "turning" : "freeze", turning);
    }

    private void Suspend(string reason, bool turning)
    {
        _track.Reset();
        _improved.Reset();
        _pending = null;
        _penalty = 1;
        if (turning) DirectionTrust = Heading = 0;
        Reason = reason;
        _lead = Weight = 0;
    }

    private double Reanchor(WorldPoint p, long at, string reason, bool turning = false)
    {
        Suspend(reason, turning);
        _track.Observe(p, at);
        return 0;
    }

    private static WorldPoint Advance(WorldPoint p, WorldPoint v, double seconds) =>
        new(p.X + v.X * seconds, p.Y + v.Y * seconds);

    internal double Observe(WorldPoint p, long at, long epoch, int? feedbackMs, double direction)
    {
        Comparison = null;
        if (epoch != _epoch || (_movementMs >= 0 && at - _movementMs > 1000) || at < _lastMs) Reset();
        _epoch = epoch;
        if (feedbackMs is not > 0) return Reset("noFeedback");
        if (at < 0 || !double.IsFinite(p.X) || !double.IsFinite(p.Y) || !double.IsFinite(direction))
            return Reset("invalid");
        if (at == _lastMs)
        {
            Reason = "duplicate";
            return _lead;
        }
        if (at < _agedMs) return 0;
        long interval = at - _lastMs;
        long age = at - _agedMs;
        double step = _last.DistanceTo(p);
        if (_lastMs >= 0 && step >= 1.1 && step >= .06 * interval) return Reset("jump");
        if (_lastMs < 0 && _verifiedMs >= 0 && at - _verifiedMs > 1000) ClearTrack("expired");
        bool repeated = _lastMs >= 0 && step == 0;
        if (_lastMs < 0 || step > .35) _movementMs = at;
        _last = p;
        _lastMs = _agedMs = at;
        var motion = _track.Observe(p, at);
        if (motion.IsMoving == true) _movementMs = at;
        int horizon = Math.Min(feedbackMs.Value, 250);
        if (motion.IsMoving == false)
        {
            Decay(age);
            return Reanchor(p, at, "still");
        }
        if (_pending is not { } prior)
        {
            Decay(age);
            Reason = "warming";
            if (motion.HorizontalSpeed is not double initial || motion.Course is not double course) return 0;
            if (Math.Abs(Geometry.Turn(course, direction)) > 10) return Reanchor(p, at, "direction", true);
            if (Math.Abs(Geometry.Turn(Heading, course)) > 10) DirectionTrust = 0;
            if (SpeedTrust >= .1 && Math.Abs(initial - _speed) <= .3 * _speed)
                initial += (_speed - initial) * SpeedTrust;
            else SpeedTrust = 0;
            _position = p;
            _velocity = Geometry.Offset(default, course, initial);
        }
        else
        {
            // Score the frozen state before correcting it. Only independent horizons vote.
            long elapsed = at - prior.At;
            var forecast = Advance(prior.Position, prior.Velocity, elapsed / 1000d);
            double raw = p.DistanceTo(prior.From), predicted = p.DistanceTo(forecast);
            int priorHorizon = Math.Min(prior.FeedbackMs, 250);
            // A short displacement is inconclusive. Keep the same frozen forecast while it grows.
            bool due = elapsed >= priorHorizon * .75 && raw > .35;
            bool changed = Math.Abs(feedbackMs.Value - prior.FeedbackMs) > prior.FeedbackMs * .25;
            double dt = (at - _positionMs) / 1000d;
            var projected = Advance(_position, _velocity, dt);
            double error = projected.DistanceTo(p), expected = _velocity.DistanceTo(default) * dt;
            double turn = Math.Abs(Geometry.Turn(Heading, direction));
            // Coordinate quantization: hold the original clock and forecast until displacement resumes.
            if (repeated)
            {
                Decay(age);
                if (changed || turn > 25 || elapsed > 250)
                    return Reanchor(p, at, changed ? "delayChange" : "still", turn > 25);
                Reason = "still";
                return _lead = Weight = 0;
            }
            double severity = Math.Max(error / Math.Max(.35, expected * .3), turn / 10);
            if (due) severity = Math.Max(severity, predicted / (.75 * raw));
            bool mild = severity > 1 || due && predicted >= raw * .75;
            string verdict = changed ? "delayChange" : elapsed > 250 ? "late" :
                turn > 25 || error > Math.Max(.8, expected * .9) || step > 2 * expected + .35 ? "error" :
                !due && elapsed == 250 ? "still" : mild ? "reduced" : "ok";
            if (due && elapsed <= 250 && !changed) Comparison = (priorHorizon, elapsed, raw, predicted, verdict);
            double speedResidual = Math.Abs(step - expected);
            bool speedError = speedResidual > Math.Max(.35, expected * .3);
            bool directionError = turn > 10 || error > speedResidual + .1;
            if (verdict is not ("ok" or "reduced"))
            {
                Decay(age);
                if (speedError) SpeedTrust *= .5;
                return Reanchor(p, at, verdict, turn > 25 || verdict == "error" && directionError);
            }
            if (mild)
            {
                // First miss halves authority. Further misses spend it by measured severity and time.
                double factor = _penalty == 1 ? .5 : Math.Pow(.5, (at - _penaltyMs) * (1 + severity) / 200);
                _penaltyMs = at;
                _penalty *= factor;
                Weight *= factor;
                if (speedError || !directionError) SpeedTrust *= factor;
                if (directionError) DirectionTrust *= factor;
                if (_penalty < .15) return Reanchor(p, at, "consecutive");
                _improved.Reset();
            }
            else if (due)
            {
                _penalty = 1;
                if (SpeedTrust > 0 || _improved.ConfirmCurrent(true))
                {
                    SpeedTrust = SpeedTrust == 0 ? .5 : Math.Min(1, SpeedTrust + .25);
                    DirectionTrust = DirectionTrust == 0 ? .5 : Math.Min(1, DirectionTrust + .25);
                    Weight = Math.Min(SpeedTrust, DirectionTrust);
                }
            }
            if (due) _pending = null;

            // Alpha-beta correction in map units and seconds; damp isolated bad fixes.
            var residual = new WorldPoint(p.X - projected.X, p.Y - projected.Y);
            _position = Geometry.Lerp(projected, p, mild ? .15 : .65);
            _velocity = Advance(_velocity, residual, (mild ? .03 : .2) / dt);
        }
        double speed = _velocity.DistanceTo(default);
        Heading = Geometry.Bearing(default, _velocity);
        if (!(speed > 0 && speed < 60) || Math.Abs(Geometry.Turn(Heading, direction)) > (_penalty < 1 ? 25 : 10))
            return Reanchor(p, at, "direction", true);
        _positionMs = at;
        if (Weight > 0 && Comparison is { Reason: "ok" })
        {
            _speed = speed;
            _verifiedMs = at;
        }
        _pending ??= (p, _position, _velocity, at, feedbackMs.Value);
        Reason = _penalty < 1 ? "reduced" : Weight > 0 ? "ok" : "shadow";
        return _lead = Weight * Math.Min(speed * horizon / 1000, 2);
    }
}
