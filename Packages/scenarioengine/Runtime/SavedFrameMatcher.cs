using System;
using System.Collections.Generic;
using System.Linq;

namespace ScenarioEngine
{
    internal sealed class SavedFrameMatch
    {
        public readonly List<ScenarioFrame> CallStack = new List<ScenarioFrame>();
        public readonly List<ScenarioMovedFrame> MovedFrames = new List<ScenarioMovedFrame>();
        public bool KeepsPickedChoice;
        public string Problem;

        public bool StartsOver => Problem == null && CallStack.Count == 0;

        public void AddMove(string scenarioId, int savedCommandIndex, int commandIndex, ScenarioFrameMoveReason reason)
        {
            ScenarioMovedFrame moved = new ScenarioMovedFrame
            {
                ScenarioId = scenarioId,
                SavedCommandIndex = savedCommandIndex,
                CommandIndex = commandIndex,
                Reason = reason,
            };
            int earlierMove = MovedFrames.FindIndex(earlier => string.Equals(earlier.ScenarioId, scenarioId, StringComparison.Ordinal));
            if (earlierMove >= 0) MovedFrames[earlierMove] = moved;
            else MovedFrames.Add(moved);
        }
    }

    internal static class SavedFrameMatcher
    {
        public static SavedFrameMatch Match(ScenarioDatabase database, SequencerState state)
        {
            SavedFrameMatch match = new SavedFrameMatch();
            List<ScenarioFrame> savedFrames = state.CallStack;
            for (int frameIndex = 0; frameIndex < savedFrames.Count; frameIndex++)
            {
                ScenarioFrame saved = savedFrames[frameIndex];
                if (!database.ContainsScenario(saved.ScenarioId))
                {
                    ResumeAfterNestCommand(savedFrames, match);
                    LeaveOutFrames(savedFrames, frameIndex, ScenarioFrameMoveReason.ScenarioRemoved, match);
                    return match;
                }

                IScenario scenario = database.GetScenario(saved.ScenarioId);
                if (scenario?.Commands == null)
                {
                    match.Problem = $"Saved scenario '{saved.ScenarioId}' can't be loaded.";
                    return match;
                }

                ScenarioTextIds.Apply(scenario.Commands);
                List<string> fingerprints = scenario.Commands.Select(ScenarioCommandFingerprints.Of).ToList();
                ScenarioFrame frame = saved.Clone();
                match.CallStack.Add(frame);
                int found = FindSavedCommand(saved, fingerprints);
                if (found >= 0)
                {
                    frame.CommandIndex = found;
                    if (found != saved.CommandIndex)
                        match.AddMove(saved.ScenarioId, saved.CommandIndex, found, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex);
                    continue;
                }

                int earlier = FindLatestEarlierCommand(saved, fingerprints);
                frame.CommandIndex = earlier >= 0 ? earlier + 1 : 0;
                match.AddMove(saved.ScenarioId, saved.CommandIndex, frame.CommandIndex, earlier >= 0
                    ? ScenarioFrameMoveReason.ResumedAfterEarlierCommand
                    : ScenarioFrameMoveReason.ResumedAtScenarioStart);
                LeaveOutFrames(savedFrames, frameIndex + 1, ScenarioFrameMoveReason.ParentFrameMoved, match);
                return match;
            }

            match.KeepsPickedChoice = true;
            if (state.CommandPhase == ScenarioCommandPhase.Completed) KeepPickedChoiceIfStillOffered(database, state, match);
            return match;
        }

        private static void KeepPickedChoiceIfStillOffered(ScenarioDatabase database, SequencerState state, SavedFrameMatch match)
        {
            ScenarioFrame top = match.CallStack[match.CallStack.Count - 1];
            IReadOnlyList<CommandBase> commands = database.GetScenario(top.ScenarioId).Commands;
            string picked = state.PickedChoiceTargetId;
            bool isOffered = commands[top.CommandIndex] is CommandChoice choice && !choice.NestsTarget &&
                             choice.FindOptionLeadingTo(picked) != null && database.ContainsScenario(picked);
            if (isOffered) return;

            match.KeepsPickedChoice = false;
            match.AddMove(top.ScenarioId, state.CallStack[state.CallStack.Count - 1].CommandIndex, top.CommandIndex,
                ScenarioFrameMoveReason.PickedOptionRemoved);
        }

