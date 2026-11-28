using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandGoToScenario : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.FlowControl;
#if UNITY_EDITOR
        [Dropdown(nameof(GetAvailableScenarioIds))]
#endif
        public string TargetScenarioId;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (!scenarioRunner.RequestGoToScenario(TargetScenarioId, this)) Fail($"target scenario '{TargetScenarioId}' was not found.");
            return UniTask.CompletedTask;
        }

        public override string ToString() => "GoTo SoScenario";
    }
}