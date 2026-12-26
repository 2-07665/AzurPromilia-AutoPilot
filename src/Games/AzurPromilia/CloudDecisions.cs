using Apap.Core;

namespace Apap.Games.AzurPromilia;

// One writer per game session. CaptureId binds a surface, Sequence identifies its picture.
internal sealed class CloudDecisions
{
    private long _source = -1, _sequence = -1, _lastFix = -1, _lastReport;
    private int _frames, _reused, _fixes, _turns, _bends, _brakes, _trims, _sprintVetoes;
    private int _checked, _better, _stops, _straight;
    private double _raw, _predicted, _overshoot, _worst;
    private readonly Dictionary<string, int> _skips = new(StringComparer.Ordinal);
    private long _turnAt = -1, _recoveryTotal, _lastPose = -1, _appliedAt = -1;
    private int _pivots, _resumed, _interrupted, _redirected, _mode = -1;
    private double _poseWeight;
    private volatile int _strength;
    internal int Strength => _strength;

    internal int RecentStrength(long now) => now - _appliedAt is >= 0 and <= 250 ? _strength : 0;

    internal void Freeze(string reason = "waiting")
    {
        if (_strength > 0) Skip(reason);
        _strength = 0;
    }

    internal void BreakTrack()
    {
        Freeze("reset");
        if (_turnAt >= 0) _interrupted++;
        _turnAt = -1;
        _lastPose = -1;
        _mode = -1;
    }

    internal void Pivot(long at, double degrees)
    {
        Freeze("turning");
        if (Math.Abs(degrees) <= 42) return;
        if (_turnAt >= 0) _redirected++;
        _pivots++;
        _turnAt = at;
    }

    // Positioning already accepted the fix. Scale only the optional extra displacement;
    // an interrupted stream needs consecutive real fixes to regain full authority.
    internal double Position(long at, double score, int mode, CloudMotion? motion)
    {
        if (_lastPose >= 0 && (at - _lastPose > 1000 || at < _lastPose))
        {
            motion?.Reset();
            BreakTrack();
        }
        if (_mode != mode)
        {
            if (_mode >= 0) BreakTrack();
            _mode = mode;
        }
        motion?.SwitchMode(mode, at);
        double quality = double.IsFinite(score) ? Math.Clamp(score / .60, 0, 1) : 0;
        if (_lastPose < 0) _poseWeight = quality;
        else if (at > _lastPose)
        {
            long gap = at - _lastPose;
            _poseWeight = Math.Min(quality, gap > 250 ? _poseWeight * 250 / gap : _poseWeight + .25);
        }
        _lastPose = at;
        return _poseWeight;
    }

    internal void Applied(long at, double weight)
    {
        _appliedAt = at;
        _strength = weight > 0 ? Math.Clamp((int)Math.Round(100 * weight), 1, 100) : 0;
        if (_turnAt < 0 || at <= _turnAt || _strength == 0) return;
        _resumed++;
        _recoveryTotal += at - _turnAt;
        _turnAt = -1;
    }

    internal bool Read(long source, long sequence)
    {
        if (source == _source && sequence <= _sequence)
        {
            _reused++;
            return false;
        }
        if (_source != source) { _lastFix = -1; BreakTrack(); }
        _source = source;
        _sequence = sequence;
        _strength = 0;
        _frames++;
        return true;
    }

    internal bool Fix(long source, long sequence)
    {
        if (source != _source || sequence != _sequence || sequence <= _lastFix) return false;
        _lastFix = sequence;
        _fixes++;
        return true;
    }

    internal void Skip(string reason) => _skips[reason] = _skips.GetValueOrDefault(reason) + 1;
    internal void Compare(double raw, double predicted)
    {
        _checked++;
        if (predicted < raw) _better++;
        _raw += raw;
        _predicted += predicted;
    }

    internal void Turn(bool bend) { _turns++; if (bend) _bends++; }
    internal void Straight() => _straight++;
    internal void Brake() => _brakes++;
    internal void Trim() => _trims++;
    internal void VetoSprint() => _sprintVetoes++;

    // Signed along-track displacement beyond the stop centre. Never count lateral error as overshoot.
    internal static double Beyond(WorldPoint p, WorldPoint goal, double heading)
    {
        var axis = Geometry.Offset(default, heading, 1);
        return Math.Max(0, (p.X - goal.X) * axis.X + (p.Y - goal.Y) * axis.Y);
    }

    internal void Stop(double beyond)
    {
        _stops++;
        _overshoot += beyond;
        _worst = Math.Max(_worst, beyond);
    }

    internal bool Due(long now)
    {
        if (_lastReport == 0) _lastReport = now;
        if (now - _lastReport < 15000) return false;
        _lastReport = now;
        return true;
    }

    internal string Summary(CloudDelay delay) =>
        $"frames={_frames} reused={_reused} fixes={_fixes} decisions={delay.Participated}/{delay.Eligible} adjusted={delay.Adjustments} " +
        $"pivotResume={_resumed}/{_pivots} avgResumeMs={_recoveryTotal / Math.Max(1, _resumed)} strength={_strength} pose={_poseWeight:F2} " +
        $"redirected={_redirected} interrupted={_interrupted} pending={(_turnAt >= 0 ? 1 : 0)} " +
        $"turns={_turns} bends={_bends} straight={_straight} brakes={_brakes} trims={_trims} sprintVeto={_sprintVetoes} " +
        $"better={_better}/{_checked} meanRaw={_raw / Math.Max(1, _checked):F3} meanPredicted={_predicted / Math.Max(1, _checked):F3} " +
        $"stops={_stops} meanBeyond={_overshoot / Math.Max(1, _stops):F3} maxBeyond={_worst:F3} " +
        $"skips={string.Join(',', _skips.Select(x => $"{x.Key}:{x.Value}"))}";
}
