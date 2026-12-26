namespace Apap.Games.AzurPromilia;

public sealed record CloudEstimate(string Profile, int FeedbackMs, int JitterMs, int NetworkMs, int FrameMs, DateTimeOffset Measured)
{
    public double TurnRatio { get; init; }
    public DateTimeOffset TurnMeasured { get; init; }
    public int NetworkJitterMs { get; init; }
    public DateTimeOffset NetworkMeasured { get; init; }
    public DateTimeOffset? BaselineMeasured { get; init; }
    public CloudStop? Walk { get; init; }
    public CloudStop? Mount { get; init; }
    public CloudStop? Flight { get; init; }

    internal static double Weight(DateTimeOffset now, DateTimeOffset measured, int halfHours)
    {
        double hours = (now - measured).TotalHours;
        return hours < 0 ? 0 : Math.Pow(.5, hours / halfHours);
    }

    internal static double MotionDecay(DateTimeOffset now, DateTimeOffset measured) =>
        (now - measured).TotalDays >= 14 ? 0 : Weight(now, measured, 7 * 24);

    internal int TurnMargin(DateTimeOffset now) => TurnRatio is >= .6 and < 1
        ? (int)Math.Round(100 * (1 - TurnRatio) * MotionDecay(now, TurnMeasured)) : 0;

    public int Confidence(DateTimeOffset now) => Confidence(now, 0);

    // Legacy files dated the baseline with feedback. Never advance that date on a missing label.
    internal int Baseline(DateTimeOffset now) => NetworkMs > 0 && Valid(now) &&
        (now - (BaselineMeasured ?? Measured)).TotalHours is >= 0 and < 48 ? NetworkMs : 0;

    private bool Valid(DateTimeOffset now) => (now - Measured).TotalHours is >= 0 and < 48 &&
        FeedbackMs is >= 15 and <= 450 && FrameMs is >= 1 and <= 250 && NetworkMs is >= 0 and <= 5000 &&
        JitterMs >= 0 && JitterMs <= Math.Max(40, FeedbackMs / 3);

    internal int Confidence(DateTimeOffset now, int frameMs, bool liveValidated = false)
    {
        if (!Valid(now)) return 0;
        double jitter = Math.Max(JitterMs * Weight(now, Measured, 6),
            liveValidated ? 0 : NetworkJitterMs * Weight(now, NetworkMeasured, 6));
        double confidence = 100 * Weight(now, Measured, 24) * (1 - .5 * Math.Min(1, jitter / Math.Max(40, FeedbackMs / 3)));
        if (frameMs > 0 && Math.Abs(frameMs - FrameMs) > Math.Max(60, FrameMs / 2))
            confidence *= 1 - .5 * Weight(now, Measured, 12);
        return (int)Math.Round(confidence);
    }
}

// One active writer. Only measured features survive a new game session.
public sealed class CloudHistory(CloudEstimate? saved = null)
{
    public volatile CloudEstimate? Estimate = saved;
    internal readonly int[] Samples = new int[7];
    internal readonly double[] Responses = new double[7];
    internal int Count, Next;
    internal bool Paused;
    internal double NetworkWeight = 1;
    internal long NetworkAt;
    internal string? Profile;
    internal DateTimeOffset WindowStart;
}

// One writer (the active game session). The UI only reads the published estimate.
// Time starts at input submission, so queueing is included. The upper endpoint is
// the capture time, not the later completion of image recognition.
public sealed class CloudDelay
{
    private readonly CloudHistory _history;
    private readonly Func<int?> _network;
    private readonly string _profile;
    internal CloudBraking Braking { get; }
    internal CloudDecisions Decisions { get; } = new();
    public int MotionPercent => Enabled && MotionWeight > 0 ? Decisions.RecentStrength(Environment.TickCount64) : 0;
    public bool Recent => Enabled && Environment.TickCount64 - _lastFrame is >= 0 and <= 1000;

    public CloudDelay(Func<int?> network, CloudHistory? history = null, string profile = "")
    {
        _history = history ?? new();
        _network = network;
        _profile = profile;
        Braking = new(_history, profile);
    }

