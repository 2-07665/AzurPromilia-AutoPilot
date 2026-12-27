using Apap.Core;

namespace Apap.Games.AzurPromilia;

// Same horizontal sweep as the measured track in map/track.ts. A switch expands
// its own circle, never the whole leg. Keep only unvisited sites in the grid.
public sealed class SiteCoverage
{
    public const int WalkingMeters = 35;
    private readonly double _units;
    private readonly double _cell;
    private readonly Dictionary<(int X, int Y), List<KiboSite>> _remaining = [];
    private readonly HashSet<string> _visited = [];
    private long _run;
    private WorldPoint _last;
    private int _radius;
    public IReadOnlySet<string> Visited => _visited;

    public SiteCoverage(KiboMap map, AtlasInfo atlas)
    {
        _units = atlas.UnitsPerMeter;
        _cell = 90 * _units;
        foreach (var site in map.Sites)
        {
            if (site.Kind is not ("special" or "egg")) continue;
            var key = (Cell(site.X), Cell(site.Y));
            if (!_remaining.TryGetValue(key, out var list)) _remaining[key] = list = [];
            list.Add(site);
        }
    }

    private int Cell(double x) => (int)Math.Floor(x / _cell);

    // A separate, unconsumed index is used by the scanner. A scan covers only the current
    // minimap view, never the corridor between two fixes or an inferred pulse radius.
    internal void Observe(WorldPoint position, double scale, List<(string Id, string Kind)> visible)
    {
        visible.Clear();
        double outer = Math.Min(60 * _units, PatrolMark.ClipRadius * scale);
        double inner = 10 * scale; // player arrow in the normalised minimap
        for (int x = Cell(position.X - outer); x <= Cell(position.X + outer); x++)
        for (int y = Cell(position.Y - outer); y <= Cell(position.Y + outer); y++)
        {
            if (!_remaining.TryGetValue((x, y), out var sites)) continue;
            foreach (var site in sites)
            {
                double distance = position.DistanceTo(new(site.X, site.Y));
                if (distance >= inner && distance < outer) visible.Add((site.Id, site.Kind));
            }
        }
    }

    public void Add(long run, string plugin, TrackPoint point)
    {
        int radius = plugin switch
        {
            "farm" or "farm_shiny" when point.ScanMeters == WalkingMeters => WalkingMeters,
            "patrol" or "farm" or "farm_shiny" => 78,
            "explore" when point.ScanMeters is 60 or 90 => point.ScanMeters,
            _ => 0
        };
        if (radius == 0) return;
        WorldPoint end = new(point.X, point.Y);
        var start = _run == run && radius == _radius && end.DistanceTo(_last) <= 30 ? _last : end;
        (_run, _last, _radius) = (run, end, radius);
        double band = radius * _units;
        double reach = point.Pulse && radius != WalkingMeters ? Math.Max(85 * _units, band) : band;
        int right = Cell(Math.Max(start.X, end.X) + reach), bottom = Cell(Math.Max(start.Y, end.Y) + reach);
        for (int x = Cell(Math.Min(start.X, end.X) - reach); x <= right; x++)
        for (int y = Cell(Math.Min(start.Y, end.Y) - reach); y <= bottom; y++)
        {
            if (!_remaining.TryGetValue((x, y), out var sites)) continue;
            for (int i = sites.Count - 1; i >= 0; i--)
            {
                WorldPoint at = new(sites[i].X, sites[i].Y);
                if (Geometry.Distance(at, start, end) > band && (!point.Pulse || at.DistanceTo(end) > reach)) continue;
                _visited.Add(sites[i].Id);
                sites.RemoveAt(i);
            }
        }
    }
}
