using Apap.Core;

namespace Apap.Games.AzurPromilia.Farm;

internal enum SweepDecision { Wait, Probe, Turn, Engage, Empty, Frozen }

// Stationary ordinary mobs only. Both farm modes use the same lock evidence
// and camera steps. Each call consumes at most one fresh game frame.
internal sealed class LockSweep
{
    private const int Side = 24 * 18;
    private readonly byte[] _before = new byte[2 * Side];
    private readonly byte[] _previous = new byte[2 * Side];
    private long _sampleAt;
    private double? _probeYaw, _lastYaw;
    private bool _live, _retryTurn;
    public bool ByTurn { get; private set; }
    public bool ByDifference { get; private set; }
    private long _sent, _settle, _capture, _sequence = -1;
    private bool _changed, _sawStar;
    private long? _starAt;
    private double? _turnFrom, _origin;
    public int Probes { get; private set; }
    public int Pixels { get; private set; }

    public void Reset()
    {
        Probes = Pixels = 0;
        _sent = _settle = _capture = 0;
        _sequence = -1;
        _origin = _turnFrom = _probeYaw = null;
        ByDifference = ByTurn = _retryTurn = false;
        _changed = _sawStar = false;
        _starAt = null;
    }

    public static SweepDecision Decide(int probes, long elapsed, bool star, bool supported,
        bool changed, int feedbackMs, bool accumulated = false, bool cameraReady = false, long? sinceStar = null)
    {
        bool recent = sinceStar is >= 0 and <= 240;
        if (accumulated || star && (supported || changed || recent)) return SweepDecision.Engage;
        if (recent) return SweepDecision.Wait;
        int wait = cameraReady ? (changed ? 210 : 135) : changed ? 560 : 285;
        if (star || elapsed < Math.Max(wait, feedbackMs + 100)) return SweepDecision.Wait;
        return probes >= 4 && !cameraReady ? SweepDecision.Empty : SweepDecision.Turn;
    }

    public SweepDecision Observe(Frame frame, long now, bool star, bool target, double? camera,
        double pixelsPerDegree, int feedbackMs)
    {
        if (_capture != frame.CaptureId) Reset();
        if (frame.Sequence == _sequence) return SweepDecision.Wait;
        (_capture, _sequence) = (frame.CaptureId, frame.Sequence);
        // Never turn or press the toggle against an existing or late lock.
        if (star && _sent == 0) return SweepDecision.Engage;
        if (_sent != 0)
        {
            if (frame.CapturedMs <= _sent) return SweepDecision.Wait;
            long elapsed = frame.CapturedMs - _sent;
            bool accumulated = elapsed >= 75 && frame.CapturedMs - _sampleAt >= 40 && Difference(frame, camera);
            if (!_live && !star) return elapsed >= 2000 ? SweepDecision.Frozen : SweepDecision.Wait;
            var result = Decide(Probes, elapsed, star, _sawStar || target, _changed, feedbackMs, accumulated,
                _probeYaw.HasValue && camera.HasValue, frame.CapturedMs - _starAt);
            ByDifference = !star && accumulated;
            _sawStar = star;
            if (star) _starAt = frame.CapturedMs;
            if (result != SweepDecision.Turn) return result;
            _sent = 0;
            _turnFrom = camera;
            _retryTurn = false;
            double delta = _origin is double start && camera is double yaw
                ? Math.Clamp(Geometry.Turn(yaw, start + Probes * 90), 68, 112) : 90;
            return Turn(delta);
        }
        if (frame.CapturedMs < _settle) return SweepDecision.Wait;
        // Give the cone a chance to reappear. Losing it is not evidence of
        // a pinned camera. Continue with the marker-only path if necessary.
        if (_turnFrom.HasValue && !camera.HasValue && frame.CapturedMs < _settle + 800)
            return SweepDecision.Wait;
        if (_turnFrom is double previous && camera is double current)
        {
            double turned = Geometry.Turn(previous, current);
            if (Math.Abs(turned) <= 12)
            {
                // A successful middle click pins the camera. Verify a failed turn
                // on a separate frame, never by toggling the lock again.
                if (frame.CapturedMs - _sampleAt >= 40 && Difference(frame, camera))
                {
                    ByDifference = true;
                    return SweepDecision.Engage;
                }
                if (frame.CapturedMs < _settle + 110) return SweepDecision.Wait;
                if (_retryTurn)
                {
                    if (!_live) return frame.CapturedMs < _settle + 2000 ? SweepDecision.Wait : SweepDecision.Frozen;
                    ByTurn = true;
                    return SweepDecision.Engage;
                }
            }
            // A partial turn can be a lock snapping to a target off-centre.
            // Measure the corrective movement from the new heading.
            if (turned < 60 && !_retryTurn)
            {
                _retryTurn = true;
                Baseline(frame, current);
                _turnFrom = current;
                return Turn(Math.Clamp(90 - turned, 30, 90));
            }
        }
        if (Probes >= 4) return SweepDecision.Empty;
        if (Probes == 0) _origin = camera;
        Baseline(frame, camera);
        _starAt = null;
        _sawStar = ByDifference = ByTurn = false;
        _turnFrom = null;
        _sent = now;
        Probes++;
        return SweepDecision.Probe;

        SweepDecision Turn(double degrees)
        {
            Pixels = Math.Max(1, (int)Math.Round(degrees * pixelsPerDegree));
            _settle = now + Math.Max(190, feedbackMs);
            return SweepDecision.Turn;
        }
    }

