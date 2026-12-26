using Apap.Core;
using Apap.Games.AzurPromilia;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void CheckCloudApproach()
    {
        var stream = new CloudDecisions();
        var model = new CloudMotion();
        for (int i = 0; i < 12; i++)
        {
            stream.Position(100 * i, .8, 2, model);
            model.Observe(new(i, 0), 100 * i, 1, 144, 90);
        }
        Check(model.Weight > 0, "stable flight qualified before turn");
        stream.Pivot(1110, 90);
        model.Freeze(1100, turning: true);
        Check(model.DirectionTrust == 0 && model.SpeedTrust > 0 && stream.Strength == 0,
            "turn drops the axis, not the learned speed");
        for (int i = 0; i < 5; i++)
        {
            long at = 1600 + 100 * i;
            double pose = stream.Position(at, .8, 2, model);
            double lead = model.Observe(new(11, -i), at, 1, 144, 0);
            stream.Applied(at, pose * model.Weight);
            if (i < 4) Check(lead == 0, "new heading requires an independent forecast check");
        }
        Check(stream.Strength > 0 && model.Heading == 0, "validated northward motion resumes without eastward carry");
        Close(stream.Position(2100, .3, 2, model), .5, "weak accepted fix bounds displacement");
        Close(stream.Position(2200, .8, 2, model), .75, "position authority returns gradually");
        stream.Position(2300, .8, 0, model);
        Check(model.SpeedTrust == 0 && stream.Strength == 0, "landing cannot reuse flight velocity");
        var pass = new Waypoint(10, 0, WaypointKind.Pass);
        var next = new Waypoint(20, 5, WaypointKind.Pass);
        var route = new Route("bend", "bend", "", "", 1, [new(0, 0), pass, next]);
        Check(route.CanContinueMoving(1) && CloudApproach.Next(route, 1) == next.Position, "adjacent gentle passes expose next segment");
        foreach (var blocked in new[] { next with { Kind = WaypointKind.Stop }, next with { Teleport = new WorldPoint(0, 0) },
            next with { AltitudeSeconds = 1 }, next with { Layer = 1 } })
            Check(CloudApproach.Next(route with { Points = [new(0, 0), pass, blocked] }, 1) == null, "no preview across discontinuity");
        var origin = new WorldPoint(0, 0);
        Close(CloudApproach.Correct(origin, new(0, -20), 90, 1), -2.862405226, "projected bearing wraps across north");
        Close(CloudApproach.Correct(origin, pass.Position, 90, 2), 0, "aligned motion needs no correction");
        Close(CloudApproach.Correct(origin, new(5, 0), 80, 2), 4, "left drift bounded");
        Close(CloudApproach.Correct(origin, new(5, 0), 100, 2), -4, "right drift bounded");
        Close(CloudApproach.Correct(origin, new(4, 0), 100, 2), 0, "near point cannot reverse steering");

        Close(CloudApproach.Deadzone(12, 10, 0, 20, 3), 12, "no prediction retains original tolerance");
        Close(CloudApproach.Deadzone(6, 10, 2, 5, 3), 6, "no tightening within one lead of arrival");
        double cruise = CloudApproach.Deadzone(12, 8, 1, 20, 3);
        Check(cruise < 12 && cruise > CloudApproach.Deadzone(12, 10, 1, 20, 3) &&
            cruise > CloudApproach.Deadzone(12, 8, 2, 20, 3), "speed and lead tighten steering independently");
        Check(CloudApproach.Deadzone(6, 30, 2, 20, 3) >= 3, "precise steering retains noise tolerance");
        Check(CloudApproach.SprintSafe(15, 15, 0) && !CloudApproach.SprintSafe(16, 15, 2) &&
            CloudApproach.SprintSafe(17, 15, 2), "sprint reserves predicted travel in addition to room");
        Check(CloudApproach.TurnCommand(15, 6, true, 5, 3, 3) == 0 &&
            CloudApproach.TurnCommand(19, 6, true, 5, 3, 3) == 57,
            "correction leaving inner corridor introduces a real turn");
        Check(CloudApproach.TurnCommand(8, 12, false, 20, 3, 3) == 0 &&
            CloudApproach.TurnCommand(8, 6, false, 20, 3, 3) == 24,
            "narrowing alone can require clearance");
        Check(CloudApproach.TurnCommand(19, 6, true, 5, 3, 3) != 0 &&
            CloudApproach.TurnCommand(19 - 4, 6, true, 5, 3, 3) == 0,
            "correction can suppress a baseline turn and leave the current bearing active");
        Check(CloudMotion.Brake(3.5, 3, 1.5, 0) && !CloudApproach.ReleaseTail(3.5, 3, 1.5, 10, 300),
            "immediate brake does not require a short lease tail");
        Check(!CloudMotion.Brake(4, 3, 1.5, 0) && CloudApproach.ReleaseTail(4, 3, 1.5, 10, 80),
            "a short lease tail can be released outside the immediate brake band");
        Check(!CloudApproach.ReleaseTail(4, 3, 1.5, 10, 81) && !CloudApproach.ReleaseTail(4, 3, .9, 10, 60) &&
            !CloudApproach.ReleaseTail(4, 3, 1.5, 10, 0) && !CloudApproach.ReleaseTail(4, 3, 1.5, 3, 201),
            "release requires active lease, adequate forecast and bounded time and distance");

        var braking = new CloudBraking();
        foreach (int age in new[] { 0, 100 })
        {
            braking.Begin(origin, 0, 90, 10, 200, 1, age);
            braking.Observe(new(3 + age * .01, 0), 400 + age, 1);
            braking.Observe(new(3 + age * .01, 0), 600 + age, 1);
        }
        Close(braking.Extra(1, 10), 1, "capture age before key release is not coasting");

        double Bend(double distance, double radius, double y) => CloudApproach.Bend(new(10 - distance, 0), pass.Position, new(20, y), radius, 1, 0);
        Close(Bend(4, 3, 5), 4, "right bend limited to four degrees");
        Close(Bend(4, 3, -5), -4, "left bend mirrors right");
        Close(Bend(7, 3, 5), 0, "distant bend does not affect steering");
        Close(Bend(4, 3, 10), 0, "sharp corner is not smoothed");
        Close(Bend(2, .1, 5), 0, "candidate missing inner corridor rejected");
        Check(Bend(4.5, 3, 5) is > 0 and < 4 && Bend(4.99, 3, 5) < .01, "preview fades at outer boundary");
        Check(Bend(4, 3, 6) is > 0 and < 4, "preview fades before sharp corner cutoff");
        double AtSpeed(double speed) => CloudApproach.Bend(new(4.5, 0), pass.Position, next.Position, 3, 1, 0, speed);
        Check(AtSpeed(5) == 0 && AtSpeed(8) > 0 && AtSpeed(10) > AtSpeed(8), "faster travel opens preview gradually");
        Close(CloudApproach.Bend(new(6, 0), pass.Position, new(10.5, .1), 3, 1, 0), 0, "preview cannot skip short segment");
    }
}
