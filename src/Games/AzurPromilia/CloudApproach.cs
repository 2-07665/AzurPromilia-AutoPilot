using Apap.Core;

namespace Apap.Games.AzurPromilia;

internal static class CloudApproach
{
    // The caller has already checked Route.CanContinueMoving and outstanding actions.
    internal static WorldPoint? Next(Route route, int index)
    {
        if (route.Purpose != RoutePurpose.Patrol || index < 1 || index >= route.Points.Length - 1) return null;
        var here = route.Points[index];
        var next = route.Points[index + 1];
        static bool Plain(Waypoint p) => p.Kind == WaypointKind.Pass && p.Teleport == null &&
            p.HoldTarget == null && p.AltitudeSeconds == 0 && p.Vertical == null && p.Actions == null && p.Station == null;
        return Plain(here) && Plain(next) && here.Travel == next.Travel && here.Layer == next.Layer ? next.Position : null;
    }

    internal static double Correct(WorldPoint p, WorldPoint aim, double heading, double lead) =>
        CloudMotion.SteeringOffset(p, aim, heading, lead);

    internal static double Deadzone(double original, double speed, double lead, double distance, double radius)
    {
        double remaining = distance - radius;
        if (lead <= 0 || speed <= 0 || remaining <= lead || original <= 3) return original;
        // Keep at least half the normal tolerance. Fade out inside the last two leads.
        double weight = Math.Min(1, speed / 10) * Math.Min(1, lead / 2) * Math.Min(1, (remaining - lead) / lead);
        return original - Math.Min(original * .5, original - 3) * weight;
    }

    internal static bool SprintSafe(double distance, double room, double lead) =>
        distance >= room + Math.Max(0, lead);

    // An active mount/flight pulse is never renewed in the precision band. Only release
    // its tail if the forecast reaches the circle and the saved time fits the trim budget.
    internal static bool ReleaseTail(double distance, double radius, double lead, double speed, long leftMs) =>
        speed > 0 && leftMs is > 0 and <= 200 && distance > radius && distance - radius <= lead &&
        speed * leftMs / 1000 <= Math.Min(lead, distance * .2);

    internal static int TurnCommand(double yaw, double tolerance, bool nearGoal, double distance,
        double radius, double pixelsPerDegree, bool bend = false) =>
        bend || Math.Abs(yaw) > tolerance && !(nearGoal && Geometry.InCorridor(distance, yaw, radius))
            ? Geometry.TurnPixels(yaw, pixelsPerDegree) : 0;

    internal static double Bend(WorldPoint p, WorldPoint goal, WorldPoint next, double radius, double lead, double correction) =>
        Bend(p, goal, next, radius, lead, correction, 0);

    internal static double Bend(WorldPoint p, WorldPoint goal, WorldPoint next, double radius, double lead, double correction, double speed)
    {
        double distance = p.DistanceTo(goal);
        double remaining = distance - radius;
        if (lead <= 0 || remaining <= 0) return 0;
        // Allow up to 100 ms more preview at speed, never more than one extra lead.
        double window = 2 * lead + Math.Clamp(speed * .1, 0, lead);
        if (remaining >= window || next.DistanceTo(goal) < lead) return 0;
        double turn = Geometry.Turn(Geometry.Bearing(p, goal), Geometry.Bearing(goal, next));
        if (turn == 0 || Math.Abs(turn) >= 32) return 0;
        double preview = Math.Clamp(correction + turn * lead / (distance + lead), -4, 4);
        if (!Geometry.InCorridor(distance, preview, radius)) return 0;
        double weight = Smooth((window - remaining) / (window - lead)) * Smooth((32 - Math.Abs(turn)) / 5);
        double offset = correction + (preview - correction) * weight;
        return Geometry.InCorridor(distance, offset, radius) ? offset : 0;

        static double Smooth(double t) => t >= 1 ? 1 : t * t * (3 - 2 * t);
    }
}