    // Split a single turn into bounded packets on the input thread. No
    // intervening render is needed between packets for the same view.
    public IEnumerable<int> TurnParts()
    {
        int count = (Pixels + Geometry.MaxTurnPixels - 1) / Geometry.MaxTurnPixels;
        for (int i = 0; i < count; i++)
            yield return (i + 1) * Pixels / count - i * Pixels / count;
    }

    private void Baseline(Frame frame, double? camera)
    {
        Sample(frame, _before);
        _previous.AsSpan().Clear();
        _probeYaw = _lastYaw = camera;
        _sampleAt = 0;
        _changed = _live = false;
    }

    // Two consecutive absolute-difference maps. Capping each pixel prevents
    // a single bright flash from substituting for repeated background motion.
    private bool Difference(Frame frame, double? camera)
    {
        Span<byte> current = stackalloc byte[2 * Side];
        Sample(frame, current);
        int left = 0, right = 0, active = 0;
        for (int i = 0; i < current.Length; i++)
        {
            int d = Math.Abs(current[i] - _before[i]);
            _live |= d != 0;
            if (d >= 8) active++;
            byte capped = (byte)Math.Min(10, d);
            if (_previous[i] + capped >= 15)
            {
                if (i < Side) left++;
                else right++;
            }
            _previous[i] = capped;
        }
        _sampleAt = frame.CapturedMs;
        _changed |= active >= Side / 4;
        double? pan = _probeYaw is double start && _lastYaw is double previous && camera is double end
            ? Math.Max(Math.Abs(Geometry.Turn(start, previous)), Math.Abs(Geometry.Turn(start, end))) : null;
        _lastYaw = camera;
        return Sustained(left, right, Side, pan);
    }

    // A 10-degree settling pan produced a strong two-sided change on live
    // footage. Require a steadier camera here than for a failed 90-degree turn.
    internal static bool Sustained(int left, int right, int side, double? pan) =>
        pan is <= 5 && Math.Min(left, right) * 5 >= side && (left + right) * 2 >= side;

    // Box-filter a sparse grid in the upper background. Exclude the lower
    // grass, player, minimap and party list. No screenshot survives the call.
    private static void Sample(Frame frame, Span<byte> output)
    {
        var area = frame.Content;
        var pixels = frame.Pixels;
        int index = 0;
        for (int side = 0; side < 2; side++)
        for (int y = 0; y < 18; y++)
        for (int x = 0; x < 24; x++)
        {
            int left = area.X + (26 + side * 48) * area.Width / 128 + x * area.Width * 28 / (24 * 128);
            int top = area.Y + 10 * area.Height / 72 + y * area.Height * 24 / (18 * 72);
            int sum = 0;
            for (int dy = 0; dy < 4; dy++)
            for (int dx = 0; dx < 4; dx++)
            {
                int py = top + dy * area.Height / 216;
                int px = left + dx * area.Width / 440;
                int i = py * frame.Stride + px * 4;
                sum += pixels[i] + 2 * pixels[i + 1] + pixels[i + 2];
            }
            output[index++] = (byte)(sum / 64);
        }
    }
}
