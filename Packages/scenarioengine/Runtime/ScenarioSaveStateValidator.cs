using System;
using System.Collections.Generic;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine
{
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

        public bool TryValidateRenameLog(SequencerState state, out string error)
        {
            if (!TryValidateSaveCompatibility(state, out error)) return false;
            if (state.RenamesSeenAtSave < 0) return Fail(out error, "Save state has an invalid scenario rename count.");
            if (state.RenamesSeenAtSave > Database.RenamedScenarios.Count)
                return Fail(out error, $"Save state has seen {state.RenamesSeenAtSave} scenario renames, but this scenario database has only {Database.RenamedScenarios.Count}. It was made with a newer database.");
            if (!string.Equals(state.RenameLogDigest, Database.DigestOfRenames(state.RenamesSeenAtSave), StringComparison.Ordinal))
                return Fail(out error, "Save state was made with a scenario database whose rename history differs from this one.");

            error = null;
            return true;
        }

        public bool TryValidate(SequencerState state, out string error)
        {
            if (!TryValidateSaveCompatibility(state, out error)) return false;
            if (!TryValidateSavedCallStack(state, out error)) return false;
            if (!TryValidateInvocationCounts(state, out error)) return false;
            if (!TryValidateSavedBlackboard(state, out error)) return false;
            if (!new ScenarioStage().TryLoadFromJson(state.StageJson)) return Fail(out error, "Save state stage data can't be read.");
            if (state.DecisionHistory == null) return Fail(out error, "Save state decision history is missing.");
            return TryValidateCompletedChoice(state, out error);
        }

        private bool TryValidateSaveCompatibility(SequencerState state, out string error)
        {
            if (state == null) return Fail(out error, "Save state is null.");

            if (state.Version != SequencerState.CurrentVersion)
                return Fail(out error, $"Save state version {state.Version} is incompatible with version {SequencerState.CurrentVersion}. Older engineering saves are not migrated.");
            if (Database == null) return Fail(out error, "Scenario database is not assigned.");
            if (state.CallStack == null || state.CallStack.Count == 0) return Fail(out error, "Save state has no call stack.");

            if (state.CallStack.Count > ScenarioRunner.MaxNestingDepth)
                return Fail(out error, $"Save state exceeds the maximum nesting depth of {ScenarioRunner.MaxNestingDepth}.");

            if (!Database.HasIdentity)
                return Fail(out error, "The scenario database has no identity yet. Run Validate All Scenarios to give it one.");
            if (!string.Equals(state.DatabaseIdentity, Database.DatabaseIdentity, StringComparison.Ordinal))
                return Fail(out error, "Save state belongs to a different scenario database.");

            if (state.SaveCompatibilityVersion != _saveCompatibilityVersion)
                return Fail(out error, $"Save compatibility version {state.SaveCompatibilityVersion} does not match the active version {_saveCompatibilityVersion}.");

            if (!Enum.IsDefined(typeof(ScenarioCommandPhase), state.CommandPhase))
                return Fail(out error, "Save state command phase is invalid.");

            error = null;
            return true;
        }

        private static bool TryValidateSavedCallStack(SequencerState state, out string error)
        {
            HashSet<string> visitedIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < state.CallStack.Count; i++)
            {
                if (!TryValidateSavedFrame(state.CallStack[i], i, visitedIds, out error)) return false;
            }

            error = null;
            return true;
        }

        private static bool TryValidateSavedFrame(ScenarioFrame frame, int frameIndex, HashSet<string> visitedIds, out string error)
        {
            if (frame == null || string.IsNullOrWhiteSpace(frame.ScenarioId))
                return Fail(out error, $"Save state frame {frameIndex} has no scenario ID.");

            if (!frame.SavedScenarioReplaced && !visitedIds.Add(frame.ScenarioId))
                return Fail(out error, $"Save state contains a nested scenario cycle at '{frame.ScenarioId}'.");

            if (frame.InvocationOrdinal < 0) return Fail(out error, $"Save state frame {frameIndex} has an invalid invocation ordinal.");
            bool hasPositionData = !string.IsNullOrEmpty(frame.CommandFingerprint) &&
                                   frame.FingerprintsBefore != null && frame.FingerprintsBefore.Count <= ScenarioCommandFingerprints.NeighborCount &&
                                   frame.FingerprintsAfter != null && frame.FingerprintsAfter.Count <= ScenarioCommandFingerprints.NeighborCount;
            if (!hasPositionData) return Fail(out error, $"Save state frame {frameIndex} has no saved command position.");
            if (frame.CommandIndex < 0)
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

        private static bool TryValidateCompletedChoice(SequencerState state, out string error)
        {
            error = null;
            if (state.CommandPhase != ScenarioCommandPhase.Completed) return true;

            string picked = state.PickedChoiceTargetId;
            if (string.IsNullOrEmpty(picked))
                return Fail(out error, "Save state marks a choice checkpoint completed without the picked target.");

            ScenarioFrame activeFrame = state.CallStack[state.CallStack.Count - 1];
            ScenarioDecision recorded = state.DecisionHistory.FindLast(decision =>
                decision != null && decision.CommandIndex == activeFrame.CommandIndex &&
                decision.InvocationOrdinal == activeFrame.InvocationOrdinal &&
                string.Equals(decision.ScenarioId, activeFrame.ScenarioId, StringComparison.Ordinal));
            if (recorded == null || !string.Equals(recorded.TargetScenarioId, picked, StringComparison.Ordinal))
                return Fail(out error, "Save state picked target does not match the recorded decision for the active choice.");

            return true;
        }

        private static bool TryValidateInvocationCounts(SequencerState state, out string error)
        {
            if (state.InvocationCounts == null) return Fail(out error, "Save state has no invocation counts.");

            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (ScenarioInvocationCount count in state.InvocationCounts)
            {
                if (count == null || string.IsNullOrWhiteSpace(count.ScenarioId) || count.Count < 0 ||
                    !counts.TryAdd(count.ScenarioId, count.Count))
                    return Fail(out error, "Save state invocation counts are invalid.");
            }

            foreach (ScenarioFrame frame in state.CallStack)
            {
                if (frame.SavedScenarioReplaced) continue;
                if (!counts.TryGetValue(frame.ScenarioId, out int count) || frame.InvocationOrdinal >= count)
                    return Fail(out error, $"Save state invocation counts don't cover scenario '{frame.ScenarioId}'.");
            }

            error = null;
            return true;
        }
    }
}