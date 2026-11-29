using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandNestTextScenario : CommandBase
    {
#if UNITY_EDITOR
        [Dropdown(nameof(GetAvailableTextScenarioIds))]
#endif
        public string TargetTextScenarioId;

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            TextScenario target = scenarioRunner.Database.GetTextScenario(TargetTextScenarioId, this);
            if (target == null) return;
            await scenarioRunner.ExecuteNestedScenarioAsync(target, ct);
        }

        public override UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
        {
            if (string.Equals(scenarioId, TargetTextScenarioId, StringComparison.Ordinal)) return ExecuteAsync(scenarioRunner, ct);
            SkipSavedNestedScenario(scenarioRunner, scenarioId);
            return UniTask.CompletedTask;
        }

        public override string ToString() => $"Nest Text Scenario: {TargetTextScenarioId}";
    }
}