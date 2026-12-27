using Apap.Core;
using Apap.Games.AzurPromilia.Vision;

namespace Apap.Games.AzurPromilia.Farm;

public sealed partial class FarmEngine
{
    private readonly FormationCheck _team = new();
    private bool _teamTried;

    private bool ProbeTeam(RunContext run, long now)
    {
        if (_teamTried || _bossPoint || _combo || _picture is not { } frame ||
            !_team.Begin(_game, frame, run, now, _index + 1)) return false;
        _teamTried = true;
        _keys.Forget();
        _script.Clear();
        return true;
    }

    private FarmStep AwaitTeam(Frame? frame, RunContext run, long now) =>
        _team.Observe(_game, frame, run, now) switch
        {
            FormationResult.Confirmed => LeaveFight(run, _everSawCombo ? FightExit.Cleared : FightExit.NoTarget),
            FormationResult.NoPage => LeaveFight(run, FightExit.LostTarget),
            FormationResult.Review => FarmStep.Review,
            _ => FarmStep.Running
        };
}

internal enum FormationResult { Waiting, Confirmed, NoPage, Review }

// Both the S and ordinary station loops use the same visual exit check.
internal sealed class FormationCheck
{
    private long _teamSent, _teamActionAt, _teamFrame, _teamCapture, _teamSeenAt, _teamConfirmedAt;
    private int _teamCloses, _point;
    private long _tabsAt, _teamWindow;
    public bool Pending => _teamSent != 0;
    public void Reset() => _teamSent = 0;

    public bool Begin(GameSession game, Frame frame, RunContext run, long now, int point)
    {
        if (!game.VerifyTeam || !game.Foreground || !game.IsCurrent(frame) || game.ConfirmFarmLock(frame))
            return false;
        _point = point;
        _teamSent = now;
        _teamActionAt = _teamSeenAt = _teamConfirmedAt = _tabsAt = 0;
        _teamCloses = 0;
        _teamCapture = frame.CaptureId;
        _teamWindow = frame.WindowId;
        _teamFrame = frame.Sequence;
        run.Release();
        run.Status("farmRecord.checkTeam");
        run.Send(new(InputKind.Tap, game.Settings.Bindings["formation"], 65, ForegroundOnly: true));
        return true;
    }

    // This temporarily owns observation. Do not let the generic menu closer dispatch
    // Escape until the requested page has been identified on independent captures.
    public FormationResult Observe(GameSession game, Frame? frame, RunContext run, long now)
    {
        if (now - _teamSent > 10000)
        {
            long elapsed = now - _teamSent;
            _teamSent = 0;
            run.Release();
            run.Stage(run.Live with { Status = "farmRecord.teamStuck" },
                $"point={_point} closeAttempts={_teamCloses} elapsed={elapsed}ms sameWindow={frame?.WindowId == _teamWindow} foreground={game.Foreground}");
            return FormationResult.Review;
        }
        if (frame == null || frame.WindowId != _teamWindow || frame.CapturedMs < _teamSent + 250 ||
            !game.IsCurrent(frame) || !game.Foreground) return FormationResult.Waiting;
        // A black transition drops the capture binding even when the game window
        // is unchanged. Keep the close history and deadline, but never carry a
        // partial page or tab confirmation across that gap.
        if (frame.CaptureId != _teamCapture)
        {
            run.Stage(run.Live with { Status = "farmRecord.reacquire" },
                $"point={_point} capture={_teamCapture}->{frame.CaptureId} closeAttempts={_teamCloses}");
            _teamCapture = frame.CaptureId;
            _teamSeenAt = _tabsAt = 0;
            if (_teamCloses == 0) _teamConfirmedAt = 0;
        }
        else if (frame.Sequence == _teamFrame) return FormationResult.Waiting;
        _teamFrame = frame.Sequence;
        if (_teamActionAt != 0 && frame.CapturedMs < _teamActionAt + 320) return FormationResult.Waiting;
        bool formation = FormationPage.Visible(frame);
        bool world = game.HasWorldCompass(frame);
        if (world && !formation && _teamConfirmedAt != 0)
        {
            _teamSent = 0;
            run.Stage("farmRecord.team", $"point={_point} closeAttempts={_teamCloses}");
            // Exiting combat is not proof of a kill. Retain the original reward/clear policy.
            return FormationResult.Confirmed;
        }
        if (formation && !world)
        {
            if (_teamSeenAt == 0) _teamSeenAt = frame.CapturedMs;
            if (frame.CapturedMs - _teamSeenAt < 65) return FormationResult.Waiting;
            if (_teamConfirmedAt == 0) _teamConfirmedAt = frame.CapturedMs;
            if (!FormationPage.TabsReady(frame))
            {
                _tabsAt = 0;
                run.Status("farmRecord.waitTabs");
                return FormationResult.Waiting;
            }
            if (_tabsAt == 0) _tabsAt = frame.CapturedMs;
            // Controls appear before the entry animation accepts Esc. Retry only while
            // the same page is still visible. Never send a key into a loading screen.
            if (frame.CapturedMs < _tabsAt + 65 || frame.CapturedMs < _teamConfirmedAt + 400 || _teamCloses >= 4 ||
                _teamActionAt != 0 && frame.CapturedMs < _teamActionAt + 1100) return FormationResult.Waiting;
            _teamActionAt = run.NowMs;
            _teamSeenAt = _tabsAt = 0;
            _teamCloses++;
            if (_teamCloses <= 3)
                run.Send(new(InputKind.Tap, game.Settings.Bindings["menu"], 140, ForegroundOnly: true));
            else
                run.Send(new(InputKind.Click, From: FormationPage.ClosePoint(frame.Content), ForegroundOnly: true));
            run.Stage(run.Live with { Status = "farmRecord.closeTeam" },
                $"point={_point} attempt={_teamCloses} method={(_teamCloses == 4 ? "close" : "menu")} elapsed={_teamActionAt - _teamSent}ms");
        }
        else
        {
            _teamSeenAt = _tabsAt = 0;
            if (frame.CapturedMs >= _teamSent + 2600 && world && !formation)
            {
                _teamSent = 0;
                run.Stage("farmRecord.teamTimeout", $"point={_point}");
                return FormationResult.NoPage;
            }
        }
        return FormationResult.Waiting;
    }
}
