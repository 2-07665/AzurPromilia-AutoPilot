using Apap.Games.AzurPromilia;
using Apap.Plugins.EggThief;
using Apap.Plugins.Farm;
using Apap.Plugins.Patrol;
using Apap.Plugins.ShinyFarm;

namespace Apap.Desktop;

internal sealed partial class Workbench
{
    private Job PrepareHistory(Job job, IReadOnlyDictionary<string, Route> routes, bool denoiseMini)
    {
        if (job.StartError != null) return job;
        if (job.Plugin == EggActivity.Spec.Id) return job with { ReadsJournal = true };
        if (job.Plugin == FarmBatch.Id)
        {
            // Snapshot the authored lines in selection order, without runtime party or battle overrides.
            var lines = job.Lines!.Select(id => routes[id]).ToArray();
            return job with { Plan = new(FarmBatch.LineLabel(lines), lines[0].MapId,
                () => JsonSerializer.Serialize(lines, JsonFile.Options)) };
        }
        bool patrol = job.Plugin == Patrol.Spec.Id;
        if ((!patrol && job.Plugin != Farm.Spec.Id) || !routes.TryGetValue(job.RouteId, out var route)) return job;
        string? timing = patrol ? PatrolDuration.Key(route) : null;
        return job with { Plan = new(route.Name, route.MapId, () => JsonSerializer.Serialize(route, JsonFile.Options),
            patrol, timing, RestartOnNewDay: patrol)
            {
                ArchiveVersion = timing ?? route.ContentKey(),
                ReviewBatch = patrol ? (batch, cancel) => ReviewPatrolBatch(batch, denoiseMini, cancel) : null
            } };
    }

    private Task ReviewPatrolBatch(long batch, bool denoiseMini, CancellationToken cancel) =>
        _kiboResources.ReviewPatrolAsync(_journal, _log, _root, batch, KiboCatalog,
            map => _library.AssetsFor(map).Atlas, _library.ModelsPath, _library.VisualRoot, cancel, denoiseMini);
}
