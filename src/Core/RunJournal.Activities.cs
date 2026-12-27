using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Apap.Core;

public sealed record ActivityRecord(long Run, int Sequence, string Line, string Label, string Version,
    DateTimeOffset Started, DateTimeOffset Ended, long ActiveMs, string Result, WorldPoint? Position = null,
    int Layer = 0, string? Subject = null, string? Mode = null, bool Searched = false, string? Evidence = null,
    long CooldownMs = 0);
public sealed record CompletionRow(long Run, string Subject, long At);
public sealed record UnassignedEvent(string Scope, string Line, DateTimeOffset Time, WorldPoint? Position);

public sealed partial class RunContext
{
    private int _activityNumber;
    public int NextActivity() => ++_activityNumber;
}

public sealed partial class RunJournal
{
    private static void InitializeActivities(SqliteConnection db)
    {
        Execute(db, """
            CREATE TABLE IF NOT EXISTS run_activities(
                run INTEGER NOT NULL REFERENCES runs(id) ON DELETE CASCADE,
                seq INTEGER NOT NULL,at_ms INTEGER NOT NULL,payload TEXT NOT NULL,PRIMARY KEY(run,seq));
            CREATE INDEX IF NOT EXISTS activity_time ON run_activities(at_ms);
            """);
        using var check = Query(db, "SELECT count(*) FROM pragma_table_info('line_events') WHERE name='run'");
        if ((long)check.ExecuteScalar()! == 0)
            Execute(db, "ALTER TABLE line_events ADD COLUMN run INTEGER");
    }

    // A live checkpoint and its final result share one stable key, including when a task is resumed.
    public void SaveActivity(ActivityRecord item) => Enqueue(db => Execute(db, """
        INSERT INTO run_activities(run,seq,at_ms,payload) VALUES($0,$1,$2,$3)
        ON CONFLICT(run,seq) DO UPDATE SET at_ms=excluded.at_ms,payload=excluded.payload
        """, item.Run, item.Sequence, item.Ended.ToUnixTimeMilliseconds(), JsonSerializer.Serialize(item, JsonFile.Options)));

    private static void ReadActivities(SqliteConnection db, SqliteTransaction tx, ArchiveData data,
        string profile, long from, long until, bool unassigned, CancellationToken cancel)
    {
        if (unassigned)
        {
            using var old = Query(db, """
                SELECT scope,line,time,x,y FROM line_events WHERE kind=$0 AND run IS NULL AND time>=$1 AND time<$2
                ORDER BY time DESC
                """, Cleared, from, until);
            old.Transaction = tx;
            using var rows = old.ExecuteReader();
            while (rows.Read())
            {
                cancel.ThrowIfCancellationRequested();
                data.EarlierEvents.Add(new(rows.GetString(0), rows.GetString(1), Local(rows.GetInt64(2)),
                    rows.IsDBNull(3) || rows.IsDBNull(4) ? null : new(rows.GetDouble(3), rows.GetDouble(4))));
            }
            return;
        }
        using var command = Query(db, """
            SELECT a.payload FROM run_activities a JOIN runs r ON r.id=a.run
            WHERE r.profile=$0 AND r.archive_name=$1 AND a.at_ms>=$2 AND a.at_ms<$3;
            SELECT c.run,c.subject,c.at_ms FROM completions c JOIN runs r ON r.id=c.run
            WHERE r.profile=$0 AND r.archive_name=$1 AND c.at_ms>=$2 AND c.at_ms<$3;
            """, profile, data.Name, from, until);
        command.Transaction = tx;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            cancel.ThrowIfCancellationRequested();
            if (JsonSerializer.Deserialize<ActivityRecord>(reader.GetString(0), JsonFile.Options) is { } item)
                data.Activities.Add(item);
        }
        if (!reader.NextResult()) return;
        while (reader.Read())
        {
            cancel.ThrowIfCancellationRequested();
            if (ProgressKeys.Read(profile, reader.GetString(1)) is { } subject)
                data.Completions.Add(new(reader.GetInt64(0), subject, reader.GetInt64(2)));
        }
    }
}
