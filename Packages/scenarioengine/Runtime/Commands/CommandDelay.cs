using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Skip)]
    public class CommandDelay : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;
        public float DelaySeconds = 1f;

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            await UniTask.WhenAny(
                UniTask.Delay(System.TimeSpan.FromSeconds(DelaySeconds), cancellationToken: ct),
                UniTask.WaitUntil(() => scenarioRunner.IsFastForwarding, cancellationToken: ct)
            );
        }

        public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            return UniTask.CompletedTask;
        }

        public override string ToString() => "Delay";
    }
}