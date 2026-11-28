using System;
using System.Collections.Generic;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine
{
    /// <summary>Validates preview input at the runtime boundary before execution begins.</summary>
    public static class ScenarioPreviewValidator
    {
        public static bool TryValidate(ScenarioDatabase database, ScenarioBlackboardPreset preset, string scenarioId,
            int commandIndex, IReadOnlyList<ScenarioVariableOverride> overrides, out string error)
        {
            error = null;
            if (database == null) return Fail(out error, "Scenario database is not assigned.");
            if (string.IsNullOrWhiteSpace(scenarioId)) return Fail(out error, "Scenario ID is empty.");

            IScenario scenario = database.GetScenario(scenarioId);
            if (scenario == null) return Fail(out error, $"Scenario '{scenarioId}' was not found in the database.");

            if (commandIndex < 0 || commandIndex >= scenario.Commands.Count)
                return Fail(out error, $"Command index {commandIndex} is outside scenario '{scenarioId}'.");
            if (preset == null) return Fail(out error, "Blackboard preset is not assigned.");

            return preset.TryValidateOverrides(overrides, out error, database.GetInferredVariableType);
        }

        public static bool TryValidateScenario(ScenarioBlackboardPreset preset, IScenario scenario, int commandIndex,
            IReadOnlyList<ScenarioVariableOverride> overrides, out string error, Func<string, VariableType?> getInferredType = null)
        {
            error = null;
            if (scenario == null) return Fail(out error, "Preview scenario is unavailable.");

            if (commandIndex < 0 || commandIndex >= scenario.Commands.Count)
                return Fail(out error, $"Command index {commandIndex} is outside scenario '{scenario.ScenarioId}'.");
            if (preset == null) return Fail(out error, "Blackboard preset is not assigned.");

            return preset.TryValidateOverrides(overrides, out error, getInferredType);
        }
    }
}