using System.Windows.Media;

namespace Apap.Desktop;

// Owned by the visible desktop shell, including when the worker is in a child session.
internal sealed class SpecialAlert : IDisposable
{
    private sealed record Options(bool Enabled = false, int Count = 3, Guid? Clip = null, string? Name = null);
    private readonly string _folder;
    private string Config => Path.Combine(_folder, "special.json");
    private static string BuiltIn => Path.Combine(AppContext.BaseDirectory, "web", "sounds", "dudu.mp3");
    private Options _options = new();
    private long _since = Environment.TickCount64;
    private CancellationTokenSource? _playing;
    private bool _preview, _pending, _saving, _closed;

    internal SpecialAlert(string root)
    {
        _folder = Path.Combine(root, "sounds");
        try
        {
            if (File.Exists(Config))
            {
                var saved = JsonFile.Read<Options>(Config);
                _options = saved with { Count = Math.Clamp(saved.Count, 1, 10) };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DataError)
        {
            System.Diagnostics.Trace.TraceWarning("Special alert settings: {0}", ex.GetType().Name);
        }
    }

    private string Audio(Options o) => o.Clip is not { } clip ? BuiltIn :
        Path.Combine(_folder, clip.ToString("N") + (o.Name?.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) == true ? ".wav" : ".mp3"));

    internal void Observe(long stamp)
    {
        if (_closed || stamp <= _since) return;
        _since = stamp;
        if (!_options.Enabled) return;
        if (_playing != null && !_preview) { _pending = true; return; }
        _ = PlayAsync(preview: false);
    }

    internal async Task<object> CommandAsync(string command, JsonElement body, string? file, CancellationToken cancel)
    {
        if (command == "previewAlertSound")
        {
            if (_playing != null) throw new DataError("alert.playing");
            await PlayAsync(preview: true);
        }
        else if (command == "stopAlertSound")
        {
            if (_preview) _playing?.Cancel();
        }
        else if (command == "setAlertSound" || command == "chooseAlertSound" && file != null)
        {
            if (_saving) throw new DataError("storage.changed");
            _saving = true;
            try { await SaveAsync(body, file, cancel); }
            catch (UnauthorizedAccessException ex) { throw new DataError("storage.access", ex); }
            catch (IOException ex) { throw new DataError("storage.io", ex); }
            finally { _saving = false; }
        }
        return new { _options.Enabled, _options.Count, _options.Name };
    }

    private async Task SaveAsync(JsonElement body, string? file, CancellationToken cancel)
    {
        var next = _options;
        if (body.TryGetProperty("enabled", out var enabled)) next = next with { Enabled = enabled.GetBoolean() };
        if (body.TryGetProperty("count", out var count)) next = next with { Count = Math.Clamp(count.GetInt32(), 1, 10) };
        if (body.TryGetProperty("reset", out var reset) && reset.GetBoolean()) next = next with { Clip = null, Name = null };
        if (file != null)
        {
            if (Path.GetExtension(file).ToLowerInvariant() is not (".mp3" or ".wav")) throw new DataError("alert.invalid");
            next = next with { Clip = Guid.NewGuid(), Name = Path.GetFileName(file) };
        }
        try
        {
            if (file != null)
            {
                string destination = Audio(next);
                await Task.Run(() =>
                {
                    using var source = File.OpenRead(file);
                    if (source.Length is <= 0 or > 5 * 1024 * 1024) throw new DataError("alert.size");
                    Directory.CreateDirectory(_folder);
                    using var copy = File.Open(destination, FileMode.CreateNew, FileAccess.Write);
                    source.CopyTo(copy);
                }, cancel);
                await UseAudioAsync(destination, 0, cancel);
            }
            await Task.Run(() => JsonFile.Save(Config, next), cancel);
        }
        catch
        {
            if (file != null) RemoveClip(next);
            throw;
        }
        var old = _options;
        _options = next;
        if (old.Enabled != next.Enabled) _since = Environment.TickCount64;
        if (!next.Enabled || old.Clip != next.Clip)
        {
            _pending = false;
            _playing?.Cancel();
        }
        if (old.Clip != next.Clip) RemoveClip(old);
    }

    private void RemoveClip(Options options)
    {
        if (options.Clip == null) return;
        try { File.Delete(Audio(options)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Trace.TraceWarning("Special alert cleanup: {0}", ex.GetType().Name); }
    }

    private async Task PlayAsync(bool preview)
    {
        _playing?.Cancel();
        using var playback = _playing = new CancellationTokenSource();
        _preview = preview;
        try
        {
            do
            {
                _pending = false;
                var settings = _options;
                int count = preview ? 1 : settings.Count;
                try { await UseAudioAsync(Audio(settings), count, playback.Token); }
                catch (DataError) when (!preview && settings.Clip != null)
                { await UseAudioAsync(BuiltIn, count, playback.Token); }
            } while (!preview && _pending && !playback.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (playback.IsCancellationRequested) { }
        catch (DataError ex) when (!preview)
        {
            System.Diagnostics.Trace.TraceWarning("Special alert: {0}", ex.Key);
            System.Media.SystemSounds.Exclamation.Play();
        }
        finally
        {
            if (_playing == playback) { _playing = null; _preview = false; }
        }
    }

    // Zero repetitions validates a new local copy without playing it.
    private static async Task UseAudioAsync(string path, int count, CancellationToken cancel)
    {
        var player = new MediaPlayer();
        var opened = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.MediaOpened += (_, _) => opened.TrySetResult();
        player.MediaEnded += (_, _) => ended.TrySetResult();
        player.MediaFailed += (_, e) =>
        {
            if (opened.Task.IsCompleted) ended.TrySetException(e.ErrorException);
            else opened.TrySetException(e.ErrorException);
        };
        try
        {
            player.Open(new Uri(path));
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(6), cancel);
            if (!player.HasAudio || player.HasVideo || !player.NaturalDuration.HasTimeSpan)
                throw new DataError("alert.invalid");
            var duration = player.NaturalDuration.TimeSpan;
            for (int i = 0; i < count; i++)
            {
                if (i != 0)
                {
                    await Task.Delay(250, cancel);
                    ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    player.Position = TimeSpan.Zero;
                }
                cancel.ThrowIfCancellationRequested();
                player.Play();
                await ended.Task.WaitAsync(duration + TimeSpan.FromSeconds(5), cancel);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        { throw new DataError("alert.invalid", ex); }
        finally { player.Close(); }
    }

    public void Dispose()
    {
        _closed = true;
        _playing?.Cancel();
    }
}
