using Microsoft.Data.Sqlite;

namespace Apap.Core;

public sealed record DiscoveryMeasurement(Discovery Item, int Quality, DiscoveryProof? Proof)
{
    public long? ContinuationAnchor { get; init; }
    public WorldPoint? ContinuationStart { get; init; }
    public long? SeparateFrom { get; init; }
}
public sealed record DiscoveryContext(Discovery Item, long? RunId, string RouteName, string? Track,
    string[]? Aliases = null);

public sealed partial class RunJournal
{
    private long _revision;
    public long DiscoveryRevision => Volatile.Read(ref _revision);

    public Dictionary<long, string> BatchMaps(long batch, string plugin)
    {
        using var db = Open();
        using var cmd = Query(db, "SELECT id,map_id FROM runs WHERE batch=$0 AND plugin=$1 AND status<>'task.running'", batch, plugin);
        using var rows = cmd.ExecuteReader();
        var maps = new Dictionary<long, string>();
        while (rows.Read()) maps.Add(rows.GetInt64(0), rows.GetString(1));
        return maps;
    }

    // Preserve both original observations. Reviewing the hint or rejecting its
    // anchor makes the hint visible again. Removing either run cascades the link.
    public async Task<(int Linked, int Separated)> MatchDiscoveriesAsync(IReadOnlyDictionary<long, long> matches,
        IReadOnlyList<DiscoveryMeasurement> refinements, CancellationToken cancel,
        IReadOnlyDictionary<long, long>? continuations = null, IReadOnlySet<long>? separated = null,
        IReadOnlyDictionary<long, DiscoveryMeasurement>? resolvedPending = null)
    {
        if (matches.Count == 0 && refinements.Count == 0 && continuations is not { Count: > 0 } &&
            separated is not { Count: > 0 } && resolvedPending is not { Count: > 0 })
            return (0, 0);
        int linked = 0, split = 0;
        await EnqueueAsync(db =>
        {
            using var tx = db.BeginTransaction();
            var unavailable = new HashSet<long>();
            var notify = new List<Discovery>();
            foreach (var fix in refinements)
            {
                if (cancel.IsCancellationRequested) return;
                var d = fix.Item;
                using var update = Query(db, """
                    UPDATE discoveries SET kind=$0,x=$1,y=$2,note=$3 WHERE id=$4 AND map=$5 AND origin=$6
                    AND NOT EXISTS (SELECT 1 FROM discovery_review WHERE id=$4)
                    AND EXISTS (SELECT 1 FROM discovery_proof WHERE id=$4 AND track=$7)
                    AND EXISTS (SELECT 1 FROM discovery_quality WHERE id=$4 AND rank<$8)
                    """, d.Kind, d.Position.X, d.Position.Y, d.Detail, d.Id, d.MapId, d.Source, fix.Proof!.Track, fix.Quality);
                update.Transaction = tx;
                if (update.ExecuteNonQuery() != 1) { unavailable.Add(d.Id); continue; }
                using var proof = Query(db, """
                    UPDATE discovery_quality SET rank=$1 WHERE id=$0;
                    UPDATE discovery_proof SET proof=$2 WHERE id=$0;
                    """, d.Id, fix.Quality, System.Text.Json.JsonSerializer.Serialize(fix.Proof));
                proof.Transaction = tx;
                proof.ExecuteNonQuery();
            }
            foreach (long hint in separated ?? Enumerable.Empty<long>())
            {
                if (cancel.IsCancellationRequested) return;
                // Keep the observed conflict so legacy proximity grouping cannot join the pair again.
                using var unlink = Query(db, "UPDATE discovery_matches SET continuation=-1 WHERE hint=$0 AND continuation=1", hint);
                unlink.Transaction = tx;
                split += unlink.ExecuteNonQuery();
            }
            foreach (var (hint, anchor) in continuations ?? Enumerable.Empty<KeyValuePair<long, long>>())
            {
                if (cancel.IsCancellationRequested) return;
                if (resolvedPending?.GetValueOrDefault(anchor) is { } pending)
                {
                    // The new position and its continuation must become visible together.
                    tx.Save("resolve_pending");
                    if (ConfirmPending(db, tx, pending, independent: false) && LinkDiscovery(db, tx, hint, anchor, continuation: true)) linked++;
                    else tx.Rollback("resolve_pending");
                    tx.Release("resolve_pending");
                }
                else if (LinkDiscovery(db, tx, hint, anchor, continuation: true)) linked++;
            }
            if (resolvedPending is { Count: > 0 })
            {
                var linkedAnchors = continuations?.Values.ToHashSet() ?? [];
                foreach (var (id, pending) in resolvedPending)
                {
                    if (cancel.IsCancellationRequested) return;
                    if (linkedAnchors.Contains(id) || !ConfirmPending(db, tx, pending, independent: true)) continue;
                    split++;
                    notify.Add(pending.Item);
                }
            }
            foreach (var (hint, anchor) in matches)
            {
                if (cancel.IsCancellationRequested) return;
                if (!unavailable.Contains(anchor)) LinkDiscovery(db, tx, hint, anchor);
            }
            tx.Commit();
            Interlocked.Increment(ref _revision);
            foreach (var d in notify)
                if (IsNewDiscovery?.Invoke(d.Id) ?? true) _log.Add(d.Kind, $"{d.Position.X:F1}, {d.Position.Y:F1}");
        }, cancel).ConfigureAwait(false);
        await FlushAsync(cancel).ConfigureAwait(false);
        return (linked, split);
    }

