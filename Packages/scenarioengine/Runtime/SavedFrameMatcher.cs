using System;
using System.Collections.Generic;
using System.Linq;

namespace ScenarioEngine
{
    internal sealed class SavedFrameMatch
    {
        public readonly List<ScenarioFrame> CallStack = new List<ScenarioFrame>();
        public readonly List<ScenarioMovedFrame> MovedFrames = new List<ScenarioMovedFrame>();
        private readonly List<int> _movedFrameIndexes = new List<int>();
        public bool KeepsPickedChoice;
        public string Problem;

        public bool StartsOver => Problem == null && CallStack.Count == 0;

        public void AddMove(int savedFrameIndex, string scenarioId, int savedCommandIndex, int commandIndex, ScenarioFrameMoveReason reason)
        {
            ScenarioMovedFrame moved = new ScenarioMovedFrame
            {
                ScenarioId = scenarioId,
                SavedCommandIndex = savedCommandIndex,
                CommandIndex = commandIndex,
                Reason = reason,
            };
            int earlierMove = _movedFrameIndexes.IndexOf(savedFrameIndex);
            if (earlierMove >= 0)
            {
                MovedFrames[earlierMove] = moved;
                return;
            }

            MovedFrames.Add(moved);
            _movedFrameIndexes.Add(savedFrameIndex);
        }

        public bool HasMove(int savedFrameIndex, ScenarioFrameMoveReason reason)
        {
            int move = _movedFrameIndexes.IndexOf(savedFrameIndex);
            return move >= 0 && MovedFrames[move].Reason == reason;
        }
    }

    internal static class SavedFrameMatcher
    {
        public static SavedFrameMatch Match(ScenarioDatabase database, SequencerState state)
        {
            SavedFrameMatch match = new SavedFrameMatch();
            List<ScenarioFrame> savedFrames = state.CallStack;
            int firstFrameIndex = LeaveOutFramesAboveTheDeepestSurvivingScenarios(database, savedFrames, match);
            if (firstFrameIndex == savedFrames.Count) return match;

            for (int frameIndex = firstFrameIndex; frameIndex < savedFrames.Count; frameIndex++)
            {
                ScenarioFrame saved = savedFrames[frameIndex];
                if (!Exists(database, saved))
                {
                    ResumeAfterNestCommand(frameIndex - 1, savedFrames[frameIndex - 1].CommandIndex, match);
                    LeaveOutFrames(savedFrames, frameIndex, ScenarioFrameMoveReason.ScenarioRemoved, match);
                    return match;
                }

                if (TryMatchSavedCommand(database, saved, frameIndex, match)) continue;
                if (match.Problem == null) LeaveOutFrames(savedFrames, frameIndex + 1, ScenarioFrameMoveReason.ParentFrameMoved, match);
                return match;
            }

            match.KeepsPickedChoice = true;
            if (state.CommandPhase == ScenarioCommandPhase.Completed) KeepPickedChoiceWhileItsTargetExists(database, state, match);
            return match;
        }

        private static bool TryMatchSavedCommand(ScenarioDatabase database, ScenarioFrame saved, int frameIndex, SavedFrameMatch match)
        {
            IScenario scenario = database.GetScenario(saved.ScenarioId);
            if (scenario?.Commands == null)
            {
                match.Problem = $"Saved scenario '{saved.ScenarioId}' can't be loaded.";
                return false;
            }

            ScenarioTextIds.Apply(scenario.Commands);
            List<string> fingerprints = scenario.Commands.Select(command => ScenarioCommandFingerprints.Of(command, database)).ToList();
            ScenarioFrame frame = saved.Clone();
            match.CallStack.Add(frame);
            int found = FindSavedCommand(saved, fingerprints);
            if (found >= 0)
            {
                frame.CommandIndex = found;
                if (found != saved.CommandIndex)
                    match.AddMove(frameIndex, saved.ScenarioId, saved.CommandIndex, found, ScenarioFrameMoveReason.CommandFoundAtAnotherIndex);
                return true;
            }

            int earlier = FindLatestEarlierCommand(saved, fingerprints);
            frame.CommandIndex = earlier >= 0 ? earlier + 1 : 0;
            if (IsSavedCommandAfterAnEdit(saved, fingerprints, frame.CommandIndex))
            {
                match.AddMove(frameIndex, saved.ScenarioId, saved.CommandIndex, frame.CommandIndex, ScenarioFrameMoveReason.CommandChanged);
                return true;
            }

            match.AddMove(frameIndex, saved.ScenarioId, saved.CommandIndex, frame.CommandIndex, earlier >= 0
                ? ScenarioFrameMoveReason.ResumedAfterEarlierCommand
                : ScenarioFrameMoveReason.ResumedAtScenarioStart);
            return false;
        }

