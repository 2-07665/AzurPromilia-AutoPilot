using Apap.Games.AzurPromilia;
using System.Text.Json;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void CheckCloudDelay()
    {
        var burst = new Apap.Windows.CloudInputBackoff();
        Check(burst.Fail(0, null) == 450 && burst.Fail(1000, 80) == 1060 && burst.Count == 2,
            "M and fallback mouse failures share a network-aware recovery window");
        for (int i = 2; i < 120; i++) burst.Fail(i * 10000, 300);
        Check(burst.Fail(1200000, 300) == 10000 && burst.Fail(1240000, 10) == 460 && burst.Count == 1,
            "a sustained outage backs off without exhausting a route and an idle gap clears the burst");
        burst = default;
        Check(burst.Fail(1240500, 20) == 470 && burst.Count == 1, "a confirmed action ends the previous input fault burst");
        int? network = 30;
        var delay = new CloudDelay(() => network);
        void Sample(long at, double end = 20)
        {
            delay.Observe(at, at + 20, 350);
            delay.Turn(at + 20, 30);
            delay.Observe(at + 200, at + 220, 350);
            delay.Observe(at + 300, at + 320, end);
        }
        for (int i = 1; i <= 3; i++) Sample(i * 500);
        Check(delay.FeedbackMs == null, "network ping and three turns cannot enable correction");
        Check(delay.FlightSettleMs == 320, "uncalibrated cloud turns keep original settling time");
        Sample(2000);
        Check(delay.FeedbackMs == 230, "wraparound and response interval measured from submission, not recognition");
        Check(delay.FlightSettleMs == 290, "calibrated cloud flight settles from feedback plus margin");
        delay.Turn(2320, 30);
        delay.Observe(2500, 2520, 20);
        Check(delay.Pending(2500) && !delay.Pending(2900), "stale camera suppresses corrections only within a bounded window");
        delay.Observe(2560, 2580, 50);
        Check(!delay.Pending(2560), "real feedback releases the pending turn");
        long epoch = delay.Epoch;
        network = 190;
        delay.Observe(2600, 2610, 50);
        Check(delay.FeedbackMs == null && delay.Epoch != epoch, "network spike discards motion evidence");
        Check(delay.FlightSettleMs == 320, "network spike restores conservative flight timing");
        network = null;
        for (int i = 6; i <= 10; i++) Sample(i * 500, 320);
        Check(delay.FeedbackMs == null, "opposite turns do not calibrate delay");
        for (int i = 11; i <= 14; i++) Sample(i * 500);
        Check(delay.FeedbackMs == 230, "camera feedback works without a page delay label");
        delay.Observe(7500, 7900, 20);
        Check(!delay.Enabled && delay.FeedbackMs == null, "stale frames suspend compensation");

        var history = new CloudHistory();
        for (int i = 0; i < 4; i++)
        {
            delay = new CloudDelay(() => 30, history, "cloud");
            Sample(500);
        }
        Check(delay.FeedbackMs == 230, "short routes share independent real timing samples across clock resets");
        var saved = history.Estimate!;
        delay = new CloudDelay(() => null, new(saved), "cloud");
        delay.Observe(100, 120, 350);
        delay.Observe(340, 360, 350);
        Check(delay.MotionWeight == 1, "one slow interval cannot disable motion");
        delay.Turn(360, 30);
        epoch = delay.Epoch;
        delay.Observe(400, 651, 20);
        Check(!delay.Enabled && !delay.Pending(400) && delay.Confidence == 0 && delay.MotionWeight == 0 &&
            delay.FlightSettleMs == 320, "stale observation freezes every output");
        delay.Turn(660, 30);
        delay.Observe(700, 720, 20);
        double thaw = delay.MotionWeight;
        Check(delay.Epoch == epoch && delay.FeedbackMs == 230 && thaw is > 0 and < 1 && !delay.Pending(700),
            "brief freeze retains timing but retires unverified turns");
        delay.Observe(800, 820, 20);
        Check(delay.MotionWeight > thaw, "fresh observations gradually restore participation");
        delay.Observe(1450, 1470, 20);
        Check(!delay.Enabled && delay.Epoch == epoch, "discontinuity suspends the first frame");
        delay.Observe(1550, 1570, 20);
        Check(delay.MotionWeight > 0 && delay.MotionWeight < thaw, "longer interruptions cost more influence");
        delay.Freeze(1600);
        delay.Freeze(2600);
        Check(delay.Epoch == epoch, "freeze retains the estimate through one second");
        delay.Freeze(2601);
        Check(delay.Epoch != epoch && !delay.Enabled, "repeated missing observations cannot extend the freeze");
        int ping = 36;
        var connection = new CloudHistory(saved);
        var weighted = new CloudDelay(() => ping, connection, "cloud");
        weighted.Observe(100, 120, 0);
        Close(weighted.MotionWeight, 1, "small ping changes preserve steering");
        ping = 66;
        weighted.Observe(200, 220, 0);
        Close(weighted.MotionWeight, .5, "network reduction scales the actual lead exactly once");
        weighted.Observe(300, 320, 0);
        Check(weighted.Confidence == 50 && weighted.FeedbackMs == 230 && weighted.MotionWeight == .5,
            "unchanged label cannot masquerade as recovery or erase timing");
        ping = 96;
        weighted.Observe(400, 420, 0);
        Close(weighted.MotionWeight, 1d / 3, "larger rise reduces influence further");
        ping = 20;
        weighted.Observe(500, 520, 0);
        Close(weighted.MotionWeight, 1d / 3 + .01, "recovery is bounded by elapsed time");
        Check(!connection.Paused && connection.Estimate == saved, "temporary ping changes do not rewrite stored feedback");
        ping = 0;
        for (int at = 600; at <= 8000; at += 100) weighted.Observe(at, at + 20, 0);
        Close(weighted.MotionWeight, 1d / 3 + .01 + .15, "missing labels recover only two points per second");
        ping = 30;
        weighted.Observe(8100, 8120, 0);
        Close(weighted.MotionWeight, 1d / 3 + .02 + .15, "a real reading resumes normal bounded recovery");
        var turning = new CloudHistory(saved with { FeedbackMs = 144, FrameMs = 100 });
        var pivot = new CloudDelay(() => 30, turning, "cloud");
        void Pivot(long at, double after)
        {
            pivot.Observe(at, at + 20, 350);
            pivot.Turn(at + 20, 90);
            pivot.Observe(at + 50, at + 70, 350);
            pivot.Observe(at + 150, at + 170, after);
        }
        Pivot(100, 80);
        Check(pivot.FeedbackMs == 144 && pivot.MotionWeight > 0 && !turning.Paused,
            "one 80ms response after a 90-degree turn cannot erase a stable 144ms estimate");
        Pivot(500, 80);
        Check(!turning.Paused && pivot.FeedbackMs == 144 && turning.Count == 0,
            "two borderline intervals reduce influence without rewriting or suspending timing");
        Pivot(900, 80);
        Check(turning.Paused && pivot.FeedbackMs == null, "persistent timing changes require fresh calibration");
        turning = new(saved with { FrameMs = 100 });
        pivot = new(() => 30, turning, "cloud");
        Pivot(100, 80);
        Pivot(500, 80);
        Check(turning.Paused, "two intervals entirely outside tolerance protect against an abrupt shift");
        turning = new(saved with { FeedbackMs = 144, FrameMs = 100 });
        pivot = new(() => 30, turning, "cloud");
        Pivot(100, 260);
        Check(pivot.FeedbackMs == 144 && !pivot.Pending(260), "opposite compass frame retires only that turn");
        pivot.Turn(300, 90);
        for (int at = 400; at <= 1000; at += 100) pivot.Observe(at, at + 20, 260);
        Check(pivot.FeedbackMs == 144 && !turning.Paused && turning.Count == 0,
            "unconfirmed turn cannot repeatedly report the same timeout or teach timing");
        pivot.Observe(1100, 1120, 260);
        pivot.Turn(1120, 90);
        pivot.Observe(1100, 1370, 260);
        Check(pivot.Pending(1250) && pivot.Enabled, "a replay aging past 250ms cannot cancel an outstanding turn");
        pivot.Observe(1300, 1380, 350);
        Check(!pivot.Pending(1300), "a fresh compass response retires the retained turn");
        void Unobserved(long at, double end)
        {
            pivot.Observe(at, at + 20, 350);
            pivot.Turn(at + 20, 90);
            pivot.Observe(at + 220, at + 240, 350);
            pivot.Observe(at + 670, at + 690, end);
        }
        Unobserved(1500, 80);
        Unobserved(2300, 80);
        Unobserved(3100, 350);
        Unobserved(3900, 350);
        Check(!turning.Paused && pivot.FeedbackMs != null, "sparse observations cannot prove a timeout even when still");
        for (int i = 0; i < 2; i++)
        {
            long at = 4700 + i * 800;
            pivot.Observe(at, at + 20, 350);
            pivot.Turn(at + 20, 90);
            for (int t = 100; t <= 700; t += 100) pivot.Observe(at + t, at + t + 20, 350);
            Check(turning.Paused == (i == 1), "only two independent continuously observed timeouts pause timing");
        }
        delay.Turn(820, 30);
        delay = new CloudDelay(() => 30, new(saved), "cloud");
        delay.Observe(50, 60, 60);
        Check(delay.FeedbackMs == 230 && !delay.Pending(50), "restart uses timing but not a pending turn");
        Check(saved.Confidence(saved.Measured.AddHours(24)) == 50 && saved.Confidence(saved.Measured.AddHours(48)) == 0 &&
            saved.Confidence(saved.Measured.AddSeconds(-1)) == 0, "decay, expiry and future timestamps");
        delay = new CloudDelay(() => 30, new(saved), "other");
        delay.Observe(50, 60, 60);
        Check(delay.FeedbackMs == null, "do not transfer browser profile timings");
        var old = new CloudHistory(saved with { Measured = saved.Measured.AddHours(-24) });
        delay = new CloudDelay(() => 30, old, "cloud");
        delay.Observe(50, 60, 60);
        Check(delay.FeedbackMs == 230 && delay.Confidence == 50 && delay.MotionWeight is > 0 and < .1 && delay.FlightSettleMs == 305,
            "half confidence allows only a small verified lead");
        Sample(500);
        Check(delay.FeedbackMs == 230 && delay.Confidence == 62 && delay.MotionWeight is > .2 and < .22 && old.Estimate!.Measured < saved.Measured,
            "one live turn gradually validates a day-old estimate without renewing it");
        delay = new CloudDelay(() => 200, old, "cloud");
        var retained = old.Estimate;
        delay.Observe(50, 60, 60);
        Check(delay.FeedbackMs == null && delay.MotionWeight == 0 && old.Estimate == retained,
            "changed connection pauses compensation but keeps stored timing");
        delay = new CloudDelay(() => 200, old, "cloud");
        for (int i = 1; i <= 3; i++) Sample(i * 500);
        Check(delay.FeedbackMs == null && old.Estimate == retained, "route restart cannot bypass a network pause");
        Sample(2000);
        Check(delay.FeedbackMs == 230 && delay.MotionWeight == 1 && old.Estimate?.NetworkMs == 200,
            "consistent feedback establishes the new network baseline");
        var blended = new CloudHistory(saved with { FeedbackMs = 190 });
        delay = new CloudDelay(() => 30, blended, "cloud");
        for (int i = 1; i <= 4; i++) Sample(i * 500);
        Check(blended.Estimate?.FeedbackMs == 200 && delay.FeedbackMs == 223, "live feedback follows the recent median faster than stored timing");
        foreach (int hours in new[] { 42, 43 })
        {
            delay = new CloudDelay(() => 30, new(saved with { Measured = saved.Measured.AddHours(-hours) }), "cloud");
            delay.Observe(50, 60, 60);
            Check(delay.MotionWeight == 0 && (delay.FeedbackMs != null) == (hours == 42), "only timing participates at 30 percent, neither below");
        }
        delay.Decision(false);
        delay.Decision(true);
        Check(delay.Eligible == 2 && delay.Participated == 1 && delay.Checks == 0 && delay.Adjustments == 0,
            "motion participation is independent of comparison and adjustment counts");
        Sample(500);
        Check(delay.FeedbackMs == 230 && delay.MotionWeight is > 0 and < .08, "weak timing grants limited motion authority");
        var motion = new CloudMotion();
        for (int i = 0; i <= 4; i++)
        {
            double lead = motion.Observe(new(2 * i, 0), i * 200, 0, delay.FeedbackMs, 90) * delay.MotionWeight;
            Check(i < 4 ? lead == 0 : lead is > 0 and < .16, "low confidence cannot bypass motion verification");
        }
        Sample(1000);
        Check(delay.MotionWeight > 0, "additional real evidence restores motion before cache renewal");
        delay = new CloudDelay(() => 30, new(saved with { Measured = saved.Measured.AddDays(-3) }), "cloud");
        for (int i = 1; i <= 3; i++) Sample(i * 500);
        Check(delay.FeedbackMs == null, "expired history gets no shortcut");

        foreach (var invalid in new[] { saved with { Measured = saved.Measured.AddDays(-3) },
            saved with { Measured = saved.Measured.AddDays(1) }, saved with { FrameMs = 0 },
            saved with { BaselineMeasured = saved.Measured.AddDays(-3) }, saved with { BaselineMeasured = saved.Measured.AddDays(1) } })
        {
            var stale = new CloudHistory(invalid);
            delay = new(() => 140, stale, "cloud");
            delay.Observe(100, 120, 0);
            Check(!stale.Paused && stale.NetworkWeight == 1, "invalid timing or network age cannot trigger a spike");
            stale = new(invalid);
            delay = new(() => null, stale, "cloud");
            for (int i = 1; i <= 4; i++) Sample(i * 500);
            Check(stale.Estimate is { NetworkMs: 0, BaselineMeasured: null, FeedbackMs: 230 },
                "fresh turns cannot renew a stale baseline without a label");
        }
        var dated = saved.Measured.AddHours(-47);
        var missing = new CloudHistory(saved with { BaselineMeasured = dated });
        delay = new(() => null, missing, "cloud");
        for (int i = 1; i <= 4; i++) Sample(i * 500);
        var persisted = JsonSerializer.Deserialize<CloudEstimate>(JsonSerializer.Serialize(missing.Estimate))!;
        Check(persisted.BaselineMeasured == dated && persisted.Baseline(persisted.Measured) == 30 &&
            persisted.Baseline(dated.AddHours(48)) == 0, "baseline expires independently across feedback saves and restart");

        var noisy = new CloudHistory(saved with { NetworkJitterMs = 100, NetworkMeasured = saved.Measured.AddMinutes(-1) });
        delay = new CloudDelay(() => null, noisy, "cloud");
        for (int i = 1; i <= 4; i++) Sample(i * 500);
        Check(delay.MotionWeight > 0 && noisy.Estimate!.NetworkMeasured == saved.Measured.AddMinutes(-1),
            "four real turns outweigh historical network jitter without refreshing missing measurements");

        var legacy = JsonSerializer.Deserialize<CloudEstimate>("""
            {"Profile":"cloud","FeedbackMs":230,"JitterMs":0,"NetworkMs":30,"FrameMs":150,"Measured":"2026-01-01T00:00:00Z"}
            """)!;
        Check(legacy.Confidence(legacy.Measured) == 100 && legacy.Walk == null && legacy.TurnMargin(legacy.Measured) == 0,
            "old timing files need no movement fields");
        Check(legacy.Confidence(legacy.Measured, 20) == 50 && legacy.Confidence(legacy.Measured.AddHours(12), 20) == 53,
            "a frame cadence mismatch costs half as much after twelve hours");
        var learning = new CloudHistory();
        network = 30;
        delay = new CloudDelay(() => network, learning, "cloud");
        for (int i = 1; i <= 4; i++)
        {
            if (i == 3) network = 68;
            Sample(i * 500, 14);
        }
        var timing = learning.Estimate!;
        Check(timing.NetworkJitterMs == 38 && timing.Confidence(timing.Measured) == 75 &&
            timing.Confidence(timing.Measured.AddHours(6)) == 74, "page ping variation loses half its weight in six hours");
        Check(timing.TurnMargin(timing.Measured) == 20 && timing.TurnMargin(timing.Measured.AddDays(7)) == 10 &&
            timing.TurnMargin(timing.Measured.AddDays(14)) == 0 && delay.FlightSettleMs > 300,
            "partial compass response lengthens settling without changing the command");
        Sample(2500, 14);
        Check(learning.Estimate!.NetworkMeasured == timing.NetworkMeasured && learning.Estimate.NetworkJitterMs == 38,
            "repeated page label does not renew or erase measured jitter");
        timing = learning.Estimate;
        void Stop(int mode, double coast)
        {
            delay.Braking.Begin(default, 0, 90, 10, 200, mode);
            delay.Braking.Observe(new(2, 0), 200, mode);
            delay.Braking.Observe(new(2 + coast, 0), 400, mode);
            delay.Braking.Observe(new(2 + coast, 0), 600, mode);
        }
        for (int mode = 0; mode < 3; mode++)
        {
            Stop(mode, 1 + mode * .25);
            Check(delay.Braking.Extra(mode, 10) == 0, "one release is not persisted as verified");
            Stop(mode, 1 + mode * .25);
        }
        var restored = JsonSerializer.Deserialize<CloudEstimate>(JsonSerializer.Serialize(learning.Estimate))!;
        Check(restored == learning.Estimate && restored.Measured == timing.Measured, "saving stops preserves timing age");
        var walk = restored.Walk!;
        Close(walk.Extra(10, walk.Measured.AddDays(7)), .5, "coasting halves in a week");
        Check(walk.Extra(10, walk.Measured.AddDays(14)) == 0 && walk.Extra(10, walk.Measured.AddSeconds(-1)) == 0,
            "expired and future coasting evidence is ignored");
        learning = new(restored);
        delay = new CloudDelay(() => null, learning, "cloud");
        Check(delay.Braking.Extra(0, 10) is > .99 and <= 1 && delay.Braking.Extra(1, 10) is > 1.24 and <= 1.25 &&
            delay.Braking.Extra(2, 10) is > 1.49 and <= 1.5 && delay.Braking.Extra(0, 20) == 0,
            "direct restart lookup separates mode and speed");
        Stop(0, 1);
        for (int i = 1; i <= 4; i++) Sample(i * 500);
        Check(learning.Estimate!.Walk == walk && learning.Estimate.NetworkMeasured == restored.NetworkMeasured,
            "a single stop and fresh turns cannot renew old braking or missing ping evidence");
        Stop(0, 0);
        Check(learning.Estimate.Walk == null && learning.Estimate.Mount == restored.Mount, "contradiction withdraws only one mode");
        delay = new CloudDelay(() => 250, new(restored), "cloud");
        delay.Observe(50, 60, 60);
        Check(delay.Braking.Extra(1, 10) == 0 && new CloudDelay(() => null, new(restored), "other").Braking.Extra(1, 10) == 0,
            "network pause and different profiles exclude old stops");
        var relearn = new CloudHistory(restored with { Flight = restored.Flight! with { Measured = saved.Measured.AddDays(-15) } });
        delay = new(() => 250, relearn, "cloud");
        for (int i = 1; i <= 4; i++) Sample(i * 500);
        Check(!relearn.Paused && relearn.Estimate is { NetworkMs: 250, Flight: null } refreshed &&
            refreshed.Walk == restored.Walk && refreshed.Mount == restored.Mount && delay.Braking.Extra(1, 10) > 1.24,
            "relearning restores only independently valid stops without renewing their dates");
    }
}
