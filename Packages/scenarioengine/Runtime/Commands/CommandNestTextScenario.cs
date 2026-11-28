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
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.FlowControl;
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

        public override string ToString() => $"Nest Text Scenario: {TargetTextScenarioId}";
    }
}