using Apap.Games.AzurPromilia;
using Apap.Games.AzurPromilia.Farm;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void FarmRecordingChecks()
    {
        var atlas = new AtlasInfo(Width: 2000, Height: 2000, MetersPerPixel: 1);
        var tape = new FarmRecording(atlas, [
            new("tp1", "tp", "", "camp", 300, 300, 1, true, null, [], Landing: new(310,300)),
            new("tp2", "boss", "", "cliff", 520, 500, 1, true, null, [], Landing: new(500,500))]);
        tape.Cue(1, FarmCue.Lock);
        tape.Position(100, new(310, 300), false);
        tape.Position(900, new(317, 300), false, 0);
        tape.Cue(930, FarmCue.Lock);
        tape.Position(1400, new(317, 308), false, 187);
        tape.Cue(1600, FarmCue.Lock);
        tape.Cue(2100, FarmCue.Formation);
        tape.Position(2900, new(326, 291), false);
        tape.Position(3100, new(318, 300), false, 92);
        tape.Position(4200, new(328, 300), false);
        tape.Cue(4300, FarmCue.Lock);
        tape.Cue(5200, FarmCue.Formation);
        tape.Cue(5600, FarmCue.Map);
        tape.Cue(6200, FarmCue.Map);
        tape.Position(8800, new(500, 500), false);
        foreach (var tap in new[] { 8900, 9150, 9350 }) tape.Cue(tap, FarmCue.Jump);
        tape.Position(9800, new(500, 500), true);
        tape.Position(10000, new(500, 500), true);
        tape.Cue(10800, FarmCue.Jump, false);
        tape.Position(11000, new(505, 500), false);
        tape.Position(11200, new(507, 500), true);
        tape.Position(11400, new(509, 500), true);
        tape.Cue(11440, FarmCue.Dismount);
        tape.Position(11600, new(510, 500), false, 358);
        tape.Position(11800, new(510, 500), false);
        tape.Cue(11850, FarmCue.Lock);
        var lines = tape.Convert("A", 900);
        Check(tape.Stats is { Stations: 3, Confirmed: 2, Relocks: 1, Missed: 1, Flights: 1 },
            "only a confirmed team page ends an encounter, missing fixes never make a station");
        Check(lines.Length == 2 && lines[0].Points[0].X == 310 && lines[1].Points[0].BossName == "cliff" &&
            lines[1].Points[0].Teleport?.X == 520, "recorded teleports retain the pin and the distinct landing");
        Check(lines[0].Points.Length == 3 && lines[0].Points.Skip(1).All(p =>
            p.Y == 300 && p.Station is { Combat: "s", Search: "rotate" }),
            "combat displacement and formation fade do not add detours");
        Check(lines[0].Points[1].Station?.LockYawDeg == 0 && lines[0].Points[2].Station?.LockYawDeg == null,
            "north is recorded before the first lock, ignoring later relocks and stale bearings");
        Check(lines[1].Points[^1].Station?.LockYawDeg == 358 && Geometry.Turn(2, 358) == -4,
            "merged landings retain the last reliable bearing and take the short turn across north");
        var steps = lines[1].Points.SelectMany((_, i) => MixedRoute.Steps(lines[1], i)).ToArray();
        Check(steps.Count(s => s.Kind == "takeoff") == 1 && steps.Count(s => s.Kind == "dismount") == 1 &&
            steps[^1].Kind == "s" && lines[1].Points[^1].Travel == Travel.Air,
            "a transient flight HUD loss does not land early or split the final encounter");
        Close(steps.Single(s => s.Kind == "ascend").Seconds!.Value, 1, "only post-takeoff time adds height");
    }
}
