using Apap.Games.AzurPromilia;
using Apap.Games.AzurPromilia.Farm;
using Apap.Plugins.ShinyFarm;
using Apap.Windows;

namespace Apap.Desktop;

internal sealed partial class Workbench
{
    private volatile FarmRecording? _farmTape;
    private string _farmName = "";
    private double _farmSpeed;
    private readonly List<string> _farmSaved = [];

    private bool StartFarmRecording(JsonElement body, int intent)
    {
        var assets = _library.Assets();
        string map = ReadString(body, "mapId");
        string name = ReadString(body, "name").Trim();
        double speed = body.GetProperty("speed").GetDouble();
        if (speed is not (>= 300 and <= 2500) || name.Length is < 1 or > 52)
            throw new DataError("farmRecord.invalid");
        if (map != assets.Atlas.Id || assets.MapPath == null) throw new DataError("atlas.required");
        if (_child || _cloud != null) throw new DataError("farmRecord.local");
        if (GameDevice.RequiresElevation(_settings.Device)) throw new DataError("device.elevation");
        lock (_control)
        {
            if (_closed || intent != _intent) throw new DataError("error.cancelled");
            if (_interactive) throw new DataError("session.hideFirst");
            if (Automating || _farmTape != null) throw new DataError("settings.running");
            var tape = new FarmRecording(assets.Atlas, [.. assets.Teleports, .. assets.BossStarts]);
            var buttons = new FarmRecordingButtons(_settings.Bindings);
            var activity = new FarmRecorder(assets, _settings, GameDevice.ReadTextAsync,
                () => _device.Status, buttons.Read, tape);
            _device.Configure(_settings.Device);
            _deviceBound = true;
            _exploration = null;
            _runMaps = new() { [""] = map };
            _farmName = name;
            _farmSpeed = speed;
            _farmSaved.Clear();
            _engine.Start([new Job(FarmRecorder.Plugin)], _ => activity, gameLocale: _settings.GameLocale);
            _farmTape = tape;
            return true;
        }
    }

    // A normal stop and the emergency hotkey both preserve the measured draft.
    // Only the explicit save action creates editable copies in the local library.
    private async Task<string[]> EndFarmRecording(bool discard, CancellationToken cancel)
    {
        var tape = _farmTape ?? throw new DataError("farmRecord.empty");
        lock (_control)
        {
            if (_engine.Active)
            {
                if (_engine.View(false, false).Plugin != FarmRecorder.Plugin) throw new DataError("settings.running");
                _engine.Stop();
            }
        }
        await _engine.WhenStopped().WaitAsync(cancel).ConfigureAwait(false);
        if (!discard)
        {
            var routes = tape.Convert(_farmName, _farmSpeed);
            // A retry after a partial write must not create the first line twice.
            for (int i = _farmSaved.Count; i < routes.Length; i++)
            {
                cancel.ThrowIfCancellationRequested();
                var saved = _library.Save(routes[i], asCopy: true, plugin: FarmBatch.Id);
                _farmSaved.Add(saved.Id);
            }
            var stats = tape.Stats;
            _log.Add("farmRecord.saved", $"lines={routes.Length} samples={stats.Samples} stations={stats.Stations} team={stats.Confirmed} relocks={stats.Relocks}");
        }
        _farmTape = null;
        return [.. _farmSaved];
    }
}
