using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Apap.Core;

public sealed record SiteObservation(string Id, string Kind, long FirstMs, long LastMs, int Views);
public sealed record ObservationPeriod(long Run, DateOnly Day, string Catalog, long ActiveMs, double FlightMeters,
    int Frames, bool Complete, SiteObservation[] Sites);

// Accumulated on the execution thread. Only a detached checkpoint reaches the journal queue.
public sealed partial class RunContext
{
    private readonly Dictionary<string, SiteObservation> _observations = [];
    private DateOnly? _observedDay;
    private long _activityMs, _saveAfter;
    private double _flightMeters;
    private int _views;
    private string _catalog = "";
    private Task _dayClosed = Task.CompletedTask;
    internal Task PendingDayClose => _dayClosed;

    public void ObserveMotion(DateTimeOffset at, long elapsedMs, double flightMeters)
    {
        var day = GameDay.Of(at);
        if (_observedDay != day)
        {
            if (_observedDay.HasValue)
            {
                long earlier = Math.Max(0, elapsedMs - (long)(at - GameDay.Start(day)).TotalMilliseconds);
                double distance = elapsedMs > 0 ? flightMeters * earlier / elapsedMs : 0;
                _activityMs += earlier;
                _flightMeters += distance;
                // Detach before clearing. Backpressure must not block the frame loop.
                _dayClosed = CloseDayAsync(_dayClosed, ObservationSnapshot(true)!);
                elapsedMs -= earlier;
                flightMeters -= distance;
            }
            _observedDay = day;
            _activityMs = _views = 0;
            _flightMeters = 0;
            _catalog = "";
            _observations.Clear();
            _saveAfter = NowMs + 10000;
        }
        _activityMs += elapsedMs;
        _flightMeters += flightMeters;
        if (NowMs >= _saveAfter)
        {
            Journal.SampleObservations(ObservationSnapshot(false)!);
            _saveAfter = NowMs + 10000;
        }
    }

    public void ObserveSites(DateTimeOffset at, string version, IReadOnlyList<(string Id, string Kind)> sites)
    {
        ObserveMotion(at, 0, 0);
        _catalog = version;
        _views++;
        long time = at.ToUnixTimeMilliseconds();
        foreach (var (id, kind) in sites)
        {
            if (_observations.TryGetValue(id, out var item))
                _observations[id] = item with { LastMs = time, Views = item.Views + 1 };
            else _observations[id] = new(id, kind, time, time, 1);
        }
    }

    internal ObservationPeriod? ObservationSnapshot(bool complete) => _observedDay is { } day
        ? new(Id, day, _catalog, _activityMs, _flightMeters, _views, complete, [.. _observations.Values]) : null;

    private async Task CloseDayAsync(Task previous, ObservationPeriod period)
    {
        await previous.ConfigureAwait(false);
        await Journal.CloseDayAsync(period).ConfigureAwait(false);
    }
}

public sealed partial class RunJournal
{
    internal ValueTask CloseDayAsync(ObservationPeriod period) =>
        EnqueueAsync(db => StoreObservations(db, null, period));

    internal void SampleObservations(ObservationPeriod period) =>
        Enqueue(db => StoreObservations(db, null, period), sample: true);

    private static void StoreObservations(SqliteConnection db, SqliteTransaction? transaction, ObservationPeriod period)
    {
        using var cmd = Query(db, """
            INSERT INTO archive_periods(run,day,catalog,active_ms,flight_m,frames,complete,sites)
            VALUES($0,$1,$2,$3,$4,$5,$6,$7)
            ON CONFLICT(run,day) DO UPDATE SET active_ms=excluded.active_ms,flight_m=excluded.flight_m,
                frames=excluded.frames,complete=excluded.complete,sites=excluded.sites,catalog=excluded.catalog
            """, period.Run, period.Day.DayNumber, period.Catalog, period.ActiveMs, period.FlightMeters,
                period.Frames, period.Complete, JsonSerializer.Serialize(period.Sites));
        cmd.Transaction = transaction;
        cmd.ExecuteNonQuery();
    }

    private static List<ObservationPeriod> ReadPeriods(SqliteConnection db, SqliteTransaction tx, string profile,
        string name, int first, int last, CancellationToken cancel)
    {
        using var cmd = Query(db, """
            SELECT p.run,p.day,p.catalog,p.active_ms,p.flight_m,p.frames,p.complete,p.sites
            FROM archive_periods p LEFT JOIN runs r ON p.run=r.id LEFT JOIN archive_runs a ON p.run=a.id
            WHERE p.day >= $0 AND p.day < $1 AND coalesce(r.profile,a.profile)=$2 AND coalesce(r.archive_name,a.archive_name)=$3
            """, first, last, profile, name);
        cmd.Transaction = tx;
        using var rows = cmd.ExecuteReader();
        var result = new List<ObservationPeriod>();
        while (rows.Read())
        {
            cancel.ThrowIfCancellationRequested();
            result.Add(new(rows.GetInt64(0), DateOnly.FromDayNumber(rows.GetInt32(1)), rows.GetString(2),
                rows.GetInt64(3), rows.GetDouble(4), rows.GetInt32(5), rows.GetBoolean(6),
                JsonSerializer.Deserialize<SiteObservation[]>(rows.GetString(7)) ?? []));
        }
        return result;
    }

    public string[] ObservedSites(string map, string catalog, DateOnly day)
    {
        using var db = Open();
        using var cmd = Query(db, """
            SELECT DISTINCT json_extract(site.value,'$.Id') FROM archive_periods p JOIN runs r ON r.id=p.run,
                json_each(p.sites) site
            WHERE p.day=$0 AND r.map_id=$1 AND p.catalog=$2 AND r.profile=$3
              AND r.archive_name=coalesce((SELECT name FROM archive_active WHERE profile=$3),'')
            """, day.DayNumber, map, catalog, Profile);
        using var rows = cmd.ExecuteReader();
        var ids = new List<string>();
        while (rows.Read()) ids.Add(rows.GetString(0));
        return [.. ids];
    }
}
