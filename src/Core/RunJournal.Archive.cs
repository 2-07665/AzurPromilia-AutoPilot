using Microsoft.Data.Sqlite;

namespace Apap.Core;

public sealed record ArchiveAttempt(long Id, DateTimeOffset Started, string Plugin, string Label, string Map,
    string Route, string Version, string Status, long Duration, int Goal, int Total, long Batch, int Slot,
    int Round, int Retry, bool Retained);
public sealed record ArchiveData(string Name, string[] Names, List<ArchiveAttempt> Runs,
    List<DiscoveryMeasurement> Finds, HashSet<long> Missed)
{
    public List<ObservationPeriod> Periods { get; init; } = [];
    public List<ActivityRecord> Activities { get; } = [];
    public List<CompletionRow> Completions { get; } = [];
    public List<UnassignedEvent> EarlierEvents { get; } = [];
}

public sealed partial class RunJournal
{
    // Live rows are the source of truth until retention moves them. No background copy or cursor to reconcile.
    private const string AttemptColumns = "id,started,plugin,label,map_id,route_id,timing_key,status,duration,goal,total,batch,slot,iteration,retry,profile,archive_name,archive_version";

    private static void InitializeArchive(SqliteConnection db)
    {
        InitializeActivities(db);
        Execute(db, $"""
            CREATE TABLE IF NOT EXISTS archive_periods(
                run INTEGER NOT NULL,day INTEGER NOT NULL,catalog TEXT NOT NULL,active_ms INTEGER NOT NULL,
                flight_m REAL NOT NULL,frames INTEGER NOT NULL,complete INTEGER NOT NULL,sites TEXT NOT NULL,
                PRIMARY KEY(day,run));
            CREATE TABLE IF NOT EXISTS archive_active(profile TEXT PRIMARY KEY,name TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS archive_names(profile TEXT NOT NULL,name TEXT NOT NULL,PRIMARY KEY(profile,name));
            CREATE TABLE IF NOT EXISTS archive_runs AS SELECT {AttemptColumns} FROM runs WHERE 0;
            CREATE UNIQUE INDEX IF NOT EXISTS archive_run_id ON archive_runs(id);
            CREATE TABLE IF NOT EXISTS archive_owners(
                id INTEGER PRIMARY KEY REFERENCES discoveries(id) ON DELETE CASCADE,
                profile TEXT, name TEXT, missed INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS archive_finds(
                id INTEGER PRIMARY KEY, time INTEGER, kind TEXT, x REAL, y REAL, map TEXT, origin TEXT, note TEXT,
                quality INTEGER, proof TEXT, review TEXT, plugin TEXT, profile TEXT, name TEXT, missed INTEGER);
            CREATE INDEX IF NOT EXISTS archive_find_date ON archive_finds(profile,name,time);
            """);
    }

    private static void RetainArchive(SqliteConnection db, SqliteTransaction tx, string plugin, bool purge)
    {
        using var move = Query(db, purge ? """
            DELETE FROM archive_periods WHERE run IN expired_runs OR run IN (SELECT id FROM archive_runs WHERE plugin=$0);
            DELETE FROM archive_finds WHERE plugin=$0;
            DELETE FROM archive_runs WHERE plugin=$0;
            """ : $"""
            INSERT INTO archive_runs({AttemptColumns}) SELECT {AttemptColumns} FROM runs WHERE id IN expired_runs;
            INSERT INTO archive_finds(time,kind,x,y,map,origin,note,quality,proof,review,plugin,profile,name,missed)
            SELECT d.time,d.kind,d.x,d.y,d.map,d.origin,d.note,coalesce(q.rank,0),
                CASE WHEN json_valid(p.proof) THEN json_remove(p.proof,'$.SceneImage') END,
                v.state,$0,r.profile,r.archive_name,coalesce(o.missed,0)
            FROM discoveries d JOIN runs r ON r.id=CAST(substr(d.origin,length($0)+2) AS INTEGER)
            LEFT JOIN discovery_quality q ON q.id=d.id LEFT JOIN discovery_proof p ON p.id=d.id
            LEFT JOIN discovery_review v ON v.id=d.id LEFT JOIN archive_owners o ON o.id=d.id
            LEFT JOIN discovery_matches m ON m.hint=d.id LEFT JOIN discovery_review a ON a.id=m.anchor
            WHERE d.id IN expired_discoveries AND (m.hint IS NULL OR v.id IS NOT NULL OR a.state='falsePositive')
            ORDER BY d.id;
            """, plugin);
        move.Transaction = tx;
        move.ExecuteNonQuery();
    }

    private void AssignArchive(SqliteConnection db, SqliteTransaction tx, long id)
    {
        using var owner = Query(db, """
            INSERT INTO archive_owners(id,profile,name)
            VALUES ($0,$1,coalesce((SELECT name FROM archive_active WHERE profile=$1),''))
            """, id, Profile);
        owner.Transaction = tx;
        owner.ExecuteNonQuery();
    }

    public void SelectArchive(string name)
    {
        if (name.Length > 32 || name.Any(char.IsControl)) throw new DataError("error.json");
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var command = Query(db, """
            INSERT OR IGNORE INTO archive_names(profile,name) VALUES($0,$1);
            INSERT OR REPLACE INTO archive_active(profile,name) VALUES($0,$1);
            """, Profile, name.Trim());
        command.Transaction = tx;
        command.ExecuteNonQuery();
        tx.Commit();
    }

