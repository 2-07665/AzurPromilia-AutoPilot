using Apap.Games.AzurPromilia;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void CheckCloudMotion()
    {
        var frames = new CloudDecisions();
        Check(frames.Read(10, 15) && frames.Fix(10, 15), "first picture provides a fix");
        Check(!frames.Read(10, 15) && !frames.Fix(10, 15) && !frames.Read(10, 14), "replay cannot vote or drive again");
        Check(frames.Read(10, 16) && !frames.Fix(10, 15) && frames.Fix(10, 16), "same surface new picture");
        Check(frames.Read(11, 1) && frames.Fix(11, 1), "new surface restarts picture numbering");
        Close(CloudDecisions.Beyond(new(13, 20), new(10, 10), 90), 3, "overshoot excludes cross-track drift");
        Close(CloudDecisions.Beyond(new(9, 10), new(10, 10), 90), 0, "stopping short is not overshoot");
        var track = new CloudMotion();
        double East(int i, long epoch = 0, int? feedback = 200) =>
            track.Observe(new(2 * i, 0), 200 * i, epoch, feedback, 90);

        for (int i = 0; i < 4; i++) Close(East(i), 0, "cloud shadow before three comparisons");
        Check(track.Comparison is { Raw: 2, Predicted: < .001 }, "cloud compares against later measurement");
        Close(East(3), 0, "same measurement cannot vote again");
        Check(track.Weight == 0 && track.SpeedTrust == 0 && track.DirectionTrust == 0, "cold track has no authority");
        Check(track.Comparison == null, "duplicate cannot score a pending forecast");
        Close(East(4), 1, "third comparison starts at half weight");
        Close(track.Weight, .5, "weight scales capped distance");
        Close(track.Observe(new(8, 2), 1000, 0, 200, 0), 0, "cross-track error immediately disables lead");
        Check(track.Comparison is { Predicted: > 2 }, "error includes lateral displacement");

        track.Reset();
        for (int i = 0; i < 5; i++) East(i);
        Close(East(5, 1), 0, "epoch drops verified motion");
        Check(track.Comparison == null, "epoch drops pending comparison");
        for (int i = 6; i < 9; i++) East(i, 1);
        Close(East(9, 1, null), 0, "unknown feedback disables compensation");
        Close(East(10, 1), 0, "unknown feedback clears evidence");

        track.Reset();
        for (int i = 0; i < 6; i++)
            Close(track.Observe(new(i * 5, 0), i * 500, 0, 200, 90), 0, "late samples cannot validate short forecasts");
        track.Reset();
        for (int i = 0; i < 4; i++) track.Observe(new(5 * i, 0), i * 250, 0, 800, 90);
        Close(track.Observe(new(20, 0), 1000, 0, 800, 90), 1, "weight applies after distance cap");
        Close(track.Observe(new(25, 0), 1250, 0, 800, 90), 1.5, "fourth comparison increases weight");
        Close(track.Observe(new(30, 0), 1500, 0, 800, 90), 2, "cloud lead capped in map units");
        Check(track.Comparison is { HorizonMs: 250 }, "feedback horizon capped");
        Close(track.Observe(new(31, 0), 1550, 0, 400, 90), 0, "capped horizon cannot hide feedback change");
        Close(track.Observe(new(25, 0), 3000, 0, 800, 90), 0, "sample gap clears confidence");

        // 10 fps: the fix following a 141 ms forecast often arrives at 203 ms.
        track.Reset();
        for (int i = 0; i < 4; i++)
            Close(track.Observe(new(1.624 * i, 0), 203 * i, 0, 141, 90), 0, "late capture still needs three votes");
        Close(track.Observe(new(6.496, 0), 812, 0, 141, 90), .564, "lead uses delay, not validation interval");
        Check(track.Comparison is { ElapsedMs: 203, Predicted: < .001, Reason: "ok" }, "forecast evaluated at measured timestamp");
        Close(track.Observe(new(8.896, 0), 1112, 0, 141, 90), 0, "sparse fix blocks previously verified lead");
        Check(track.Comparison == null && track.Reason == "late", "late forecast excluded from statistics");

        // At 20 Hz each fix is below MotionTrack's course floor. Only frozen forecasts vote.
        track.Reset();
        for (int i = 0; i < 12; i++)
            Close(track.Observe(new(.5 * i, 0), 50 * i, 0, 200, 90), 0, "intermediate fixes cannot accelerate validation");
        Close(track.Observe(new(6, 0), 600, 0, 200, 90), 1, "third independent forecast");
        Close(track.Observe(new(6.5, 0), 650, 0, 200, 90), 1, "continuous lead between comparisons");
        Check(track.Comparison == null, "continuous output does not count as a comparison");
        Close(track.Observe(new(6.5, 0), 650, 0, 200, 90), 1, "same capture reuses verified lead");
        Check(track.Reason == "duplicate" && track.Comparison == null, "reuse is not evidence");
        Close(track.Observe(new(7, 0), 700, 0, 200, 90), 1, "duplicate does not increase confidence");
        Close(track.Observe(new(7.5, 0), 750, 0, 200, 90), 1.5, "next independent vote");
        Close(track.Observe(new(8, 0), 800, 0, 100, 90), 0, "delay change invalidates before forecast matures");
        Close(track.Observe(new(9.5, 0), 950, 0, 100, 90), 0, "delay change clears votes");
        Check(track.Observe(new(10.5, 0), 1050, 0, 100, 90) > 0, "new delay verified at its own horizon");

        track.Reset();
        for (int i = 0; i <= 6; i++) East(i);
        Close(track.Observe(new(12, 0), 1400, 0, 200, 90), 0, "repeated position suspends lead");
        Check(track.Comparison == null, "repeated position cannot score a forecast");
        Check(track.SpeedTrust > track.DirectionTrust && track.DirectionTrust > 0 && track.Weight == 0,
            "short hold ages direction faster than speed");
        track.Reset();
        for (int i = 0; i <= 6; i++) East(i);
        Close(track.Observe(new(12, 1), 1250, 0, 200, 90), 0, "lateral error disables intermediate lead");
        for (int i = 1; i <= 12; i++)
        {
            Close(track.Observe(new(12 + i % 2 * .1, 1), 1250 + 100 * i, 0, 200, 90), 0, "stationary jitter");
            Check(track.Comparison == null, "jitter is not a comparison");
        }

        CheckCloudEstimator();
        CheckCloudModeMemory();
        CheckCloudBraking();
        Close(CloudMotion.SteeringOffset(new(0, 0), new(10, 0), 90, 2), 0, "on-course pass needs no turn");
        Close(CloudMotion.SteeringOffset(new(0, 0), new(5, 0), 80, 2), 4, "pass correction bounded and opposed to drift");
        Close(CloudMotion.SteeringOffset(new(0, 0), new(3, 0), 80, 2), 0, "avoid near-target bearing reversal");
        Check(CloudMotion.Brake(5, 4, 1.2, 2) && !CloudMotion.Brake(5, 4, 1.2, 10) &&
            !CloudMotion.Brake(6, 4, 2, 0) && !CloudMotion.Brake(4, 4, 2, 0), "brake only in measured approach band");
    }

    private static void CheckCloudEstimator()
    {
        var track = new CloudMotion();
        double Fix(double x, long ms, double y = 0) => track.Observe(new(x, y), ms, 0, 100, 90);
        void Warm()
        {
            track.Reset();
            for (int i = 0; i <= 7; i++) Fix(i, i * 100);
        }

        Warm();
        double reduced = Fix(8.5, 800);
        Check(reduced is > 0 and < .6 && track.Reason == "reduced", "isolated residual halves confidence");
        Close(Fix(8.5, 800), reduced, "duplicate cannot compound penalty");
        Check(Fix(9, 900) > 0 && track.Reason == "ok", "one outlier retains the track");

        Warm();
        Fix(8.5, 800);
        Close(Fix(10, 900), 0, "consecutive residuals revoke lead");
        Check(track.Reason == "consecutive", "revocation logged");
        Check(track.DirectionTrust > track.SpeedTrust && track.SpeedTrust > 0 && track.Weight == 0,
            "longitudinal errors lower speed trust independently");
        Close(Fix(11, 1000), 0, "revoked confidence cannot leak");
        Close(Fix(12, 1100), 0, "fresh course alone cannot resume lead");
        Check(Fix(13, 1200) > 0, "one independent posterior revalidates prior speed");

        Warm();
        Fix(8.5, 800);
        Fix(9, 900);
        double beforeTurn = track.Weight;
        track.Observe(new(10, 0), 1000, 0, 100, 105);
        Close(track.Weight, beforeTurn / 2, "alternating axes halve actual authority");

        Warm();
        Fix(8.5, 800);
        Fix(8.58, 850);
        Check(track.Comparison == null && track.Reason == "reduced", "intermediate correction cannot pardon a miss");
        Fix(9.5, 900);
        Check(track.Comparison is { Reason: "reduced" } && track.Weight is > 0 and < .25,
            "small second miss degrades without immediate revocation");
        Close(Fix(10.95, 1000), 0, "persistent residuals exhaust authority");

        Warm();
        track.Observe(new(7.5, 0), 750, 0, 100, 105);
        Check(track.Comparison == null, "early yaw is not an independent vote");
        track.Observe(new(8, 0), 800, 0, 100, 105);
        Check(track.Comparison is { ElapsedMs: 100 } && track.Weight is > .25 and < .5,
            "brief repeated yaw keeps the original horizon and decays by elapsed time");

        Warm();
        track.Observe(new(8, 0), 800, 0, 150, 90);
        Check(track.Comparison == null && track.Reason == "delayChange", "changed delay excluded even when due");

        foreach (int interval in new[] { 50, 100, 125, 200 })
        {
            track.Reset();
            int votes = 0;
            for (int at = 0; at <= 1600; at += interval)
            {
                double lead = Fix(at * .003, at);
                if (track.Comparison is { } sample)
                {
                    Check(sample.ElapsedMs is >= 75 and <= 250 && sample.Raw > .35, "slow independent displacement");
                    votes++;
                }
                if (votes < 3) Close(lead, 0, "slow movement needs three independent votes");
                else Check(lead > 0, "slow movement retains authority between votes");
            }
            Check(votes >= 3, "slow straight travel qualifies across capture rates");
        }
        track.Reset();
        for (int at = 0; at < 1000; at += 50) Fix((at / 100) * .3, at);
        Check(Fix(3, 1000) > 0 && track.Comparison is { ElapsedMs: 200 },
            "slow quantized travel accumulates across holds and small steps");

        Warm();
        Check(Fix(8.2, 800, .2) is > 1 and < 1.2 && track.Heading is > 90 and < 100,
            "velocity follows small speed and course changes without snapping");
        Check(track.Comparison is { Predicted: > .28 and < .29 }, "posterior uses untouched forecast");
        Close(Fix(50, 900), 0, "jump invalidates verified motion");
        Check(track.Reason == "jump" && track.Heading == 0, "jump clears direction");
        Check(track.SpeedTrust == 0 && track.DirectionTrust == 0 && track.Weight == 0, "jump removes all memory");
        Warm();
        track.Freeze(700, turning: true);
        track.Freeze(1200);
        Check(track.SpeedTrust is > 0 and < 1 && track.DirectionTrust == 0 && track.Weight == 0 && track.Heading == 0,
            "turn keeps only speed");
        double North(int i) => track.Observe(new(7, -2 * i), 1400 + 200 * i, 0, 200, 0);
        Close(North(0), 0, "700 ms turn requires a fresh origin");
        Close(North(1), 0, "90 degree course needs posterior");
        Close(North(1), 0, "same timestamp cannot validate new course");
        Check(track.DirectionTrust == 0 && track.Comparison == null, "turn cannot reuse east evidence");
        Check(North(2) > 0 && track.Weight is > 0 and <= .5 && track.Heading == 0, "verified north revives reduced lead");
        Warm();
        for (int at = 800; at <= 1800; at += 100) track.Freeze(at, true);
        Check(track.SpeedTrust == 0 && track.Weight == 0, "repeated freezes cannot extend memory");
        Warm();
        track.Freeze(800);
        Check(track.SpeedTrust > 0 && track.DirectionTrust > 0 && track.Weight == 0 && track.Comparison == null,
            "short interruption retains memory without a live forecast");
        Close(Fix(9, 900), 0, "interruption discards pending comparison");
        Close(Fix(11, 1100), 0, "interruption needs a measured course");
        Check(Fix(12, 1200) > 0, "short interruption resumes after verification");
        Warm();
        Close(Fix(17, 1701), 0, "loss beyond one second forces cold start");
        Check(track.SpeedTrust == 0 && track.DirectionTrust == 0 && track.Comparison == null, "loss clears all evidence");
        Warm();
        Close(Fix(7, 750), 0, "quantized fix suspends output");
        double held = track.SpeedTrust;
        Close(Fix(7, 750), 0, "duplicate hold");
        Close(track.SpeedTrust, held, "duplicate does not decay twice");
        Check(Fix(8, 800) > 0 && track.Comparison is { ElapsedMs: 100, Predicted: < .001 },
            "quantized samples use full displacement interval");
        Warm();
        Check(track.Observe(new(8, 0), 800, 0, 100, 105) > 0 && track.SpeedTrust > track.DirectionTrust,
            "moderate yaw only reduces direction trust");
        Warm();
        Close(Fix(10, 1000), 0, "late fix does not vote");
        Check(track.SpeedTrust > 0 && track.DirectionTrust > 0 && track.Weight == 0, "late fix preserves decayed memory");
        Fix(12, 1200);
        Check(Fix(13, 1300) > 0, "late fix quickly revalidated");
        Warm();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 8; i < 1008; i++) Fix(i, 100 * i);
        Check(GC.GetAllocatedBytesForCurrentThread() == before && track.Weight == 1, "steady motion allocates nothing");
        Warm();
        Close(Fix(double.NaN, 800), 0, "invalid measurement clears lead");
        Check(track.Reason == "invalid" && track.Comparison == null, "invalid measurement cannot vote");
    }

    private static void CheckCloudModeMemory()
    {
        var track = new CloudMotion();
        void Train()
        {
            track.Reset();
            for (int i = 0; i <= 7; i++)
            {
                long at = 10000 + i * 100;
                track.SwitchMode(0, at);
                track.Observe(new(i, 0), at, 42, 100, 90);
            }
            Check(track.Weight == 1, "first epoch keeps mode binding");
            track.SwitchMode(2, 10800);
            Check(track.SpeedTrust == 0 && track.Heading == 0 && track.Weight == 0, "new mode starts cold");
            track.Freeze(10800);
            track.Observe(new(40, 0), 10800, 42, 100, 90);
        }

        Train();
        track.SwitchMode(0, 11000);
        Check(track.SpeedTrust is > 0 and < 1 && track.DirectionTrust == 0 && track.Comparison == null,
            "only decayed verified speed returns");
        Close(track.Observe(new(0, 0), 11000, 42, 100, 0), 0, "restored mode needs origin");
        Close(track.Observe(new(0, -2), 11200, 42, 100, 0), 0, "restored mode needs new course");
        Close(track.Observe(new(0, -3), 11300, 42, 100, 0), .5, "fresh posterior restores limited lead");
        Train();
        track.SwitchMode(0, 11750);
        Check(track.SpeedTrust == 0, "expiry measured from verification, not switch");
        Train();
        track.Reset();
        track.SwitchMode(0, 11000);
        Check(track.SpeedTrust == 0, "reset forgets inactive modes");
        Train();
        track.SwitchMode(0, 11000);
        track.Observe(new(0, 0), 11000, 43, 100, 0);
        Check(track.SpeedTrust == 0, "new epoch discards restored speed");
        Train();
        track.Observe(new(70, 0), 10900, 42, 100, 90);
        track.SwitchMode(0, 11000);
        Check(track.SpeedTrust == 0, "jump clears inactive memory");
    }

    private static void CheckCloudBraking()
    {
        var brakes = new CloudBraking();
        void Release(int mode, double coast, int feedback = 200)
        {
            brakes.Begin(new(0, 0), 0, 90, 10, feedback, mode);
            brakes.Observe(new(feedback * .01, 0), feedback, mode);
            double stop = feedback * .01 + coast;
            brakes.Observe(new(stop, 0), feedback + 200, mode);
            brakes.Observe(new(stop, 0), feedback + 400, mode);
        }

        Release(0, 1);
        Close(brakes.Extra(0, 10), 0, "one stop is unverified");
        Release(0, 1, 400);
        Close(brakes.Extra(0, 10), 1, "full feedback travel removed once");
        Close(brakes.Extra(0, 5), .5, "coasting scales with speed");
        Close(brakes.Extra(1, 10), 0, "walk cannot seed mount");
        Release(1, 1.5);
        Release(1, 1.5);
        Close(brakes.Extra(1, 10), 1.5, "mount independent of walk");
        Close(brakes.Extra(1, 20), 2, "bounded extra");
        Release(2, 0);
        Release(2, .1);
        Close(brakes.Extra(2, 10), 0, "feedback and jitter are not inertia");
        Release(2, 1);
        brakes.Begin(new(0, 0), 0, 0, 10, 200, 2);
        brakes.Observe(new(0, -3), 400, 2);
        brakes.Observe(new(0, -3), 400, 2);
        Close(brakes.Extra(2, 10), 0, "duplicate cannot establish standstill");
        brakes.Cancel();
        brakes.Observe(new(0, -3), 600, 2);
        Close(brakes.Extra(2, 10), 0, "cancel discards pending stop");
        brakes.Begin(new(0, 0), 0, 0, 10, 200, 2);
        brakes.Observe(new(0, -3), 400, 1);
        brakes.Observe(new(0, -3), 600, 2);
        brakes.Observe(new(0, -3), 800, 2);
        Close(brakes.Extra(2, 10), 0, "mode change cancels stop");
        brakes.Begin(new(0, 0), 0, 0, 10, 200, 2);
        brakes.Observe(new(2, -3), 400, 2);
        brakes.Observe(new(2, -3), 600, 2);
        Close(brakes.Extra(2, 10), 0, "sideways motion cannot train braking");
        Release(2, 1);
        Close(brakes.Extra(2, 10), 1, "flight retains completed samples across cancel");
        Release(2, 0);
        Close(brakes.Extra(2, 10), 0, "contradictory stop withdraws extra");
    }
}
