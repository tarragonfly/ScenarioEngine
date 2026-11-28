using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.TraceLog)]
    public class CommandLog : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;
        public string Message;

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            Debug.Log(Message);
            return UniTask.CompletedTask;
        }

        public override string ToString() => "Log to Console";
    }
}