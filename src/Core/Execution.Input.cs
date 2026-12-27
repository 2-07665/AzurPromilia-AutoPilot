namespace Apap.Core;

public sealed partial class Engine
{
    public Func<long, CancellationToken, Task<bool>?>? RecoverInput { get; init; }
}

public sealed partial class RunContext
{
    public long InputWaitMs { get; private set; }
    public int InputRevision { get; private set; }

    internal async ValueTask CheckInputAsync(Func<long, CancellationToken, Task<bool>?>? recover, CancellationToken pulse)
    {
        long started = NowMs;
        if (recover?.Invoke(_lease, pulse) is not { } pending) return;
        var status = Live.Status;
        Status("task.inputRecovering");
        if (await pending.ConfigureAwait(false)) InputRevision++;
        pulse.ThrowIfCancellationRequested();
        InputWaitMs += NowMs - started;
        Status(status);
    }
}
