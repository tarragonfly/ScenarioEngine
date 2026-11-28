using System;
using System.Collections.Generic;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine
{
    /// <summary>
    /// Decides whether a saved SequencerState can be restored against the current scenario database, save
    /// compatibility version and blackboard schema, and says why not.
    /// </summary>
    internal sealed class ScenarioSaveStateValidator
    {
        private readonly int _saveCompatibilityVersion;
        private readonly string _blackboardSchemaHash;

        public ScenarioSaveStateValidator(ScenarioDatabase database, int saveCompatibilityVersion, string blackboardSchemaHash)
        {
            Database = database;
            _saveCompatibilityVersion = saveCompatibilityVersion;
            _blackboardSchemaHash = blackboardSchemaHash;
        }

        private ScenarioDatabase Database { get; }

        public bool TryValidate(SequencerState state, out string error)
        {
            if (!TryValidateSaveCompatibility(state, out error)) return false;
            if (!TryValidateSavedCallStack(state, out error)) return false;
            if (!TryValidateSavedBlackboard(state, out error)) return false;
            if (!new ScenarioStage().TryLoadFromJson(state.StageJson)) return Fail(out error, "Save state stage data can't be read.");
            if (!TryValidateSavedDecisions(state, out error)) return false;
            return TryValidateSavedCheckpoint(state, out error);
        }

        /// <summary>Top-level save fields: version, database identity and call stack shape.</summary>
        private bool TryValidateSaveCompatibility(SequencerState state, out string error)
        {
            if (state == null) return Fail(out error, "Save state is null.");

            if (state.Version != SequencerState.CurrentVersion)
                return Fail(out error, $"Save state version {state.Version} is incompatible with version {SequencerState.CurrentVersion}. Older engineering saves are not migrated.");
            if (Database == null) return Fail(out error, "Scenario database is not assigned.");
            if (state.CallStack == null || state.CallStack.Count == 0) return Fail(out error, "Save state has no call stack.");

            if (state.CallStack.Count > ScenarioRunner.MaxNestingDepth)
                return Fail(out error, $"Save state exceeds the maximum nesting depth of {ScenarioRunner.MaxNestingDepth}.");

            if (!string.Equals(state.DatabaseIdentity, Database.DatabaseIdentity, StringComparison.Ordinal))
                return Fail(out error, "Save state belongs to a different scenario database.");

            if (state.SaveCompatibilityVersion != _saveCompatibilityVersion)
                return Fail(out error, $"Save compatibility version {state.SaveCompatibilityVersion} does not match the active version {_saveCompatibilityVersion}.");

            if (!Enum.IsDefined(typeof(ScenarioCommandPhase), state.CommandPhase))
                return Fail(out error, "Save state command phase is invalid.");

            error = null;
            return true;
        }

        private bool TryValidateSavedCallStack(SequencerState state, out string error)
        {
            HashSet<string> visitedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < state.CallStack.Count; i++)
            {
                if (!TryValidateSavedFrame(state.CallStack[i], i, visitedIds, out error)) return false;
            }

            error = null;
            return true;
        }

        private bool TryValidateSavedFrame(ScenarioFrame frame, int frameIndex, HashSet<string> visitedIds, out string error)
        {
            if (frame == null || string.IsNullOrWhiteSpace(frame.ScenarioId))
                return Fail(out error, $"Save state frame {frameIndex} has no scenario ID.");

            if (!visitedIds.Add(frame.ScenarioId))
                return Fail(out error, $"Save state contains a nested scenario cycle at '{frame.ScenarioId}'.");

            IScenario scenario = Database.GetScenario(frame.ScenarioId);
            if (scenario == null) return Fail(out error, $"Save state references missing scenario '{frame.ScenarioId}'.");

            string currentHash = Database.GetContentHash(frame.ScenarioId);
            if (string.IsNullOrEmpty(frame.ScenarioContentHash) ||
                !string.Equals(frame.ScenarioContentHash, currentHash, StringComparison.Ordinal))
                return Fail(out error, $"Save state content hash does not match scenario '{frame.ScenarioId}'.");
            if (scenario.Commands == null) return Fail(out error, $"Scenario '{frame.ScenarioId}' has a null command list.");
            if (frame.InvocationOrdinal < 0) return Fail(out error, $"Save state frame {frameIndex} has an invalid invocation ordinal.");

            if (frame.CommandIndex < 0 || frame.CommandIndex > scenario.Commands.Count)
                return Fail(out error, $"Save state command index {frame.CommandIndex} is invalid for scenario '{frame.ScenarioId}'.");

            error = null;
            return true;
        }

        private bool TryValidateSavedBlackboard(SequencerState state, out string error)
        {
            if (!string.IsNullOrEmpty(state.BlackboardJson) && !ScenarioBlackboard.IsValidJson(state.BlackboardJson))
                return Fail(out error, "Save state contains malformed blackboard JSON.");

            if (!string.Equals(state.BlackboardSchemaHash, _blackboardSchemaHash, StringComparison.Ordinal))
                return Fail(out error, "Save state blackboard schema is incompatible with the active preset or inferred variable types.");

            error = null;
            return true;
        }

        private bool TryValidateSavedDecisions(SequencerState state, out string error)
        {
            if (state.DecisionHistory == null) return Fail(out error, "Save state decision history is missing.");

            for (int decisionIndex = 0; decisionIndex < state.DecisionHistory.Count; decisionIndex++)
            {
                if (!TryValidateSavedDecision(state.DecisionHistory[decisionIndex], decisionIndex, out error)) return false;
            }

            error = null;
            return true;
        }

        private bool TryValidateSavedDecision(ScenarioDecision decision, int decisionIndex, out string error)
        {
            bool isComplete = decision != null && !string.IsNullOrWhiteSpace(decision.ScenarioId) &&
                              !string.IsNullOrWhiteSpace(decision.TargetScenarioId) && HasNoNegativeIndexes(decision);
            if (!isComplete) return Fail(out error, $"Save state decision {decisionIndex} is incomplete.");

            if (!Database.SoScenarios.ContainsKey(decision.TargetScenarioId) &&
                !Database.TextScenarios.ContainsKey(decision.TargetScenarioId))
                return Fail(out error, $"Save state decision {decisionIndex} targets missing scenario '{decision.TargetScenarioId}'.");

            IScenario decisionScenario = Database.GetScenario(decision.ScenarioId);
            if (string.IsNullOrEmpty(decision.ScenarioContentHash) ||
                decision.ScenarioContentHash != Database.GetContentHash(decision.ScenarioId))
                return Fail(out error, $"Save state decision {decisionIndex} belongs to changed scenario content.");
            if (decisionScenario == null || decisionScenario.Commands == null ||
                decision.CommandIndex >= decisionScenario.Commands.Count ||
                decisionScenario.Commands[decision.CommandIndex] is not CommandChoice choice ||
                choice.Choices == null || decision.SelectedIndex >= choice.Choices.Count)
                return Fail(out error, $"Save state decision {decisionIndex} no longer matches a choice command.");

            ChoiceEntry selected = choice.Choices[decision.SelectedIndex];
            if (selected == null || !ScenarioRunner.IsSameChoiceId(selected.ChoiceId, decision.ChoiceId) ||
                !string.Equals(selected.ResolvedTargetId, decision.TargetScenarioId, StringComparison.Ordinal))
                return Fail(out error, $"Save state decision {decisionIndex} no longer matches choice {ScenarioRunner.DescribeChoice(decision.ChoiceId, decision.SelectedIndex)}.");

            error = null;
            return true;
        }

        private static bool HasNoNegativeIndexes(ScenarioDecision decision)
        {
            return decision.InvocationOrdinal >= 0 && decision.CommandIndex >= 0 && decision.VisitOrdinal >= 0 &&
                   decision.SelectedIndex >= 0;
        }

        /// <summary>The save's active command must be a dialogue or choice checkpoint that can be restored.</summary>
        private bool TryValidateSavedCheckpoint(SequencerState state, out string error)
        {
            ScenarioFrame activeFrame = state.CallStack[state.CallStack.Count - 1];
            IScenario activeScenario = Database.GetScenario(activeFrame.ScenarioId);
            if (activeFrame.CommandIndex >= activeScenario.Commands.Count)
                return Fail(out error, "Save state does not identify an active command checkpoint.");

            CommandBase activeCommand = activeScenario.Commands[activeFrame.CommandIndex];
            if (activeCommand is not CommandTextDialogue && activeCommand is not CommandChoice)
                return Fail(out error, "Save state active command does not support a production checkpoint.");

            if (activeCommand.RestorePolicy == ScenarioRestorePolicy.Undefined)
                return Fail(out error, $"Save state active command '{activeCommand.GetType().Name}' has no restore policy.");

            if (state.CommandPhase == ScenarioCommandPhase.Completed &&
                !(activeCommand is CommandChoice && state.DecisionHistory.Exists(decision =>
                    decision != null && decision.InvocationOrdinal == activeFrame.InvocationOrdinal &&
                    decision.CommandIndex == activeFrame.CommandIndex &&
                    string.Equals(decision.ScenarioId, activeFrame.ScenarioId, StringComparison.Ordinal))))
                return Fail(out error, "Save state marks a choice checkpoint completed without a matching recorded decision.");

            error = null;
            return true;
        }
    }
}