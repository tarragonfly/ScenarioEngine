using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;
using ScenarioEngine.Inspector;

namespace ScenarioEngine
{
    /// <summary>
    /// A condition with a scenario to go to for each outcome. Subclasses say whether the targets are SoScenario
    /// assets or text scenarios, and whether the target replaces the current scenario or runs nested inside it.
    /// The field order is part of the content hash and of saved assets, so it stays as it is.
    /// </summary>
    [Serializable]
    public abstract class CommandBranchBase : CommandBase
    {
        public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.FlowControl;
#if UNITY_EDITOR
        [Dropdown(nameof(AvailableTargetIds))]
#endif
        public string ScenarioIdIfTrue;

#if UNITY_EDITOR
        [Dropdown(nameof(AvailableTargetIds))]
#endif
        public string ScenarioIdIfFalse;

        public ConditionGroup Condition = new ConditionGroup();

        /// <summary>True when the targets are SoScenario assets; text scenarios otherwise.</summary>
        public abstract bool TargetsSoScenarios { get; }

#if UNITY_EDITOR
        protected IEnumerable<DropdownChoice> AvailableTargetIds()
        {
            return TargetsSoScenarios ? GetAvailableScenarioIds() : GetAvailableTextScenarioIds();
        }
#endif

        /// <summary>Evaluates the condition, tells the runner which way it went and hands back the chosen scenario ID. False when the condition itself failed.</summary>
        protected bool TryPickTarget(ScenarioRunner scenarioRunner, out string targetId, out bool result)
        {
            result = scenarioRunner.EvaluateCondition(Condition, this).Result;
            targetId = null;
            if (HasError) return false;
            targetId = result ? ScenarioIdIfTrue : ScenarioIdIfFalse;
            scenarioRunner.NotifyBranchEvaluated(this, result, targetId);
            return true;
        }

        /// <summary>Jumps to the chosen scenario in place of the current one. An empty or unknown target fails the command.</summary>
        protected void GoToTarget(ScenarioRunner scenarioRunner)
        {
            if (!TryPickTarget(scenarioRunner, out string targetId, out bool result)) return;
            if (string.IsNullOrEmpty(targetId)) Fail($"branch ID is empty (condition was {result}). Assign a target scenario ID.");
            else if (!scenarioRunner.RequestGoToScenario(targetId, this)) Fail($"target scenario '{targetId}' was not found.");
        }

        /// <summary>Runs the chosen scenario nested inside the current one. An empty target does nothing; an unknown one fails the command.</summary>
        protected async UniTask NestTargetAsync(ScenarioRunner scenarioRunner, CancellationToken ct)
        {
            if (!TryPickTarget(scenarioRunner, out string targetId, out _) || string.IsNullOrEmpty(targetId)) return;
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