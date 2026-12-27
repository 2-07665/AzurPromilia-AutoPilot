using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Apap.Windows;

public sealed partial class CloudDevice
{
    private const double ReleaseTimeoutSeconds = 2.0;
    private const double ReleaseRetrySeconds = 0.15;
    private const int MaxHoldMs = 2000;
    private long _keyRenewals;
    private long _keyRenewalAttempts;

    private sealed class Press
    {
        public required ICloudBrowser Browser { get; init; }
        public required long Generation { get; init; }
        public required string Id { get; init; }
        public required double Stamp { get; init; }
        public required double Owner { get; init; }
        public required int X { get; init; }
        public required int Y { get; init; }
        public required bool IsKey { get; init; }
        public required string Button { get; init; }
        public CloudKey Key { get; init; }
        public double Expires { get; set; }
        public bool Releasing { get; set; }
        public CancellationTokenSource? Timer { get; set; }
        public CancellationTokenSource? Dispatch { get; set; }
        public Task<bool>? ReleaseTask { get; set; }
        public CancellationTokenSource? ReleaseLimit { get; set; }
    }

    private readonly Lock _lifecycle = new();
    private readonly ConcurrentDictionary<string, Press> _held = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _grant = new(1, 1);
    private long _revision;
    private TaskCompletionSource? _releaseConfirmation;
    private int _inputClosed;

    private bool Current(long generation) =>
        !_closing && Volatile.Read(ref _inputClosed) == 0 &&
        generation == Interlocked.Read(ref _generation);

    private void InterruptInput(bool clearOwner, bool closeInput, long? runId = null)
    {
        lock (_lifecycle)
        {
            if (runId is { } expected && (expected == 0 || Interlocked.Read(ref _owner) != expected)) return;
            if (closeInput) Volatile.Write(ref _inputClosed, 1);
            if (clearOwner) Volatile.Write(ref _owner, 0);
            Interlocked.Increment(ref _generation);
            long revision = Interlocked.Increment(ref _revision);
            while (_queue.Reader.TryRead(out _)) { }
            var presses = _held.Values.ToArray();
            // 等待者只认本批回执，后续空批次不能把旧批次的未确认改成成功。
            _releaseConfirmation = null;
            if (presses.Length == 0) return;
            var confirmation = _releaseConfirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
            foreach (var press in presses) press.Dispatch?.Cancel();
            _ = Task.Run(() => ReleaseAllAsync(false, revision, presses, confirmation));
        }
    }

    private void RevokeInput(long runId) => InterruptInput(clearOwner: true, closeInput: false, runId);

    private void RetirePressSession()
    {
        lock (_lifecycle)
        {
            _recovery = null;
            _failures = default;
            foreach (var press in _held.Values)
            {
                _held.TryRemove(press.Id, out _);
                StopTimer(press);
                press.Dispatch?.Cancel();
                press.ReleaseLimit?.Cancel();
            }
        }
    }

    public void BeginStopInput() => InterruptInput(clearOwner: true, closeInput: true);

    public void StopInput()
    {
        BeginStopInput();
        try { WaitForReleaseAsync(CancellationToken.None).GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
    }

    public void EmergencyRelease() => InterruptInput(clearOwner: true, closeInput: false);

    private void Invalidate() => InterruptInput(clearOwner: false, closeInput: false);

    public async Task WaitForReleaseAsync(CancellationToken token)
    {
        Task? confirmation;
        lock (_lifecycle) confirmation = _releaseConfirmation?.Task;
        if (confirmation is null || confirmation.IsCompletedSuccessfully) return;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(ReleaseTimeoutSeconds));
        await confirmation.WaitAsync(limit.Token).ConfigureAwait(false);
    }

