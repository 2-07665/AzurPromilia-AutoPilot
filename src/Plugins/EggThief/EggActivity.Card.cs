using Apap.Core;
using Apap.Games.AzurPromilia.Base;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Plugins.EggThief;

public sealed partial class EggActivity
{
    private sealed record PendingCard(long SeenMs, EggResult Result);
    private PendingCard? _card;
    private CardDismissal? _dismiss;

    // AdvanceTarget has already moved the cursor, possibly past the last nest.
    // A missing world HUD alone is never evidence that it is safe to press Escape.
    private sealed class CardDismissal(string id, string name, long capture, int revision, long sent)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public long Capture { get; } = capture;
        public int Revision { get; } = revision;
        public long NextRead = sent + 1800;
        public long LastRead;
        public int Reads, Requests = 1;
        public readonly ConfirmTracker Visible = new(2, 2);
    }

    private async ValueTask RecheckCard(CardDismissal card, Frame frame, RunContext run, CancellationToken cancel)
    {
        // Leave time for the normal two world observations before the existing review deadline.
        if (card.Requests >= 3 || frame.CapturedMs < card.NextRead || run.NowMs >= _until + 3900) return;
        if (card.Capture != frame.CaptureId || card.Revision != run.InputRevision)
        {
            _dismiss = null;
            return;
        }
        if (frame.CapturedMs - card.LastRead > 800) card.Visible.Reset();
        card.LastRead = frame.CapturedMs;
        card.NextRead = frame.CapturedMs + 260;
        card.Reads++;
        bool same = await _reader.SameCard(frame, card.Name, cancel).ConfigureAwait(false);
        cancel.ThrowIfCancellationRequested();
        bool fresh = Usable(frame, run) && run.NowMs - frame.CapturedMs <= 450;
        if (!card.Visible.ConfirmCurrent(same && fresh, frame.CapturedMs, 250) || run.NowMs >= _until + 3900) return;

        card.Visible.Reset();
        run.Send(new(InputKind.Tap, _game.Settings.Bindings["menu"], 80));
        card.Requests++;
        card.NextRead = run.NowMs + 1800;
        run.Stage("egg.closeCard", $"{card.Id} frame={frame.Sequence} request={card.Requests} sameCard=True labelReads={card.Reads}");
    }

    private async ValueTask<StepResult> CaptureCard(PendingCard card, Frame? frame, RunContext run, CancellationToken token)
    {
        if (run.NowMs - card.SeenMs > 1800)
        {
            // A stale or missing view is not safe to photograph or dismiss. Wait for the world.
            run.Stage("egg.check", $"{Current.Id} photo=unavailable");
            return CloseCard(run, card.Result);
        }
        if (frame == null || frame.Sequence == _lastFrame || frame.CapturedMs < _until ||
            frame.CapturedMs < _nextRead || !Usable(frame, run)) return StepResult.Continue;
        _lastFrame = frame.Sequence;
        _nextRead = frame.CapturedMs + 250;
        var (line, area) = await _reader.ReadCard(frame, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (line.Length == 0 || !Usable(frame, run)) return StepResult.Continue;
        var name = _reader.Name(line, card.Result.EggName);
        if (name == null && frame.CapturedMs - card.SeenMs < 800) return StepResult.Continue;

        var jpeg = EggReader.Evidence(frame, area);
        if (jpeg != null || name != card.Result.EggName)
            _record(card.Result with { EggName = name }, jpeg);
        var result = CloseCard(run, card.Result);
        // AdvanceTarget releases prior holds. Keep the original capture and receipt for any retry.
        token.ThrowIfCancellationRequested();
        if (!Usable(frame, run)) return result;
        run.Send(new(InputKind.Tap, _game.Settings.Bindings["menu"], 55));
        if (name != null)
            _dismiss = new(card.Result.Id, name, frame.CaptureId, run.InputRevision, run.NowMs);
        run.Stage("egg.closeCard", $"{card.Result.Id} frame={frame.Sequence} request=1 photoDelayMs={frame.CapturedMs - card.SeenMs}");
        return result;
    }

    private StepResult CloseCard(RunContext run, EggResult result)
    {
        run.Release();
        _card = null;
        _closing = true;
        return AdvanceTarget(run, result);
    }
}
