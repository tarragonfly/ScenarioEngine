using System;
using System.Threading;

using Cysharp.Threading.Tasks;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandGoToTextBranch : CommandBranchBase
    {
        public override bool TargetsSoScenarios => false;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            GoToTarget(scenarioRunner);
            return UniTask.CompletedTask;
        }

        public override string ToString() => "Go To Text Scenario Branch";
    }
}