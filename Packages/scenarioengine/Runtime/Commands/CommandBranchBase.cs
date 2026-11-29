using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    [Serializable]
    public abstract class CommandBranchBase : CommandBase
    {
#if UNITY_EDITOR
        [Dropdown(nameof(AvailableTargetIds))]
#endif
        public string ScenarioIdIfTrue;

#if UNITY_EDITOR
        [Dropdown(nameof(AvailableTargetIds))]
#endif
        public string ScenarioIdIfFalse;

        public ConditionGroup Condition = new ConditionGroup();

        public abstract bool TargetsSoScenarios { get; }

        protected bool IsBranchTarget(string scenarioId)
        {
            return !string.IsNullOrEmpty(scenarioId) &&
                   (string.Equals(scenarioId, ScenarioIdIfTrue, StringComparison.Ordinal) ||
                    string.Equals(scenarioId, ScenarioIdIfFalse, StringComparison.Ordinal));
        }

#if UNITY_EDITOR
        protected IEnumerable<DropdownChoice> AvailableTargetIds()
        {
            return TargetsSoScenarios ? GetAvailableScenarioIds() : GetAvailableTextScenarioIds();
        }
#endif

        protected bool TryPickTarget(ScenarioRunner scenarioRunner, out string targetId, out bool result)
        {
            result = scenarioRunner.EvaluateCondition(Condition, this).Result;
            targetId = null;
            if (HasError) return false;
            targetId = result ? ScenarioIdIfTrue : ScenarioIdIfFalse;
            scenarioRunner.NotifyBranchEvaluated(this, result, targetId);
            return true;
        }

        protected void GoToTarget(ScenarioRunner scenarioRunner)
        {
            if (!TryPickTarget(scenarioRunner, out string targetId, out bool result)) return;
            if (string.IsNullOrEmpty(targetId)) Fail($"branch ID is empty (condition was {result}). Assign a target scenario ID.");
            else if (!scenarioRunner.RequestGoToScenario(targetId, this)) Fail($"target scenario '{targetId}' was not found.");
        }

        protected async UniTask NestTargetAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (!TryPickTarget(scenarioRunner, out string targetId, out _) || string.IsNullOrEmpty(targetId)) return;
            await NestScenarioAsync(scenarioRunner, targetId, ct);
        }

        protected UniTask ResumeSavedBranchNestAsync(ScenarioRunner scenarioRunner, string scenarioId, CancellationToken ct)
        {
            if (IsBranchTarget(scenarioId)) return NestScenarioAsync(scenarioRunner, scenarioId, ct);
            SkipSavedNestedScenario(scenarioRunner, scenarioId);
            return UniTask.CompletedTask;
        }

        private async UniTask NestScenarioAsync(ScenarioRunner scenarioRunner, string targetId, CancellationToken ct)
        {
            IScenario scenario = TargetsSoScenarios
                ? (IScenario)scenarioRunner.Database.GetSoScenario(targetId, this)
                : scenarioRunner.Database.GetTextScenario(targetId, this);
            if (scenario == null)
            {
                Fail($"target scenario '{targetId}' was not found.");
                return;
            }

            await scenarioRunner.ExecuteNestedScenarioAsync(scenario, ct);
        }
    }
}