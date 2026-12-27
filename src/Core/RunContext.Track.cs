namespace Apap.Core;

public sealed partial class RunContext
{
    private readonly Lock _gate = new();
    private readonly Queue<TrackPoint> _track = new(256);
    private long _measuredCount;
    private long _lastFixFrame = -1;
    private WorldPoint? _saved;
    private int _lastRadius, _savedRadius;
    // Continuous scanning uses the ordinary movement sampling cadence, unlike explicit scan events.
    public int ContinuousScanMeters { get; set; }
    public long MeasuredCount { get { lock (_gate) return _measuredCount; } }

    public void Measure(SpatialFix spatial, double score, HeightObservation? height = null) =>
        PublishMeasurement(spatial.Position, score, height == null ? null : Live with { Height = height }, spatial);

    public void Measure(WorldPoint position, double score, ProgressView? observation = null, int scanMeters = 0) =>
        PublishMeasurement(position, score, observation, null, scanMeters);

    private void PublishMeasurement(WorldPoint position, double score, ProgressView? observation, SpatialFix? spatial, int scanMeters = 0)
    {
        Update((observation ?? Live) with { Pose = position, PoseMs = CapturedMs, PoseCapture = CaptureId,
            Confidence = score, Spatial = spatial });
        _lastFixFrame = FrameSequence;
        AddSample(position, false, scanMeters);
    }

    // A pulse marks a requested refresh at a measured position, never an input acknowledgement.
    public void MarkPulse(int scanMeters = 0)
    {
        if (_lastFixFrame == FrameSequence && Live.Pose is { } position) AddSample(position, true, scanMeters);
    }

    private void AddSample(WorldPoint position, bool pulse, int scanMeters)
    {
        int radius = scanMeters > 0 ? scanMeters : ContinuousScanMeters;
        if (ContinuousScanMeters > 0 && scanMeters == 0) pulse = false;
        var point = new TrackPoint(position.X, position.Y, pulse, radius);
        lock (_gate)
        {
            if (!pulse && scanMeters == 0 && radius == _lastRadius &&
                _track.Count > 0 && _last is { } p && p.DistanceTo(position) < .75) return;
            if (_track.Count == 256) _track.Dequeue();
            _measuredCount++;
            _track.Enqueue(point);
            _last = position;
            _lastRadius = radius;
        }
        if (pulse || scanMeters > 0 || radius != _savedRadius || _saved == null || _saved.Value.DistanceTo(position) >= 4)
        {
            Journal.Sample(Id, point, _measuredCount);
            _saved = position;
            _savedRadius = radius;
        }
    }

    internal void FlushEndpoint()
    {
        if (_last is { } end && end != _saved) Journal.Sample(Id, new(end.X, end.Y, ScanMeters: _lastRadius), _measuredCount);
    }

    private WorldPoint? _last;
    internal TrackPoint[] Track(out long count, long knownCount)
    {
        lock (_gate)
        {
            count = _measuredCount;
            return count == knownCount ? [] : _track.ToArray();
        }
    }
}