    private int _frameMs, _turnMargin, _previousInterval, _olderInterval;
    private long? _frozenAt;
    private double _continuity = 1;
    private int _lastPing, _peakJitter = -1;
    private long _reviewAt;
    private volatile int _confidence;
    private double Influence => Enabled ? _continuity * _history.NetworkWeight : 0;
    public int Confidence => (int)Math.Round(_confidence * Influence);
    public int Checks { get; private set; }
    public int Adjustments { get; private set; }
    public int Eligible { get; private set; }
    public int Participated { get; private set; }
    internal void Decision(bool participated)
    {
        Eligible++;
        if (participated) Participated++;
    }
    internal void Compared() => Checks++;
    internal void Adjusted() => Adjustments++;
    internal void KeepStraight()
    {
        Adjusted();
        Decisions.Straight();
    }
    private volatile int _feedback;
    private long _lastFrame, _sent, _unchanged;
    private double _from, _expected, _camera;
    private bool _isolated;
    private int _deviation, _repeats;
    private long _deviatedAt;
    private bool _valid;
    internal long Epoch { get; private set; }
    internal bool Enabled => _valid && !_frozenAt.HasValue;
    public int? FeedbackMs => Enabled && _confidence >= 30 && _feedback is > 0 and var ms ? ms : null;
    // Authority only: CloudMotion still has to validate the prediction before applying any lead.
    internal double MotionWeight => Math.Pow(Math.Max(0, _confidence - 30) / 70d, 2) * Influence;
    internal int FlightSettleMs => FeedbackMs is int ms ? 320 - (320 - Math.Clamp(ms + 60 + _turnMargin, 190, 320)) * Confidence / 100 : 320;

    private CloudEstimate? Prior => _history.Estimate is { } saved &&
        string.Equals(saved.Profile, _profile, StringComparison.OrdinalIgnoreCase) ? saved : null;

    private void Pause()
    {
        _history.Paused = true;
        Braking.Forget();
        _history.Count = _history.Next = 0;
        Reset();
    }

    // One compass response can land on either side of a capture interval. Reject it
    // without teaching the cache. Borderline shifts need a third independent observation.
    private bool ConfirmChange(int kind, string reason, bool decisive = true)
    {
        if (FeedbackMs == null) return false;
        _repeats = _deviation == kind && _sent - _deviatedAt is > 0 and <= 30000 ? _repeats + 1 : 1;
        _deviation = kind;
        _deviatedAt = _sent;
        Decisions.Skip(reason);
        if (_repeats >= (decisive ? 2 : 3)) { Pause(); return true; }
        _continuity *= .8;
        return false;
    }

    internal void Freeze(long now)
    {
        Decisions.Freeze();
        if (!_valid) return;
        _frozenAt ??= now;
        if (now - _frozenAt.Value > 1000) { Reset(); return; }
        Braking.Cancel();
        _expected = _deviation = 0;
    }

    internal void Reset()
    {
        Decisions.BreakTrack();
        if (_valid) Epoch++;
        Braking.Cancel();
        _valid = false;
        _frozenAt = null;
        _continuity = 1;
        _previousInterval = _olderInterval = 0;
        _feedback = 0;
        _confidence = _frameMs = 0;
        _lastPing = 0;
        _deviation = 0;
        _peakJitter = -1;
        _reviewAt = 0;
        _lastFrame = _sent = _unchanged = 0;
        _expected = 0;
    }

    internal void Turn(long sent, double degrees)
    {
        _isolated = _sent == 0 || sent - _sent > 600 || _expected == 0;
        _sent = _unchanged = sent;
        _expected = Enabled && double.IsFinite(_camera) && _lastFrame > 0 && sent - _lastFrame is >= 0 and <= 250 &&
            Math.Abs(degrees) is >= 12 and <= 150 ? degrees : 0;
        _from = _camera;
    }

    // Only defer a correction while the previous command is still absent on the
    // real compass. MouseCourse already integrates the angle; never add it twice.
    internal bool Pending(long captured) => _expected != 0 && FeedbackMs is int ms &&
        captured - _sent < Math.Min(450, ms + 60);