    private static bool ConfirmPending(SqliteConnection db, SqliteTransaction tx, DiscoveryMeasurement fix, bool independent)
    {
        if (fix.Proof is not { PendingFrom: { } previous } proof) return false;
        var d = fix.Item;
        using var promote = Query(db, """
            UPDATE discoveries SET kind=$0 WHERE id=$1 AND map=$2 AND origin=$3 AND kind<>$0
            AND NOT EXISTS (SELECT 1 FROM discovery_review WHERE id=$1)
            AND EXISTS (SELECT 1 FROM discovery_proof WHERE id=$1 AND track=$4 AND json_extract(proof,'$.PendingFrom')=$5)
            """, d.Kind, d.Id, d.MapId, d.Source, proof.Track, previous);
        promote.Transaction = tx;
        if (promote.ExecuteNonQuery() != 1) return false;
        proof = proof with { PendingFrom = null, Peers = independent ? [.. proof.Peers.Union([previous])] : proof.Peers };
        using var evidence = Query(db, "UPDATE discovery_proof SET proof=$1 WHERE id=$0", d.Id,
            System.Text.Json.JsonSerializer.Serialize(proof));
        evidence.Transaction = tx;
        evidence.ExecuteNonQuery();
        return true;
    }

    private static bool LinkDiscovery(SqliteConnection db, SqliteTransaction tx, long hint, long anchor, bool continuation = false)
    {
        using var link = Query(db, """
            INSERT INTO discovery_matches(hint,anchor,continuation)
            SELECT a.id,b.id,$2 FROM discoveries a JOIN discoveries b ON a.map=b.map
            WHERE a.id=$0 AND b.id=$1 AND a.id<>b.id
            AND NOT EXISTS (SELECT 1 FROM discovery_matches c WHERE c.continuation<>0 AND c.anchor=a.id)
            AND ($2=0 OR (
                a.origin=b.origin AND a.kind=b.kind AND a.time<b.time
                AND NOT EXISTS (SELECT 1 FROM discovery_review WHERE id=a.id OR id=b.id)
                AND NOT EXISTS (SELECT 1 FROM discovery_matches c WHERE c.continuation<>0 AND c.hint<>a.id
                    AND (c.anchor IN (a.id,b.id) OR c.hint=b.id))))
            ON CONFLICT(hint) DO UPDATE SET anchor=excluded.anchor,continuation=excluded.continuation
            WHERE excluded.continuation=1 AND discovery_matches.continuation=0
            """, hint, anchor, continuation ? 1 : 0);
        link.Transaction = tx;
        if (link.ExecuteNonQuery() != 1) return false;
        if (continuation)
        {
            using var showAnchor = Query(db, "DELETE FROM discovery_matches WHERE hint=$0 AND continuation=0", anchor);
            showAnchor.Transaction = tx;
            showAnchor.ExecuteNonQuery();
        }
        return true;
    }