    private async Task<Press?> PressAsync(string id, bool isKey, string button, CloudKey key, int x, int y,
        double? untilEpochMs, long generation)
    {
        await _grant.WaitAsync(_life.Token).ConfigureAwait(false);
        try
        {
            var browser = _browser;
            if (browser is null || !Current(generation)) return null;
            if (_held.TryGetValue(id, out var existing) && existing.Generation == generation &&
                existing.Browser == browser && existing.Expires > Now && !existing.Releasing)
            {
                if (!isKey || untilEpochMs is not { } extended) return existing;
                // The page and the desktop must agree on the same key-up deadline.
                // Never send a second key-down or revive a press already being released.
                Interlocked.Increment(ref _keyRenewalAttempts);
                var expression = $"window.__apapCloud?.renewKey({Json(id)},{Json(existing.Stamp)},{Json(existing.Owner)},{Json(extended)})";
                JsonElement? reply;
                try { reply = await browser.Page.EvaluateAsync(expression, 500, _life.Token).ConfigureAwait(false); }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    Report("cloud.sendError", $"{id} renew {error.GetType().Name}");
                    reply = null;
                }
                lock (_lifecycle)
                {
                    double remaining = (extended - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000.0;
                    if (reply is { ValueKind: JsonValueKind.True } && remaining > 0 && Active(existing))
                    {
                        Interlocked.Increment(ref _keyRenewals);
                        Schedule(existing, Now + Math.Min(MaxHoldMs / 1000.0, remaining));
                        return existing;
                    }
                }
                await ReleaseAsync(existing, closing: false).ConfigureAwait(false);
                return null;
            }
            if (existing is not null)
            {
                if (!await ReleaseAsync(existing, closing: false).ConfigureAwait(false)) return null;
                if (!Current(generation)) return null;
            }
            Grant? grant;
            try { grant = await ArmAsync("down", id, x, y, untilEpochMs, browser.Page).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Report("cloud.sendError", $"{id} arm {error.GetType().Name}");
                return null;
            }
            if (grant is null) return null;
            var press = new Press
            {
                Browser = browser, Generation = generation,
                Id = id, Stamp = grant.Stamp, Owner = grant.Token,
                X = isKey ? 0 : x, Y = isKey ? 0 : y, IsKey = isKey, Button = button, Key = key,
            };
            double lease = untilEpochMs is { } until
                ? Math.Max(0, (until - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000.0)
                : MaxHoldMs / 1000.0;
            try
            {
                Task<JsonElement?>? send = null;
                lock (_lifecycle)
                {
                    if (Current(generation) && browser == _browser && lease > 0)
                    {
                        press.Dispatch = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
                        _held[id] = press;
                        Schedule(press, Now + Math.Min(MaxHoldMs / 1000.0, lease));
                        send = DispatchPressAsync(press, grant, true, existing is not null, press.Dispatch.Token);
                    }
                }
                if (send is null)
                {
                    await browser.Page.EvaluateAsync($"window.__apapCloud?.cancelGrant({Json(grant.Token)})", 1500).ConfigureAwait(false);
                    return null;
                }
                await send.ConfigureAwait(false);
                if (Current(generation))
                {
                    var receipt = await ReceiptAsync("down", id, grant.Token, browser.Page).ConfigureAwait(false);
                    if (receipt == CloudDelivery.Delivered)
                    {
                        lock (_lifecycle) if (Active(press)) return press;
                    }
                }
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Report("cloud.sendError", $"{id} {error.GetType().Name}");
            }
            finally
            {
                lock (_lifecycle)
                {
                    press.Dispatch?.Dispose();
                    press.Dispatch = null;
                }
            }
            _ = ReleaseAsync(press, closing: false);
            return null;
        }
        finally { _grant.Release(); }
    }

    private static void StopTimer(Press press)
    {
        press.Timer?.Cancel();
        press.Timer?.Dispose();
        press.Timer = null;
    }

    private void Schedule(Press press, double deadline)
    {
        press.Expires = deadline;
        StopTimer(press);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        press.Timer = cts;
        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try { await Task.Delay((int)Math.Max(0, (deadline - Now) * 1000), token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            lock (_lifecycle)
            {
                if (press.Timer != cts || press.Releasing || !Held(press)) return;
                press.Releasing = true;
            }
            await ReleaseAsync(press, closing: false).ConfigureAwait(false);
        });
    }

    private bool Held(Press press) => _held.TryGetValue(press.Id, out var held) && held == press;

    private bool Active(Press press) => Current(press.Generation) && !press.Releasing && press.Expires > Now && Held(press);

    private Task<bool> ReleaseAsync(Press press, bool closing)
    {
        lock (_lifecycle)
        {
            if (!Held(press)) return press.ReleaseTask ?? Task.FromResult(false);
            if (press.ReleaseTask is { IsCompleted: false } running) return running;
            press.Releasing = true;
            StopTimer(press);
            return press.ReleaseTask = ReleaseCoreAsync(press, closing);
        }
    }

    private async Task<bool> ReleaseCoreAsync(Press press, bool closing)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        press.ReleaseLimit = limit;
        limit.CancelAfter(TimeSpan.FromSeconds(ReleaseTimeoutSeconds));
        var token = limit.Token;
        try
        {
            for (int attempt = 1; !token.IsCancellationRequested && press.Browser == _browser && press.Browser.IsOpen; attempt++)
            {
                string problem = "";
                try
                {
                    var result = await ReleaseOnceAsync(press, token).WaitAsync(token).ConfigureAwait(false);
                    if (result != ReleaseOutcome.Pending)
                    {
                        lock (_lifecycle)
                        {
                            if (!Held(press)) return false;
                            _held.TryRemove(press.Id, out _);
                        }
                        if (result == ReleaseOutcome.Clear) Report("cloud.inputClear", press.Id);
                        return result != ReleaseOutcome.Stale;
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    problem = $" {error.GetType().Name}";
                }
                if (attempt == 1)
                {
                    Interlocked.Increment(ref _errors);
                    Report("cloud.releaseError", $"{press.Id} attempt=1{problem}");
                }
                if (closing) break;
                try { await Task.Delay((int)(ReleaseRetrySeconds * 1000), token).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            return false;
        }
        finally
        {
            lock (_lifecycle) press.ReleaseLimit = null;
        }
    }

    private enum ReleaseOutcome { Confirmed, Clear, Pending, Stale }

    private async Task<ReleaseOutcome> ReleaseOnceAsync(Press press, CancellationToken cancel)
    {
        int px = press.IsKey ? 0 : _pointer?.X ?? press.X;
        int py = press.IsKey ? 0 : _pointer?.Y ?? press.Y;
        var expression = $"window.__apapCloud?.releaseState({Json(press.Id)},{Json(press.Stamp)},{Json(press.Owner)},{px},{py})";
        var reply = await press.Browser.Page.EvaluateAsync(expression, 3000, cancel).ConfigureAwait(false);
        if (reply is { ValueKind: JsonValueKind.String } state)
            return state.GetString() switch { "stale" => ReleaseOutcome.Stale, "clear" => ReleaseOutcome.Clear, _ => ReleaseOutcome.Pending };
        if (reply is not { ValueKind: JsonValueKind.Object } grant) return ReleaseOutcome.Pending;
        if (!grant.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.Number) return ReleaseOutcome.Pending;
        var up = new Grant(press.Stamp, token.GetDouble(), IntField(grant, "x", px), IntField(grant, "y", py),
            IntField(grant, "modifiers", 0), IntField(grant, "buttons", 0));
        cancel.ThrowIfCancellationRequested();
        await DispatchPressAsync(press, up, false, false, cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        return await ReceiptAsync("up", press.Id, up.Token, press.Browser.Page).ConfigureAwait(false) == CloudDelivery.Delivered
            ? ReleaseOutcome.Confirmed : ReleaseOutcome.Pending;
    }

    private static Task<JsonElement?> DispatchPressAsync(Press press, Grant grant, bool down, bool repeat, CancellationToken cancel)
    {
        var page = press.Browser.Page;
        if (press.IsKey)
            return page.SendAsync("Input.dispatchKeyEvent", new
            {
                type = down ? "keyDown" : "keyUp", key = press.Key.Key, code = press.Key.Code,
                windowsVirtualKeyCode = press.Key.VirtualKey, autoRepeat = repeat,
                timestamp = grant.Token, modifiers = grant.Modifiers,
            }, 4000, cancel);
        return page.SendAsync("Input.dispatchMouseEvent", new
        {
            type = down ? "mousePressed" : "mouseReleased", x = grant.X, y = grant.Y,
            button = press.Button, buttons = grant.Buttons, clickCount = 1,
            timestamp = grant.Token, modifiers = grant.Modifiers,
        }, 4000, cancel);
    }

    private async Task ReleaseAllAsync(bool closing, long revision, Press[]? snapshot = null,
        TaskCompletionSource? confirmation = null)
    {
        var presses = snapshot ?? _held.Values.ToArray();
        if (presses.Length == 0) return;
        try
        {
            var results = await Task.WhenAll(presses.Select(p => ReleaseAsync(p, closing))).ConfigureAwait(false);
            int confirmed = results.Count(ok => ok);
            if (confirmed == presses.Length) confirmation?.TrySetResult();
            Report("cloud.releaseAll", $"confirmed={confirmed} unconfirmed={presses.Length - confirmed} revision={revision}");
        }
        catch (Exception error) when (error is not OutOfMemoryException) { Debug.WriteLine(error); }
    }
}
