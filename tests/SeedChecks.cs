using Apap.Plugins.Home;
using Apap.Core;
using Apap.Games.AzurPromilia;
using Apap.Games.AzurPromilia.Vision;
using System.Text.Json;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void SeedChecks(DateTimeOffset now)
    {
        var seedAlarm = new HomeAlarm();
        var cart = new SeedSelection();
        cart.Sent(100);
        Check(cart.Retry(650, true, false, true, false) == null && cart.Retry(1900, true, false, true, false) == "max",
            "allow the shop to settle before repeating a missed MAX");
        Check(cart.Retry(4000, true, true, true, false) == null && cart.Retry(4100, true, false, true, true) == null &&
            cart.Retry(4200, true, false, false, false) == null, "never retry ambiguous or payable selections");
        Check(cart.Retry(4400, false, true, false, false) == "offer" && cart.Retry(8000, true, false, true, false) == null,
            "a missed card and MAX share a bounded retry budget");
        var seeds = new HomeOptions(["seed"], true, false, [], [], [], [], ["seed"], new());
        var seedJob = new Job("home", Rescan: true, Home: seeds);
        seedAlarm.Schedule(0, new("seed", 1, now.AddMinutes(120), seedJob, false));
        Check(seedAlarm.DueGroup(now.AddMinutes(119), 0).Length == 0 &&
            seedAlarm.DueGroup(now.AddMinutes(120), 0) is [{ Rescan: false, Home: { Harvest: false, Seed: { Buy: true, Add: true } } }],
            "seed refill keeps daily purchase enabled but does not scan or harvest");
        seedAlarm.ApplyOptions(0, seeds with { Seed = new(Add: false) });
        Check(seedAlarm.Due == null, "purchase alone must not rearm refill visits");
    }
}