    // A missed encounter is an archive annotation. It must not release a held line or hide a live marker.
    public void AnnotateArchive(long id, string source, long time, bool assign, bool missed)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var change = Query(db, id < 0 ? """
            UPDATE archive_finds SET missed=$3 WHERE id=-$0 AND origin=$1 AND time=$2 AND profile=$4
                AND name=coalesce((SELECT name FROM archive_active WHERE profile=$4),'') AND NOT $5
            """ : """
            INSERT INTO archive_owners(id,profile,name,missed)
            SELECT d.id,coalesce(r.profile,$4),coalesce(r.archive_name,(SELECT name FROM archive_active WHERE profile=$4),''),$3
            FROM discoveries d LEFT JOIN runs r ON r.id=CAST(substr(d.origin,instr(d.origin,':')+1) AS INTEGER)
                AND instr(d.origin,':')>0 AND substr(d.origin,instr(d.origin,':')+1)=CAST(r.id AS TEXT)
                AND (r.map_id=d.map OR r.map_id='')
            LEFT JOIN archive_owners o ON o.id=d.id
            WHERE d.id=$0 AND d.origin=$1 AND d.time=$2 AND
              (($5 AND r.id IS NULL AND o.id IS NULL) OR (NOT $5 AND coalesce(r.profile,o.profile)=$4 AND
                coalesce(r.archive_name,o.name)=coalesce((SELECT name FROM archive_active WHERE profile=$4),'')))
            ON CONFLICT(id) DO UPDATE SET missed=excluded.missed
            """, id, source, time, missed, Profile, assign);
        change.Transaction = tx;
        if (change.ExecuteNonQuery() != 1) throw new DataError("storage.stale");
        tx.Commit();
    }

    public ArchiveData ReadArchive(bool unassigned, DateTimeOffset from, DateTimeOffset until, CancellationToken cancel)
    {
        string profile = Profile;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        SqliteCommand Read(string sql, params object?[] args)
        {
            var cmd = Query(db, sql, args);
            cmd.Transaction = tx;
            return cmd;
        }
        using var active = Read("SELECT name FROM archive_active WHERE profile=$0", profile);
        string name = (string?)active.ExecuteScalar() ?? "";
        var names = new SortedSet<string>(StringComparer.Ordinal) { "", name };
        var runs = new List<ArchiveAttempt>();
        using (var labels = Read("SELECT name FROM archive_names WHERE profile=$0", profile))
        using (var row = labels.ExecuteReader())
            while (row.Read()) names.Add(row.GetString(0));
        using (var attempts = Read($"""
            SELECT {AttemptColumns},0 FROM runs WHERE profile=$0 AND archive_name=$1 AND NOT $2
            UNION ALL SELECT {AttemptColumns},1 FROM archive_runs WHERE profile=$0 AND archive_name=$1 AND NOT $2
            """, profile, name, unassigned))
        using (var row = attempts.ExecuteReader())
        while (row.Read())
        {
            cancel.ThrowIfCancellationRequested();
            long id = row.GetInt64(0);
            string plugin = row.GetString(2);
            // Keep the attempts together until the first start determines the game day.
            runs.Add(new(id, Local(row.GetInt64(1)), plugin, row.GetString(3), row.GetString(4), row.GetString(5),
                row.GetString(17), row.GetString(7), row.GetInt64(8), row.GetInt32(9), row.GetInt32(10),
                row.GetInt64(11), row.GetInt32(12), row.GetInt32(13), row.GetInt32(14), row.GetBoolean(18)));
        }
        var missed = new HashSet<long>();
        var finds = new List<DiscoveryMeasurement>();
        long start = from.ToUnixTimeMilliseconds(), end = until.ToUnixTimeMilliseconds();
        foreach (var sample in ReadMeasurements(db, tx, null, null, start, end, profile, name, unassigned, missed))
        {
            cancel.ThrowIfCancellationRequested();
            finds.Add(sample);
        }
        if (!unassigned)
        {
            // Live SQLite IDs can be reused after deletion. A separate negative ID space keeps retained facts distinct.
            using var retained = Read("""
                SELECT id,time,kind,x,y,map,origin,note,quality,proof,review,plugin,missed FROM archive_finds
                WHERE profile=$0 AND name=$1 AND time>=$2 AND time<$3 ORDER BY id
                """, profile, name, start, end);
            using var row = retained.ExecuteReader();
            while (row.Read())
            {
                cancel.ThrowIfCancellationRequested();
                var d = new Discovery(-row.GetInt64(0), Local(row.GetInt64(1)), row.GetString(2),
                    new(row.GetDouble(3), row.GetDouble(4)), row.GetString(5), row.GetString(6), row.GetString(7),
                    row.IsDBNull(10) ? null : row.GetString(10), row.GetString(11));
                if (row.GetBoolean(12)) missed.Add(d.Id);
                finds.Add(new(d, row.GetInt32(8), row.IsDBNull(9) ? null : DiscoveryProof.Decode(row.GetString(9))));
            }
        }
        int first = from == DateTimeOffset.MinValue ? 0 : GameDay.Of(from).DayNumber;
        int last = until == DateTimeOffset.MaxValue ? int.MaxValue : GameDay.Of(until).DayNumber;
        var data = new ArchiveData(name, [.. names], runs, finds, missed)
        {
            Periods = unassigned ? [] : ReadPeriods(db, tx, profile, name, first, last, cancel)
        };
        ReadActivities(db, tx, data, profile, start, end, unassigned, cancel);
        return data;
    }
}
