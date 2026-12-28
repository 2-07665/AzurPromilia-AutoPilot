using Apap.Core;

namespace Apap.Games.AzurPromilia;

// Only accepted world fixes enter this meter. Use the same discontinuity boundary as positioning.
public sealed class MeasuredTravel(AtlasInfo atlas)
{
    private WorldPoint? _anchor;
    private long _capture, _lastMs;
    private int _epoch;
    private bool _flying;

    public void Reset() => _anchor = null;

    public (long Elapsed, double Flight) Add(long capture, long at, int epoch, WorldPoint point, bool flying)
    {
        long gap = at - _lastMs;
        if (_anchor.HasValue && capture == _capture && epoch == _epoch && gap <= 0) return default;
        bool continuous = _anchor.HasValue && capture == _capture && epoch == _epoch &&
            PositionContinuity.Continuous(false, gap);
        double meters = continuous && flying && _flying ? atlas.DistanceMeters(_anchor!.Value, point) : 0;
        if (!continuous || !flying || !_flying || meters >= .75) _anchor = point;
        (_capture, _lastMs, _epoch, _flying) = (capture, at, epoch, flying);
        return (continuous ? gap : 0, meters is >= .75 and <= 30 ? meters : 0);
    }
}
