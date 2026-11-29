using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandPlayTextScenario : CommandBase
    {
        public TextAsset ScenarioAsset;

        public override async UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (ScenarioAsset == null)
            {
                Fail("ScenarioAsset is not assigned.");
                return;
            }
            TextScenario parsed = scenarioRunner.Database == null ? null : scenarioRunner.Database.GetTextScenario(ScenarioAsset, this);
            if (parsed == null)
            {
                Fail($"'{ScenarioAsset.name}' has no registered scenario catalog entry.");
                return;
            }

            await scenarioRunner.ExecuteNestedScenarioAsync(parsed, ct);
        }

        public override UniTask ResumeSavedNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
        {
            ScenarioDatabase database = scenarioRunner.Database;
            bool isTarget = ScenarioAsset != null && database != null && !string.IsNullOrEmpty(scenarioId) &&
                            database.TextScenarios.TryGetValue(scenarioId, out TextAsset registered) && registered == ScenarioAsset;
            if (isTarget) return ExecuteAsync(scenarioRunner, ct);
            SkipSavedNestedScenario(scenarioRunner, scenarioId);
            return UniTask.CompletedTask;
        }

        public override string ToString() => $"Play Text Scenario: {(ScenarioAsset != null ? ScenarioAsset.name : "(none)")}";
    }
}