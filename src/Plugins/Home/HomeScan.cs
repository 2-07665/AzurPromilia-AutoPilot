using Apap.Core;
using Apap.Games.AzurPromilia;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Plugins.Home;

public sealed partial class HomeBuildings
{
    internal static string? Bottom(Scene scene) => scene.Hits.Keys.FirstOrDefault(k => k.StartsWith("buildingBottom.", StringComparison.Ordinal));

    internal bool Scan(GameSession game, Scene scene, RunContext run, HomeSchedule schedule)
    {
        if (!NewScanFrame(scene.FrameId)) return false;
        var hits = scene.Hits;
        var center = hits["buildingList"].Center;
        run.Status("home.scanning");
        if (_anchor == null && !hits.ContainsKey("buildingTop"))
        {
            game.Act(run, scene, new(InputKind.Scroll, From: center, Value: 2400), 1100);
            return false;
        }
        var row = _anchor != null && hits.ContainsKey(_anchor) ? _anchor :
            hits.Keys.FirstOrDefault(k => k.StartsWith("row.", StringComparison.Ordinal));
        if (row != null) ObservePosition(row, hits[row].Center.Y, Math.Max(2, hits["buildingList"].Height / 100));
        foreach (var key in hits.Keys) Add(key, _scrolls);
        if (ObserveRows(Bottom(scene), game.BuildingRowMoved || hits.ContainsKey("shortRow")))
        {
            if (!Complete) return true;
            schedule.Index = Save(schedule.Index, DateTimeOffset.UtcNow);
            run.Stage("home.inventory", string.Join(", ", _positions.OrderBy(p => p.Key.Number)
                .Select(p => $"{p.Key.Kind} NO.{p.Key.Number}@{p.Value}" + (_covered.ContainsKey(p.Key.Number) ? " (history)" : ""))));
            return true;
        }
        if (row == null) return false;
        game.Act(run, scene, new(InputKind.Scroll, From: center, Value: -240), 850);
        return false;
    }
}