    public IEnumerable<DiscoveryMeasurement> ReadDiscoveries(long? batch = null, bool includeContinuations = false)
    {
        using var db = Open();
        var finds = new Dictionary<string, (bool Caught, string Image, bool Unlocated)>(StringComparer.Ordinal);
        using (var lines = Query(db, "SELECT scope,line,id,state,image,x,y FROM line_events WHERE kind=$0", Found))
        using (var rows = lines.ExecuteReader())
            while (rows.Read())
                finds[MarkOrigin(rows.GetString(0), rows.GetString(1), rows.GetInt64(2))] =
                    (rows.GetString(3) == Caught, rows.GetString(4), rows.IsDBNull(5) || rows.IsDBNull(6));
        using var cmd = Query(db, """
            SELECT d.id,d.time,d.kind,d.x,d.y,d.map,d.origin,d.note,COALESCE(q.rank,0),p.proof,v.state,r.plugin,
                CASE WHEN m.continuation=1 THEN m.anchor END, previous.x, previous.y, previousProof.proof,
                CASE WHEN m.continuation=-1 THEN m.anchor END
            FROM discoveries d
            LEFT JOIN runs r ON r.id=CAST(substr(d.origin,instr(d.origin,':')+1) AS INTEGER)
              AND instr(d.origin,':')>0 AND (r.map_id=d.map OR r.map_id='')
            LEFT JOIN discovery_quality q ON q.id=d.id LEFT JOIN discovery_proof p ON p.id=d.id
            LEFT JOIN discovery_review v ON v.id=d.id
            LEFT JOIN discovery_matches m ON m.hint=d.id
            LEFT JOIN discovery_review a ON a.id=m.anchor
            LEFT JOIN discovery_matches c ON c.anchor=d.id AND c.continuation=1 AND $1=0 AND v.state IS NOT 'falsePositive'
                AND NOT EXISTS (SELECT 1 FROM discovery_review WHERE id=c.hint)
            LEFT JOIN discoveries previous ON previous.id=c.hint
            LEFT JOIN discovery_proof previousProof ON previousProof.id=c.hint
            WHERE ($0 IS NULL OR r.batch=$0) AND (m.hint IS NULL OR m.continuation=-1 OR v.id IS NOT NULL OR a.state='falsePositive' OR
                ($1=1 AND m.continuation=1))
            ORDER BY COALESCE(q.rank,0) DESC,d.id
            """, batch, includeContinuations ? 1 : 0);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var d = new Discovery(r.GetInt64(0), Local(r.GetInt64(1)), r.GetString(2),
                new(r.GetDouble(3), r.GetDouble(4)), r.GetString(5), r.GetString(6), r.GetString(7),
                r.IsDBNull(10) ? null : r.GetString(10), r.IsDBNull(11) ? "" : r.GetString(11));
            var proof = r.IsDBNull(9) ? null : DiscoveryProof.Decode(r.GetString(9));
            if (finds.TryGetValue(d.Source, out var found))
                d = d with { Review = d.Review ?? (found.Caught ? Caught : null),
                    SceneImage = found.Image, Unlocated = found.Unlocated };
            else if (proof?.SceneImage != null) d = d with { SceneImage = proof.SceneImage };
            if (proof != null && !r.IsDBNull(15) && DiscoveryProof.Decode(r.GetString(15)) is { } previous)
                proof = proof with { Aliases = [.. proof.Aliases ?? [], previous.Track, .. previous.Aliases ?? []] };
            yield return new(d, r.GetInt32(8), proof)
            {
                ContinuationAnchor = r.IsDBNull(12) ? null : r.GetInt64(12),
                ContinuationStart = r.IsDBNull(13) ? null : new(r.GetDouble(13), r.GetDouble(14)),
                SeparateFrom = r.IsDBNull(16) ? null : r.GetInt64(16)
            };
        }
    }

    public bool ReviewDiscovery(long id, string map, string state)
    {
        if (state is not ("" or "falsePositive" or "caught")) return false;
        using var db = Open();
        using var cmd = Query(db, """
            INSERT INTO discovery_review(id,state)
            SELECT id,$2 FROM discoveries WHERE id=$0 AND map=$1
              AND kind IN ('discovery.special','discovery.egg','discovery.suspectSpecial','discovery.suspectEgg')
            ON CONFLICT(id) DO UPDATE SET state=excluded.state
            """, id, map, state);
        if (cmd.ExecuteNonQuery() != 1) return false;
        Interlocked.Increment(ref _revision);
        return true;
    }

    public DiscoveryContext? LookupDiscovery(Discovery item, long run)
    {
        using var db = Open();
        using var query = Query(db, """
            SELECT p.track, r.label, p.proof FROM discoveries d
            LEFT JOIN discovery_proof p ON p.id=d.id
            LEFT JOIN runs r ON r.id=$2 AND (r.map_id=d.map OR r.map_id='')
            WHERE d.id=$0 AND d.map=$1 AND d.origin=$3
            """, item.Id, item.MapId, run, item.Source);
        using var row = query.ExecuteReader();
        if (!row.Read()) return null;
        return new(item, run, row.IsDBNull(1) ? "" : row.GetString(1), row.IsDBNull(0) ? null : row.GetString(0),
            row.IsDBNull(2) ? null : DiscoveryProof.Decode(row.GetString(2))?.Aliases);
    }
}
