using Apap.Core;

namespace Apap.Algorithms;

internal static partial class Program
{
    private static void WorkflowRounds()
    {
        var lines = new FlowGroup(1, 0, [new("lines", 2, 1, 0, false, 0, false)]);
        var tail = new Workflow("plan", "test", "", [lines], 0);
        var first = new Job("farm_shiny", Lines: ["A"], Rounds: 0);
        var second = first with { Lines = ["B"] };
        tail.ValidateRounds([first, second]);
        void Reject(Workflow flow, params Job[] jobs)
        {
            try { flow.ValidateRounds(jobs); Check(false, "reject unreachable workflow steps"); }
            catch (DataError error) { Check(error.Key == "wf.farmShinyUnbounded", "only one infinite final batch"); }
        }
        Reject(tail with { Shutdown = 30 }, first, second);
        Reject(tail with { Groups = [lines with { Rounds = 2 }] }, first, second);
        Reject(tail with { Groups = [lines, new(1, 0, [new("wait", 0, 1, 0, false, 10, false)])] }, first, second);
        Reject(tail, first, second with { Rounds = 1 });
        Reject(tail, first, second with { IntervalSec = 60 });
    }
}
