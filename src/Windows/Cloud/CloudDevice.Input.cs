using System.Text.Json;
using Apap.Core;

namespace Apap.Windows;

// 云输入协议层：相对转向/鼠标移动/滚轮，以及「授权 -> 派发 -> 回执」的页面协议（CloudDevice 门面的另一半）。
public sealed partial class CloudDevice
{
    private async Task<CloudDelivery> TurnAsync(InputAction action, long generation)
    {
        int dx = action.Value;
        if (dx == 0) return CloudDelivery.Delivered;
        int steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(dx) / (double)MaxTurnStep));
        for (int i = 1; i <= steps; i++)
        {
            int step = (int)Math.Round(dx * i / (double)steps) - (int)Math.Round(dx * (i - 1) / (double)steps);
            var cursor = _pointer ?? new Pixel(GameWidth / 2, GameHeight / 2);
            int nextX = cursor.X + step;
            if (nextX < 0 || nextX >= GameWidth)
            {
                var recentered = await RecenterAsync(generation).ConfigureAwait(false);
                if (recentered != CloudDelivery.Delivered) return recentered;
                cursor = _pointer ?? new Pixel(GameWidth / 2, GameHeight / 2);
                nextX = cursor.X + step;
                if (nextX < 0 || nextX >= GameWidth) return CloudDelivery.Refused;
            }
            var delivery = await MoveAsync(nextX, cursor.Y, null, generation).ConfigureAwait(false);
            if (delivery != CloudDelivery.Delivered) return delivery;
        }
        return CloudDelivery.Delivered;
    }

    private async Task<CloudDelivery> RecenterAsync(long generation)
    {
        if (!Current(generation)) return CloudDelivery.Skipped;
        if (_held.ContainsKey("key:AltLeft") || _held.ContainsKey("key:AltRight")) return CloudDelivery.Refused;
        var movement = _held.Values.Where(p => p.IsKey && IsMovement(p.Key.Code) && p.Expires > Now).ToArray();
        var restore = movement.Select(p => (p.Key, p.Expires))
            .Where(saved => saved.Expires > Now + 0.02).ToArray();
        if (movement.Length > 0)
        {
            var released = await Task.WhenAll(movement.Select(press => ReleaseAsync(press, closing: false))).ConfigureAwait(false);
            if (released.Any(done => !done)) return CloudDelivery.Ambiguous;
            if (!Current(generation)) return CloudDelivery.Skipped;
        }
        CloudKeys.TryResolve("alt", out var altKey);
        var alt = await PressAsync("key:" + altKey.Code, isKey: true, button: "", key: altKey, x: 0, y: 0,
            untilEpochMs: EpochMs(Now + Math.Min(1.0, MaxHoldMs / 1000.0)), generation).ConfigureAwait(false);
        if (alt is null) return PressFailed(generation);
        CloudDelivery moved;
        bool altReleased;
        try
        {
            moved = await MoveAsync(GameWidth / 2, GameHeight / 2, null, generation).ConfigureAwait(false);
        }
        finally { altReleased = await ReleaseAsync(alt, closing: false).ConfigureAwait(false); }
        if (!altReleased) return CloudDelivery.Ambiguous;
        if (moved != CloudDelivery.Delivered) return moved;
        foreach (var saved in restore)
        {
            if (!Current(generation)) return CloudDelivery.Skipped;
            if (saved.Expires <= Now + 0.02) continue;
            var restored = await PressAsync("key:" + saved.Key.Code, isKey: true, button: "", key: saved.Key, x: 0, y: 0,
                untilEpochMs: EpochMs(saved.Expires), generation).ConfigureAwait(false);
            if (restored is null) return PressFailed(generation);
        }
        return Current(generation) ? CloudDelivery.Delivered : CloudDelivery.Skipped;
    }

    private static bool IsMovement(string code) => code is "KeyW" or "KeyA" or "KeyS" or "KeyD";

    private Pixel? _pointer;

    private async Task<CloudDelivery> MoveAsync(int x, int y, Press? drag, long generation)
    {
        if (x < 0 || x >= GameWidth || y < 0 || y >= GameHeight) return CloudDelivery.Refused;
        var delivery = await SendMouseAsync(x, y, 0, drag, generation).ConfigureAwait(false);
        lock (_lifecycle)
        {
            if (!Current(generation)) return CloudDelivery.Skipped;
            if (delivery == CloudDelivery.Delivered) _pointer = new Pixel(x, y);
            else if (delivery == CloudDelivery.Ambiguous) _pointer = null;
        }
        return delivery;
    }

    private static int Clamp(int value, int size) => value < 0 || value >= size ? -1 : value;

    private static double EpochMs(double monotonic) =>
        (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) + (monotonic - Now) * 1000;

    // 令牌是页面侧 sequence（stamp 起点 + 每次授权 +1），带小数，必须按 double 读写，不能 GetInt64。
    private sealed record Grant(double Stamp, double Token, int X, int Y, int Modifiers, int Buttons);

    // Guard projects 1920x1080 coordinates onto the actual page surface, so x/y can be fractional.
    private static int IntField(JsonElement item, string name, int fallback) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? (int)Math.Round(value.GetDouble(), MidpointRounding.AwayFromZero)
            : fallback;

    private static string Json(object? value) => JsonSerializer.Serialize(value);

    private async Task<Grant?> ArmAsync(string action, string control, int x, int y, double? untilMs, ICloudPage page)
    {
        double expected;
        lock (_slot) expected = _surfaceStamp;
        if (expected == 0 || !Ready) return null;
        var until = untilMs is { } value ? value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "null";
        var expression =
            $"window.__apapCloud ? window.__apapCloud.arm({Json(action)},{Json(control)},{x},{y},{until},{Json(expected)}) : null";
        var reply = await page.EvaluateAsync(expression, 3000).ConfigureAwait(false);
        if (reply is not { ValueKind: JsonValueKind.Object } grant) return null;
        if (!grant.TryGetProperty("token", out var token) || token.ValueKind != JsonValueKind.Number) return null;
        return new Grant(
            grant.TryGetProperty("stamp", out var stamp) ? stamp.GetDouble() : 0,
            token.GetDouble(),
            IntField(grant, "x", x),
            IntField(grant, "y", y),
            IntField(grant, "modifiers", 0),
            IntField(grant, "buttons", 0));
    }

    private async Task<CloudDelivery> ReceiptAsync(string action, string control, double token, ICloudPage page)
    {
        var expression = $"window.__apapCloud ? window.__apapCloud.received({Json(action)},{Json(control)},{Json(token)}) : null";
        var reply = await page.EvaluateAsync(expression, 3000).ConfigureAwait(false);
        if (reply is { ValueKind: JsonValueKind.String } reason)
        {
            string code = reason.GetString() switch
            {
                "retired" or "no-event" or "expired" or "modifiers" or "target" => reason.GetString()!,
                _ => "unknown"
            };
            if (action != "up" || _recovery == null) Report("cloud.sendError", $"{control} {action} {code}");
            return code is "expired" or "modifiers" or "target" ? CloudDelivery.Refused : CloudDelivery.Ambiguous;
        }
        return reply is { ValueKind: JsonValueKind.True } ? CloudDelivery.Delivered
            : reply is { ValueKind: JsonValueKind.False } ? CloudDelivery.Refused
            : CloudDelivery.Ambiguous;
    }

    private async Task<CloudDelivery> SendMouseAsync(int x, int y, int delta, Press? drag, long generation)
    {
        if (!Current(generation)) return CloudDelivery.Skipped;
        await _grant.WaitAsync(_life.Token).ConfigureAwait(false);
        try
        {
            var page = _browser?.Page;
            if (page is null || !Current(generation)) return CloudDelivery.Skipped;
            string action = delta == 0 ? "move" : "wheel";
            var grant = await ArmAsync(action, "mouse", x, y, null, page).ConfigureAwait(false);
            if (grant is null) return CloudDelivery.Refused;
            object fields = delta == 0
                ? new { type = "mouseMoved", x = grant.X, y = grant.Y, buttons = grant.Buttons,
                    timestamp = grant.Token, modifiers = grant.Modifiers, pointerType = "mouse" }
                : new { type = "mouseWheel", x = grant.X, y = grant.Y, buttons = grant.Buttons,
                    timestamp = grant.Token, modifiers = grant.Modifiers, deltaX = 0, deltaY = delta };
            Task<JsonElement?> send;
            lock (_lifecycle)
            {
                if (!Current(generation)) return CloudDelivery.Skipped;
                if (drag is not null && !Active(drag)) return CloudDelivery.Refused;
                send = page.SendAsync("Input.dispatchMouseEvent", fields, 4000, _life.Token);
            }
            await send.ConfigureAwait(false);
            if (!Current(generation)) return CloudDelivery.Skipped;
            try { return await ReceiptAsync(action, "mouse", grant.Token, page).ConfigureAwait(false); }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                Report("cloud.sendError", $"{action} receipt {error.GetType().Name}");
                return CloudDelivery.Ambiguous;
            }
        }
        finally { _grant.Release(); }
    }
}