        private static bool Exists(ScenarioDatabase database, ScenarioFrame frame) =>
            !frame.SavedScenarioReplaced && database.ContainsScenario(frame.ScenarioId);

        private static int LeaveOutFramesAboveTheDeepestSurvivingScenarios(ScenarioDatabase database, List<ScenarioFrame> savedFrames,
            SavedFrameMatch match)
        {
            if (Exists(database, savedFrames[0])) return 0;
            int deepestSurviving = savedFrames.FindLastIndex(frame => Exists(database, frame));
            int firstSurviving = deepestSurviving < 0
                ? savedFrames.Count
                : savedFrames.FindLastIndex(deepestSurviving, frame => !Exists(database, frame)) + 1;
            for (int frameIndex = 0; frameIndex < firstSurviving; frameIndex++)
            {
                ScenarioFrame saved = savedFrames[frameIndex];
                match.AddMove(frameIndex, saved.ScenarioId, saved.CommandIndex, -1, Exists(database, saved)
                    ? ScenarioFrameMoveReason.LeftOutAboveRemovedScenario
                    : ScenarioFrameMoveReason.ScenarioRemoved);
            }

            return firstSurviving;
        }

        private static void KeepPickedChoiceWhileItsTargetExists(ScenarioDatabase database, SequencerState state, SavedFrameMatch match)
        {
            ScenarioFrame top = match.CallStack[match.CallStack.Count - 1];
            int topIndex = state.CallStack.Count - 1;
            int savedCommandIndex = state.CallStack[topIndex].CommandIndex;
            IReadOnlyList<CommandBase> commands = database.GetScenario(top.ScenarioId).Commands;
            string picked = state.PickedChoiceTargetId;
            bool choiceWasEdited = match.HasMove(topIndex, ScenarioFrameMoveReason.CommandChanged);
            bool pickedScenarioExists = database.ContainsScenario(picked) && !state.PickedTargetReplaced;
            if (commands[top.CommandIndex] is CommandChoice choice && !choice.NestsTarget && pickedScenarioExists &&
                (!choiceWasEdited || choice.FindOptionLeadingTo(picked) != null))
            {
                if (choice.FindOptionLeadingTo(picked) == null)
                    match.AddMove(topIndex, top.ScenarioId, savedCommandIndex, top.CommandIndex, ScenarioFrameMoveReason.PickedOptionRemoved);
                return;
            }

            match.KeepsPickedChoice = false;
            match.AddMove(topIndex, top.ScenarioId, savedCommandIndex, top.CommandIndex, ScenarioFrameMoveReason.PickedChoiceAskedAgain);
        }

        private static void LeaveOutFrames(List<ScenarioFrame> savedFrames, int firstFrameIndex, ScenarioFrameMoveReason reason,
            SavedFrameMatch match)
        {
            for (int frameIndex = firstFrameIndex; frameIndex < savedFrames.Count; frameIndex++)
            {
                ScenarioFrame saved = savedFrames[frameIndex];
                match.AddMove(frameIndex, saved.ScenarioId, saved.CommandIndex, -1,
                    frameIndex == firstFrameIndex ? reason : ScenarioFrameMoveReason.ParentFrameMoved);
            }
        }

        private static void ResumeAfterNestCommand(int frameIndex, int savedCommandIndex, SavedFrameMatch match)
        {
            ScenarioFrame frame = match.CallStack[match.CallStack.Count - 1];
            frame.CommandIndex++;
            match.AddMove(frameIndex, frame.ScenarioId, savedCommandIndex, frame.CommandIndex, ScenarioFrameMoveReason.ResumedAfterNestCommand);
        }

