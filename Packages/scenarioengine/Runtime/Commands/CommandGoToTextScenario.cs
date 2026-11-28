using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandGoToTextScenario : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.FlowControl;
#if UNITY_EDITOR
        [Dropdown(nameof(GetAvailableTextScenarioIds))]
#endif
        public string TargetTextScenarioId;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (scenarioRunner.Database == null ||
                scenarioRunner.Database.GetTextScenario(TargetTextScenarioId, this) == null ||
                !scenarioRunner.RequestGoToScenario(TargetTextScenarioId, this))
            {
                Fail($"target scenario '{TargetTextScenarioId}' was not found.");
            }
            return UniTask.CompletedTask;
        }

        public override string ToString() => $"Go To Text Scenario: {TargetTextScenarioId}";
    }
}