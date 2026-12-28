using Apap.Games.AzurPromilia.Vision;
using Apap.Games.AzurPromilia.Farm;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void BossRecognition()
    {
        Check(BossReading.AtSlot(651, 97) && BossReading.AtSlot(658, 94) &&
            !BossReading.AtSlot(685, 96) && !BossReading.AtSlot(652, 131),
            "only contours aligned with the fixed boss slot need panel corroboration");
        var fight = new BossEncounter();
        long t = 1000;
        bool Bar(int dots, double? hp, bool combat = true, bool locked = true, bool combo = false, bool opening = false)
            => fight.Read(t += 200, new(dots, hp), combat, locked, combo, opening);
        void Clear(int count, bool locked = false, bool combo = false, bool combat = false, bool readable = true)
        {
            for (int i = 0; i < count; i++) fight.Missing(t += 200, combat, locked, combo, readable);
        }

        // The final bar oscillated between zero and one pip, with non-adjacent
        // 2-pip flashes and a measured sliver followed by an unreadable fill.
        Bar(0, .102);
        Bar(1, .099);
        Bar(0, .095);
        for (int i = 0; i < 5; i++)
        {
            Bar(2, .09 - i * .015);
            Bar(0, .085 - i * .015);
            Bar(1, .08 - i * .015);
            Bar(0, null);
            Check(!fight.Multi, "isolated extra pips never latch a refill requirement");
        }
        Bar(2, .035);
        Bar(2, .035);
        Bar(0, .035);
        Check(!fight.Multi, "two noisy samples among stable single-bar readings do not latch an extra bar");
        Bar(0, .006);
        Bar(0, null, false, false);
        Check(fight.Health == .006 && !fight.Pending, "an unreadable live panel cannot start a review");
        Clear(8);
        Check(!fight.Ready(t), "a sliver still requires the full visible window");
        Clear(1);
        Check(fight.Ready(t) && !fight.Ready(t + 1), "only a current clean sample can settle");
        Clear(1, readable: false);
        Check(!fight.Ready(t), "missing lock templates cannot count as an empty screen");
        Clear(1, combat: true);
        Check(fight.ClearMs == 0 && !fight.Ready(t), "returning combat cancels a clean interval");
        Bar(1, .004);
        Check(!fight.Pending && fight.ClearMs == 0, "a returning strip resumes the fight");

        fight.Reset();
        Bar(1, .018);
        Bar(0, null);
        Bar(0, .015);
        Bar(1, null);
        Bar(0, .11);
        Check(fight.Health == .015, "one bright flash on the sliver does not change the measurement");
        Clear(8);
        Clear(1, locked: true);
        Check(fight.Pending && fight.ClearMs == 0 && fight.SawLock, "a residual star restarts only the clock");
        Clear(8);
        Check(!fight.Ready(t), "time before a late star cannot count");
        Clear(1);
        Check(fight.Ready(t), "the same encounter survives a fading lock");
        Clear(1, locked: true);
        long deadline = fight.Deadline;
        while (t < deadline - 200) Clear(1, locked: true);
        Check(!fight.Ready(t) && fight.Deadline == deadline, "a persistent lock cannot extend or clear review");
        Check(fight.Missing(t = deadline, false, false, false) && !fight.Watching, "a review expires once");
        Check(!fight.Missing(t += 200, false, false, false), "an expired review is not renewed");

        fight.Reset();
        Bar(2, .995);
        Bar(2, .306);
        Bar(1, .821);
        Check(fight.Multi, "one reading is insufficient for a refill");
        Check(Bar(1, .821) && !fight.Multi, "two measured refills confirm the final phase");
        Bar(2, .818);
        Check(!fight.Multi, "a single extra pip after a confirmed refill is noise");
        Bar(1, .55);
        fight.Hide(t += 250, true);
        fight.Hide(t += 2300, true);
        Bar(1, .153, false, false);
        Bar(1, .018, false, false);
        Bar(1, .016, false, false);
        Clear(9);
        Check(fight.Locked && fight.Ready(t), "a known ultimate can bridge the earlier lock");
        fight.Hide(t += 500, true);
        fight.Hide(t += 3600, true);
        Clear(1);
        Check(fight.ClearMs == 0 && !fight.Ready(t), "hidden time and first recovery sample never count");
        Clear(9);
        Check(fight.Ready(t), "a fresh clean interval after the animation can settle");
        fight.Hide(t += 6100, true);
        Check(!fight.Watching, "an animation cannot preserve evidence forever");

        foreach (int dots in new[] { 2, 3 })
        {
            fight.Reset();
            Bar(dots, .91);
            Bar(dots, .10);
            Bar(1, .08);
            Bar(0, .01);
            Clear(17);
            Check(fight.Multi && !fight.Pending && !fight.Ready(t), "losing pips is never a refill");
            fight.Hide(t += 1300, false);
            Check(fight.Multi && !fight.Locked, "unknown gaps lose combat but preserve phase protection");
            Bar(1, .11);
            Bar(0, null);
            Bar(0, .98);
            Check(Bar(0, .98), "a clear zero-pip refill can resolve a known low multi-bar");
            Check(!fight.Hit, "damage from the old bar cannot prove a kill on the new one");
        }
        fight.Reset();
        Bar(2, .8);
        Bar(2, .12);
        Bar(1, .94);
        fight.Hide(t += 200, true);
        fight.Hide(t += 1900, true);
        Check(!Bar(1, .94) && fight.Multi, "a hidden interval interrupts a refill vote");
        Check(Bar(1, .94), "only two new visible samples can complete the refill");
        fight.Reset();
        Bar(2, .95);
        Bar(2, .13);
        Bar(1, .95);
        Clear(1);
        Check(!Bar(1, .95) && fight.Multi, "a missing panel separates refill samples");
        Check(Bar(1, .95), "the second visible refill resolves a pending transition");
        fight.Reset();
        Bar(2, .77);
        Bar(2, .76);
        Bar(1, .77);
        Bar(1, .78);
        Check(fight.Multi, "small changes are not a refill");
        Bar(1, .95);
        Check(Bar(1, .95), "a return close to full with fewer pips confirms a refill");
        Bar(2, .76);
        Bar(2, .74);
        Bar(1, .73);
        Bar(2, .72);
        Check(fight.Multi, "three positives in five readings revive the phase veto");
        fight.Reset();
        Bar(2, null, true, true, true, true);
        Clear(17);
        Check(!fight.Pending, "even one ambiguous opening with several pips cannot be a burst");

        foreach (double? hp in new double?[] { 1, .8, null })
        {
            fight.Reset();
            Bar(1, hp, false, true, false, true);
            Clear(1);
            Check(!fight.Pending, "an opening lock alone supplies no hit");
            Clear(1, combo: true);
            Check(fight.Burst && fight.Pending, "a late combo may follow the only locked panel");
            Clear(9);
            Check(fight.ClearMs == 0, "the entire combo hold is excluded");
            Clear(14);
            Check(!fight.Ready(t), "three clear seconds are required even after probing");
            Clear(1);
            Check(fight.NeedsProbe && !fight.Ready(t), "the opening must prompt for a fresh lock probe");
            fight.Probe(t);
            Clear(1);
            Check(!fight.Ready(t), "a probe cannot be judged before the input has settled");
            Clear(1);
            Check(fight.Ready(t),
                "a high or unreadable burst requires an active lock check");
        }
        fight.Reset();
        Clear(1, true, true, true);
        Clear(20);
        Check(!fight.Watching && !fight.Pending, "stars and combo without any boss UI cannot score");
        Bar(0, .98, false, false, true, true);
        Clear(17);
        Check(!fight.Pending, "a combo without a matching lock cannot score");
        fight.Reset();
        Bar(0, .98, false, true, false, true);
        Clear(6);
        Clear(1, combo: true);
        Clear(21);
        Check(!fight.Pending, "the opening cannot borrow a combo after 1.2 seconds");

        fight.Reset();
        Bar(1, .90);
        Bar(1, .75);
        Bar(0, .65);
        Clear(16);
        Check(fight.NeedsProbe && !fight.Ready(t), "recent damage needs a lock check");
        fight.Probe(t);
        Clear(2);
        Check(fight.Ready(t),
            "a recent sustained HP drop can precede a high-damage finishing hit");
        Clear(1, locked: true);
        Clear(18);
        Check(!fight.Pending && !fight.Ready(t), "a successful re-lock vetoes review until a real panel returns");
        Bar(1, .65);
        for (int i = 0; i < 15; i++) Bar(1, .65);
        Clear(16);
        Check(!fight.Pending, "stale damage is not a high-health kill");
        fight.Reset();
        for (int i = 0; i < 10; i++) Bar(1, .15);
        Clear(16);
        Check(!fight.Pending, "a stationary 15 percent bar with no damage is insufficient");
        fight.Reset();
        // The flower report had a red contour but no title, gauge or slot.
        for (int i = 0; i < 12; i++) Clear(1, combat: true);
        Clear(20);
        Check(!fight.Watching && !fight.Pending && !fight.Ready(t),
            "a generic contour cannot create boss evidence without a panel");
        Bar(1, .15);
        Bar(1, .04);
        Clear(6);
        Check(!fight.Ready(t), "a one-second drop-out does not finish a fight");
        Bar(0, null, false, false);
        Check(fight.Locked && fight.Health == .04 && !fight.Reviewing && fight.ClearMs == 0,
            "the returning panel cancels review even before the red fill is readable");
        Clear(8);
        Check(!fight.Ready(t), "the second drop-out cannot borrow clear time from the first");
        Clear(1);
        Check(fight.Ready(t), "a genuine finish after a short gap can still be counted");
        fight.Reset();
        Bar(1, .21);
        Bar(1, .14);
        Clear(9);
        Check(fight.Ready(t), "a measured low-health finish does not require seeing five percent");
        fight.Reset();
        Bar(1, .85);
        Bar(1, .84);
        Bar(1, .84);
        Clear(16);
        Check(!fight.Pending, "one small change on an otherwise stable bar is not damage");
        fight.Reset();
        Bar(1, .995);
        Bar(1, .995);
        Bar(1, .085);
        Clear(10);
        Check(!fight.Ready(t), "a one-frame flash cannot turn full health into a terminal kill");
        Bar(1, .995);
        Bar(1, .995);
        for (int i = 0; i < 15; i++) Bar(1, .995, true, true, true);
        Clear(1);
        Clear(11, locked: true);
        Clear(17);
        Check(!fight.Pending, "a stable full phase with a combo and a fading lock is not a kill");
        fight.Reset();
        Bar(1, .08);
        Bar(1, .03);
        Bar(1, .995, false, false);
        Clear(10);
        Check(!fight.Pending, "a possible refill blocks a sliver kill immediately");
        Bar(1, .99, false, false);
        Check(fight.Health == .03 && fight.Locked, "a returning high bar must restart confirmation after a gap");
        Bar(1, .99, false, false);
        Clear(17);
        Check(!fight.Pending && !fight.Locked && !fight.Hit, "confirmed reset drops old lock and damage");
        fight.Reset();
        Bar(1, .20);
        Bar(1, .05);
        for (int i = 0; i < 31; i++) Bar(1, null, false, false);
        Clear(16);
        Check(fight.Health == null && !fight.Pending, "unknown readings cannot preserve old HP indefinitely");
        fight.Reset();
        Bar(1, .11);
        for (int i = 0; i < 8; i++) Bar(1, null);
        Bar(1, .04);
        Clear(9);
        Check(!fight.Ready(t), "a lone sliver cannot be paired with an old reading across a long unknown tail");
        fight.Reset();
        Bar(1, .80);
        Bar(1, .65);
        Bar(1, .53);
        Clear(16);
        fight.Probe(t);
        fight.Hide(t += 200, false);
        Clear(1, locked: true);
        Clear(17);
        Check(!fight.Pending, "a short overlay must not erase a positive re-lock after the probe");
        fight.Reset();
        Bar(1, .13);
        Bar(1, .10);
        fight.Hide(t += 600, false);
        Clear(1);
        Check(fight.Pending && fight.ClearMs == 0, "a brief overlay loses no fight but supplies no clear time");
        fight.Missing(t += 1300, false, false, false);
        Check(!fight.Pending && !fight.Watching, "capture stalls invalidate a candidate");
        Bar(1, .05);
        for (int i = 0; i < 10; i++) fight.Read(t, new(1, .02), true, true, false, false);
        Clear(10);
        Check(!fight.Pending, "duplicate timestamps cannot supply another HP sample");
        fight.Reset();
        Bar(1, .06, true, false);
        Bar(1, .04, true, false);
        Clear(1, locked: true);
        Clear(16);
        Check(!fight.Pending, "a search-only star cannot provide lock evidence");
        fight.Reset();
        fight.ObservePhase(t += 200, new(2, .95));
        Bar(2, .93);
        fight.Reset(keepPhase: true);
        Bar(1, .10);
        Bar(1, .02);
        Clear(20);
        Check(fight.Multi && !fight.Pending, "a pre-lock multi-bar survives the S acquisition boundary");
        fight.Reset();
        Bar(1, .015);
        Bar(0, .013);
        for (int i = 0; i < 24; i++) Bar(0, null, false, false);
        Bar(0, .11);
        Clear(8);
        Clear(1, locked: true);
        Clear(9);
        Check(fight.Ready(t), "a long unknown tail, one bright flash and a late star still permit a fresh review");
        fight.Reset();
        Bar(0, .064);
        Bar(1, .009);
        Clear(8);
        Check(!fight.CanSearch, "S gives a lingering star time to fade before its first probe");
        var search = new LockSearch();
        search.Start();
        for (int i = 0; i < 3; i++)
        {
            Clear(i == 0 ? 1 : 5);
            Check(fight.CanSearch && search.Observe(t, false, false, false) == LockAction.Probe,
                "S uses the current fight review even after the search budget ended");
            fight.Probe(t);
        }
        Clear(5);
        Check(search.Observe(t, false, false, false) == LockAction.Leave && fight.Ready(t),
            "all three S probes completed on clear frames");
        fight.Reset();
        Check(!fight.Fought && !fight.Multi && !fight.Pending && !fight.Watching, "nothing crosses a station boundary");
    }
}
