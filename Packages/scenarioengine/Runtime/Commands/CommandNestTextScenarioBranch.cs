using System;
using System.Threading;

using Cysharp.Threading.Tasks;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandNestTextScenarioBranch : CommandBranchBase
    {
        public override bool TargetsSoScenarios => false;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return NestTargetAsync(scenarioRunner, ct);
        }

        public override UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct) =>
            ResumeSavedBranchNestAsync(scenarioRunner, scenarioId, ct);

        public override string ToString() => "Nest Text Scenario Branch";
    }
}