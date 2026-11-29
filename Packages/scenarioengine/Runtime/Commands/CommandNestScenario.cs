using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandNestScenario : CommandBase
    {
#if UNITY_EDITOR
        [Dropdown(nameof(GetAvailableScenarioIds))]
#endif
        public string TargetScenarioId;

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            SoScenario targetScenario = scenarioRunner.Database.GetSoScenario(TargetScenarioId, this);
            if (targetScenario != null)
                await scenarioRunner.ExecuteNestedScenarioAsync(targetScenario, ct);
        }

        public override UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
        {
            if (string.Equals(scenarioId, TargetScenarioId, StringComparison.Ordinal)) return ExecuteAsync(scenarioRunner, ct);
            SkipSavedNestedScenario(scenarioRunner, scenarioId);
            return UniTask.CompletedTask;
        }

        public override string ToString() => "Nest SoScenario";
    }
}