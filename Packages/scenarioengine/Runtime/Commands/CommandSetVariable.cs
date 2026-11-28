using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    [ScenarioPreviewSetup(ScenarioPreviewSetupBehavior.Execute)]
    public class CommandSetVariable : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;

        [Tooltip("Variable writes applied in order, for example HasMap=true; Gold-=10. Nothing is written if one fails.")]
        public List<VariableAssignment> Assignments = new List<VariableAssignment>();

        public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (Assignments == null || Assignments.Count == 0)
            {
                Debug.LogWarning("[CommandSetVariable] No assignments -- skipping.");
                return UniTask.CompletedTask;
            }

            if (!scenarioRunner.TryApplyAssignments(Assignments, out string error)) Fail(error);
            return UniTask.CompletedTask;
        }

        // During state restoration the blackboard is already pre-loaded from saved JSON,
        // so replaying this write would corrupt the restored values. No-op intentionally.
        public override UniTask ExecuteStateRestoreAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
            => UniTask.CompletedTask;

        public override string ToString() => $"Set {VariableAssignment.Format(Assignments)}";
    }
}