        private static void LeaveOutFrames(List<ScenarioFrame> savedFrames, int firstFrameIndex, ScenarioFrameMoveReason reason,
            SavedFrameMatch match)
        {
            for (int frameIndex = firstFrameIndex; frameIndex < savedFrames.Count; frameIndex++)
            {
                ScenarioFrame saved = savedFrames[frameIndex];
                match.AddMove(saved.ScenarioId, saved.CommandIndex, -1,
                    frameIndex == firstFrameIndex ? reason : ScenarioFrameMoveReason.ParentFrameMoved);
            }
        }

        private static void ResumeAfterNestCommand(List<ScenarioFrame> savedFrames, SavedFrameMatch match)
        {
            if (match.CallStack.Count == 0) return;
            int frameIndex = match.CallStack.Count - 1;
            ScenarioFrame frame = match.CallStack[frameIndex];
            frame.CommandIndex++;
            match.AddMove(frame.ScenarioId, savedFrames[frameIndex].CommandIndex, frame.CommandIndex,
                ScenarioFrameMoveReason.ResumedAfterNestCommand);
        }

        private static int FindSavedCommand(ScenarioFrame saved, List<string> fingerprints)
        {
            string fingerprint = saved.CommandFingerprint;
            if (string.IsNullOrEmpty(fingerprint)) return -1;
            if (saved.CommandIndex < fingerprints.Count && fingerprints[saved.CommandIndex] == fingerprint) return saved.CommandIndex;

            List<int> candidates = IndexesOf(fingerprint, fingerprints);
            if (candidates.Count <= 1) return candidates.Count == 0 ? -1 : candidates[0];
            return candidates
                .OrderByDescending(candidate => CountMatchingNeighbors(saved, fingerprints, candidate))
                .ThenBy(candidate => Math.Abs(candidate - saved.CommandIndex))
                .First();
        }

        private static int FindLatestEarlierCommand(ScenarioFrame saved, List<string> fingerprints)
        {
            List<string> before = saved.FingerprintsBefore ?? new List<string>();
            for (int beforeIndex = before.Count - 1; beforeIndex >= 0; beforeIndex--)
            {
                List<int> candidates = IndexesOf(before[beforeIndex], fingerprints);
                if (candidates.Count == 0) continue;
                int savedIndex = saved.CommandIndex - (before.Count - beforeIndex);
                return candidates.OrderBy(candidate => Math.Abs(candidate - savedIndex)).First();
            }

            return -1;
        }

        private static int CountMatchingNeighbors(ScenarioFrame saved, List<string> fingerprints, int candidate)
        {
            List<string> before = saved.FingerprintsBefore ?? new List<string>();
            List<string> after = saved.FingerprintsAfter ?? new List<string>();
            int count = 0;
            for (int distance = 1; distance <= before.Count; distance++)
            {
                int index = candidate - distance;
                if (index >= 0 && fingerprints[index] == before[before.Count - distance]) count++;
            }

            for (int distance = 1; distance <= after.Count; distance++)
            {
                int index = candidate + distance;
                if (index < fingerprints.Count && fingerprints[index] == after[distance - 1]) count++;
            }

            return count;
        }

        private static List<int> IndexesOf(string fingerprint, List<string> fingerprints)
        {
            List<int> indexes = new List<int>();
            if (string.IsNullOrEmpty(fingerprint)) return indexes;
            for (int index = 0; index < fingerprints.Count; index++)
                if (fingerprints[index] == fingerprint) indexes.Add(index);
            return indexes;
        }
    }
}
