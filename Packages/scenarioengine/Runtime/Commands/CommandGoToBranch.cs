using System;
using System.Threading;

using Cysharp.Threading.Tasks;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandGoToBranch : CommandBranchBase
    {
        public override bool TargetsSoScenarios => true;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            GoToTarget(scenarioRunner);
            return UniTask.CompletedTask;
        }

        public override string ToString() => "GoTo SoScenario Branch";
    }
}