        private static int FindSavedCommand(ScenarioFrame saved, List<string> fingerprints)
        {
            List<int> candidates = IndexesOf(saved.CommandFingerprint, fingerprints);
            candidates.RemoveAll(candidate => IsASavedEarlierCommand(saved, fingerprints, candidate) ||
                                              IsASavedLaterCommand(saved, fingerprints, candidate));
            if (candidates.Count == 0) return -1;
            return candidates
                .OrderByDescending(candidate => CountNeighborsInOrder(saved, fingerprints, candidate))
                .ThenBy(candidate => Math.Abs(candidate - saved.CommandIndex))
                .First();
        }

        private static bool IsSavedCommandAfterAnEdit(ScenarioFrame saved, List<string> fingerprints, int commandIndex)
        {
            if (string.IsNullOrEmpty(saved.CommandFingerprint) || commandIndex >= fingerprints.Count) return false;
            if (ScenarioCommandFingerprints.CommandTypeOf(fingerprints[commandIndex]) !=
                ScenarioCommandFingerprints.CommandTypeOf(saved.CommandFingerprint)) return false;
            List<string> after = saved.FingerprintsAfter ?? new List<string>();
            int windowEnd = Math.Min(fingerprints.Count, commandIndex + 1 + after.Count + ScenarioCommandFingerprints.NeighborCount);
            int laterCommandsIfEdited = CountInOrder(after, fingerprints, commandIndex + 1, windowEnd);
            int laterCommandsIfDeleted = CountInOrder(after, fingerprints, commandIndex, windowEnd);
            return laterCommandsIfEdited >= laterCommandsIfDeleted;
        }

        private static int CountNeighborsInOrder(ScenarioFrame saved, List<string> fingerprints, int candidate)
        {
            List<string> before = saved.FingerprintsBefore ?? new List<string>();
            List<string> after = saved.FingerprintsAfter ?? new List<string>();
            int beforeStart = Math.Max(0, candidate - before.Count - ScenarioCommandFingerprints.NeighborCount);
            return CountInOrder(before, fingerprints, beforeStart, candidate) + CountLaterCommandsInOrder(after, fingerprints, candidate + 1);
        }

        private static int CountLaterCommandsInOrder(List<string> after, List<string> fingerprints, int firstIndex)
        {
            int windowEnd = Math.Min(fingerprints.Count, firstIndex + after.Count + ScenarioCommandFingerprints.NeighborCount);
            return CountInOrder(after, fingerprints, firstIndex, windowEnd);
        }

        private static int CountInOrder(List<string> savedNeighbors, List<string> fingerprints, int firstIndex, int endIndex)
        {
            int windowLength = Math.Max(0, endIndex - firstIndex);
            int[,] longest = new int[savedNeighbors.Count + 1, windowLength + 1];
            for (int neighborIndex = 1; neighborIndex <= savedNeighbors.Count; neighborIndex++)
            {
                for (int windowIndex = 1; windowIndex <= windowLength; windowIndex++)
                {
                    longest[neighborIndex, windowIndex] = savedNeighbors[neighborIndex - 1] == fingerprints[firstIndex + windowIndex - 1]
                        ? longest[neighborIndex - 1, windowIndex - 1] + 1
                        : Math.Max(longest[neighborIndex - 1, windowIndex], longest[neighborIndex, windowIndex - 1]);
                }
            }

            return longest[savedNeighbors.Count, windowLength];
        }

        private static bool IsASavedEarlierCommand(ScenarioFrame saved, List<string> fingerprints, int candidate)
        {
            List<string> before = saved.FingerprintsBefore ?? new List<string>();
            List<string> after = saved.FingerprintsAfter ?? new List<string>();
            for (int beforeIndex = 0; beforeIndex < before.Count; beforeIndex++)
            {
                if (before[beforeIndex] != saved.CommandFingerprint) continue;
                List<string> expectedBefore = before.GetRange(0, beforeIndex);
                List<string> expectedAfter = before.Skip(beforeIndex + 1).Concat(after).ToList();
                if (FitsBetterAsANeighbor(before, after, expectedBefore, expectedAfter, fingerprints, candidate)) return true;
            }

            return false;
        }