    internal void Observe(long captured, long now, double? camera)
    {
        if (now < captured) { Reset(); return; }
        if (captured <= _lastFrame)
        {
            if (now - _lastFrame > 1000) Reset();
            return;
        }
        if (now - captured > 250) { Freeze(now); return; }
        if (_frozenAt is long start && now - start > 1000) Reset();
        long gap = captured - _lastFrame;
        if (Enabled && gap > 600)
        {
            if (gap > 1000) Reset();
            else
            {
                Freeze(_lastFrame);
                _lastFrame = captured;
            }
            return;
        }
        if (_frozenAt is long frozen)
        {
            _continuity *= 1 - Math.Clamp(now - frozen, 100, 1000) / 1250d;
            _frozenAt = null;
            _lastFrame = 0;
        }
        else _continuity = Math.Min(1, _continuity + gap / 2000d);
        int ping = _network() ?? 0;
        if (!string.Equals(_history.Profile, _profile, StringComparison.OrdinalIgnoreCase))
        {
            _history.Profile = _profile;
            _history.Count = _history.Next = 0;
            _history.Paused = false;
            _history.NetworkWeight = 1;
            _history.NetworkAt = 0;
        }
        double recovery = Math.Clamp(captured - _history.NetworkAt, 0, 500) / 10000d;
        _history.NetworkAt = captured;
        if (ping is > 0 and <= 5000)
        {
            // Compare to the validated connection, not the previous read of the same page label.
            int baseline = !_history.Paused && Prior is { } prior ? prior.Baseline(DateTimeOffset.UtcNow) : 0;
            if (baseline == 0) baseline = _lastPing;
            int rise = ping - baseline;
            if (baseline > 0 && rise >= Math.Max(100, 2.5 * baseline))
            {
                Decisions.Skip("networkSpike");
                Pause();
                _history.NetworkWeight = 1;
            }
            else if (baseline > 0 && !_history.Paused)
            {
                double excess = Math.Max(0, rise - Math.Max(5, baseline * .2));
                double weight = baseline / (baseline + excess);
                if (weight < _history.NetworkWeight) Decisions.Skip("networkReduced");
                _history.NetworkWeight = Math.Min(weight, _history.NetworkWeight + recovery);
            }
            if (_lastPing > 0 && ping != _lastPing) _peakJitter = Math.Max(_peakJitter, Math.Abs(ping - _lastPing));
            _lastPing = ping;
        }
        else
        {
            _history.NetworkWeight = Math.Min(1, _history.NetworkWeight + recovery / 5);
            _lastPing = 0;
            _peakJitter = -1;
        }
        if (_lastFrame > 0 && captured - _lastFrame <= 250)
        {
            int interval = (int)(captured - _lastFrame);
            // A single slow capture must not suppress motion until the next ten-second review.
            if (_olderInterval > 0)
            {
                int median = Math.Clamp(interval, Math.Min(_olderInterval, _previousInterval), Math.Max(_olderInterval, _previousInterval));
                if (_frameMs == 0) _reviewAt = captured;
                _frameMs = _frameMs == 0 ? median : (3 * _frameMs + median) / 4;
            }
            _olderInterval = _previousInterval;
            _previousInterval = interval;
        }
        if (captured >= _reviewAt)
        {
            _reviewAt = captured + 10000;
            Review(DateTimeOffset.UtcNow);
        }
        _valid = true;
        _lastFrame = captured;
        _camera = camera ?? double.NaN;
        if (_expected == 0 || captured <= _sent) return;
        if (!double.IsFinite(_camera) || captured - _unchanged > 250)
        {
            _expected = 0;
            return;
        }
        double delta = Geometry.Turn(_from, _camera);
        if (captured - _sent > 600)
        {
            _expected = 0;
            if (_isolated && Math.Abs(delta) < 4) ConfirmChange(2, "turnTimeout");
            return;
        }
        if (Math.Abs(delta) < 4) { _unchanged = captured; return; }
        double predicted = _expected;
        _expected = 0;
        // Shadow check: on a later frame, the predicted angle must beat keeping
        // the old angle. Reject overlapping commands and sparse observations.
        if (!_isolated) return;
        if (Math.Abs(delta - predicted) > Math.Abs(predicted) * .4)
        {
            if (Math.Sign(delta) != Math.Sign(predicted)) ConfirmChange(3, "turnOpposite");
            return;
        }
        int sample = (int)((captured + _unchanged) / 2 - _sent);
        if (sample is < 15 or > 450) return;
        Learn(sample, delta / predicted, DateTimeOffset.UtcNow, (int)(captured - _unchanged));
    }

    private void Learn(int sample, double response, DateTimeOffset measured, int interval)
    {
        if (FeedbackMs is int ms && Math.Abs(sample - ms) > Math.Max(40, ms / 3))
        {
            int shift = Math.Abs(sample - ms);
            if (shift <= interval / 2) { _deviation = 0; return; }
            if (!ConfirmChange(Math.Sign(sample - ms), sample < ms ? "turnEarly" : "turnLate",
                shift - interval / 2 > Math.Max(40, ms / 3))) return;
        }
        _deviation = 0;
        if (_history.Count == 0 || (measured - _history.WindowStart).TotalSeconds is < 0 or > 120)
        {
            _history.Count = _history.Next = 0;
            _history.WindowStart = measured;
        }
        var samples = _history.Samples;
        _history.Responses[_history.Next] = response;
        samples[_history.Next] = sample;
        _history.Next = (_history.Next + 1) % samples.Length;
        _history.Count = Math.Min(samples.Length, _history.Count + 1);
        Review(measured, sample);
    }

    // Four agreeing turns can supersede older jitter locally without dating it anew.
    private int LiveConfidence(CloudEstimate estimate, DateTimeOffset now) => estimate.Confidence(now, _frameMs,
        _history.Count >= 4 && estimate.Measured >= _history.WindowStart && estimate.NetworkMeasured < _history.WindowStart &&
        (now - _history.WindowStart).TotalSeconds is >= 0 and <= 120);

    private void Review(DateTimeOffset now, int? sample = null)
    {
        var saved = Prior;
        int confidence = _history.Paused || saved == null ? 0 : LiveConfidence(saved, now);
        // An incomplete first response needs more settling time, never more mouse travel.
        _turnMargin = _history.Paused ? 0 : saved?.TurnMargin(now) ?? 0;
        int prior = confidence >= 30 ? saved!.FeedbackMs : 0;
        _feedback = prior;
        _confidence = confidence;
        int count = _history.Count;
        if (count == 0 || (now - _history.WindowStart).TotalSeconds is < 0 or > 120) return;
        Span<int> sorted = stackalloc int[count];
        _history.Samples.AsSpan(0, count).CopyTo(sorted);
        sorted.Sort();
        int median = sorted[count / 2];
        int tolerance = Math.Max(40, median / 3);
        int agree = 0;
        foreach (int value in sorted) if (Math.Abs(value - median) <= tolerance) agree++;
        if (agree * 4 < count * 3 || sample is int latest && Math.Abs(latest - median) > tolerance) return;
        // A partial window can validate a prior, but cannot renew its timestamp.
        if (count < 4)
        {
            if (confidence == 0 || Math.Abs(median - saved!.FeedbackMs) > tolerance) return;
            _feedback = (median * count + saved.FeedbackMs * (4 - count)) / 4;
            _confidence = confidence + (100 - confidence) * count / 4;
            return;
        }
        if (sample == null)
        {
            if (prior != 0) _feedback = (prior + 3 * median + 2) / 4;
            return;
        }
        int jitter = 0;
        foreach (int value in sorted) jitter += Math.Min(tolerance, Math.Abs(value - median));
        // Follow the recent median faster than the persisted baseline.
        double weight = prior == 0 ? 0 : 3 * CloudEstimate.Weight(now, saved!.Measured, 24);
        int baseline = (int)Math.Round((weight * prior + median) / (weight + 1));
        Span<double> responses = stackalloc double[count];
        _history.Responses.AsSpan(0, count).CopyTo(responses);
        responses.Sort();
        var stops = saved;
        if (_history.Paused || confidence == 0) saved = null;
        double turnWeight = saved?.TurnRatio is >= .6 and <= 1.4 ? CloudEstimate.MotionDecay(now, saved.TurnMeasured) : 0;
        int network = _lastPing > 0 ? _lastPing : saved?.Baseline(now) ?? 0;
        CloudStop? Keep(CloudStop? stop) => stop != null && stop.Extra(stop.Speed, now) > 0 ? stop : null;
        var estimate = new CloudEstimate(_profile, baseline, jitter / count, network, _frameMs > 0 ? _frameMs : Math.Max(1, _previousInterval), now)
        {
            BaselineMeasured = _lastPing > 0 ? now : network > 0 ? saved!.BaselineMeasured ?? saved.Measured : null,
            TurnRatio = (responses[count / 2] + (saved?.TurnRatio ?? 0) * turnWeight) / (1 + turnWeight),
            TurnMeasured = now,
            NetworkJitterMs = _peakJitter >= 0 ? _peakJitter : saved?.NetworkJitterMs ?? 0,
            NetworkMeasured = _peakJitter >= 0 ? now : saved?.NetworkMeasured ?? default,
            Walk = Keep(stops?.Walk), Mount = Keep(stops?.Mount), Flight = Keep(stops?.Flight)
        };
        _peakJitter = -1;
        _turnMargin = estimate.TurnMargin(now);
        _history.Estimate = estimate;
        _history.Paused = false;
        _feedback = (baseline + 3 * median + 2) / 4;
        _confidence = LiveConfidence(estimate, now);
    }
}