        private static bool IsASavedLaterCommand(ScenarioFrame saved, List<string> fingerprints, int candidate)
        {
            List<string> before = saved.FingerprintsBefore ?? new List<string>();
            List<string> after = saved.FingerprintsAfter ?? new List<string>();
            for (int afterIndex = 0; afterIndex < after.Count; afterIndex++)
            {
                if (after[afterIndex] != saved.CommandFingerprint) continue;
                List<string> expectedBefore = before.Concat(after.Take(afterIndex)).ToList();
                List<string> expectedAfter = after.Skip(afterIndex + 1).ToList();
                if (FitsBetterAsANeighbor(before, after, expectedBefore, expectedAfter, fingerprints, candidate)) return true;
            }

            return false;
        }

        private static bool FitsBetterAsANeighbor(List<string> before, List<string> after, List<string> neighborBefore,
            List<string> neighborAfter, List<string> fingerprints, int candidate)
        {
            bool fewerUnmatched = CountMissingNeighbors(neighborBefore, neighborAfter, fingerprints, candidate) <
                                  CountMissingNeighbors(before, after, fingerprints, candidate);
            bool fewerEdits = CountNeighborEdits(neighborBefore, neighborAfter, fingerprints, candidate) <
                              CountNeighborEdits(before, after, fingerprints, candidate);
            return fewerUnmatched && fewerEdits;
        }

        private static int CountNeighborEdits(List<string> expectedBefore, List<string> expectedAfter, List<string> fingerprints,
            int candidate)
        {
            int beforeStart = Math.Max(0, candidate - expectedBefore.Count);
            List<string> actualBefore = fingerprints.GetRange(beforeStart, candidate - beforeStart);
            int afterCount = Math.Min(expectedAfter.Count, fingerprints.Count - candidate - 1);
            List<string> actualAfter = fingerprints.GetRange(candidate + 1, Math.Max(0, afterCount));
            return CountEdits(expectedBefore, actualBefore) + CountEdits(expectedAfter, actualAfter);
        }

        private static int CountEdits(List<string> expected, List<string> actual)
        {
            int[,] edits = new int[expected.Count + 1, actual.Count + 1];
            for (int expectedIndex = 0; expectedIndex <= expected.Count; expectedIndex++) edits[expectedIndex, 0] = expectedIndex;
            for (int actualIndex = 0; actualIndex <= actual.Count; actualIndex++) edits[0, actualIndex] = actualIndex;
            for (int expectedIndex = 1; expectedIndex <= expected.Count; expectedIndex++)
            {
                for (int actualIndex = 1; actualIndex <= actual.Count; actualIndex++)
                {
                    int replace = edits[expectedIndex - 1, actualIndex - 1] + (expected[expectedIndex - 1] == actual[actualIndex - 1] ? 0 : 1);
                    int skip = Math.Min(edits[expectedIndex - 1, actualIndex], edits[expectedIndex, actualIndex - 1]) + 1;
                    edits[expectedIndex, actualIndex] = Math.Min(replace, skip);
                }
            }

            return edits[expected.Count, actual.Count];
        }

        private static int CountMissingNeighbors(List<string> expectedBefore, List<string> expectedAfter, List<string> fingerprints,
            int candidate)
        {
            int beforeStart = Math.Max(0, candidate - expectedBefore.Count - ScenarioCommandFingerprints.NeighborCount);
            int matchedBefore = CountInOrder(expectedBefore, fingerprints, beforeStart, candidate);
            int afterEnd = Math.Min(fingerprints.Count, candidate + 1 + expectedAfter.Count + ScenarioCommandFingerprints.NeighborCount);
            int matchedAfter = CountInOrder(expectedAfter, fingerprints, candidate + 1, afterEnd);
            return expectedBefore.Count + expectedAfter.Count - matchedBefore - matchedAfter;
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
