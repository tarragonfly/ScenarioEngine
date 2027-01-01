using System;
using System.Collections.Generic;
using System.Linq;

using static ScenarioEngine.ScenarioCheck;

namespace ScenarioEngine
{
    public sealed class ScenarioMigratingSave
    {
        private readonly SequencerState _state;
        private readonly ScenarioDatabase _database;

        internal ScenarioMigratingSave(SequencerState state, ScenarioDatabase database, ScenarioBlackboard blackboard)
        {
            _state = state;
            _database = database;
            SavedGameVersion = state.GameVersion;
            Blackboard = blackboard;
        }

        public string SavedGameVersion { get; }

        public ScenarioBlackboard Blackboard { get; }

        public void RenameVariable(string oldKey, string newKey)
        {
            if (string.IsNullOrEmpty(oldKey) || string.IsNullOrEmpty(newKey))
                throw new ArgumentException("Both variable keys must be set.");
            if (oldKey == newKey || !Blackboard.Variables.TryGetValue(oldKey, out object value)) return;

            bool written = Blackboard.WrittenKeys.Contains(oldKey);
            Blackboard.Remove(oldKey);
            if (written) Blackboard.Set(newKey, value);
            else Blackboard.SetDefault(newKey, value);
        }

        public void MapScenarioId(string oldId, string newId)
        {
            if (string.IsNullOrEmpty(oldId) || string.IsNullOrEmpty(newId))
                throw new ArgumentException("Both scenario IDs must be set.");
            if (oldId == newId) return;

            string newAssetGuid = _database == null ? null : _database.FindScenarioAssetGuid(newId);
            List<ScenarioFrame> callStack = _state.CallStack ?? new List<ScenarioFrame>();
            bool newIdHasAFrame = callStack.Exists(frame => frame != null && frame.ScenarioId == newId);
            foreach (ScenarioFrame frame in callStack)
                if (frame != null) MapFrame(frame, oldId, newId, newAssetGuid, newIdHasAFrame);

            MergeInvocationCount(oldId, newId);
            MapDecisions(oldId, newId);
            if (_state.PickedChoiceTargetId != oldId) return;
            _state.PickedChoiceTargetId = newId;
            _state.PickedChoiceTargetAssetGuid = newAssetGuid;
            _state.PickedTargetReplaced = false;
        }

        private void MapFrame(ScenarioFrame frame, string oldId, string newId, string newAssetGuid, bool newIdHasAFrame)
        {
            if (frame.ScenarioId == oldId && newIdHasAFrame) frame.SavedScenarioReplaced = true;
            else if (frame.ScenarioId == oldId)
            {
                frame.ScenarioId = newId;
                frame.ScenarioAssetGuid = newAssetGuid;
                frame.SavedScenarioReplaced = false;
            }

            string MapFingerprint(string fingerprint) =>
                ScenarioCommandFingerprints.MapScenarioIdToCatalog(fingerprint, oldId, newId, _database);

            frame.CommandFingerprint = MapFingerprint(frame.CommandFingerprint);
            frame.FingerprintsBefore = frame.FingerprintsBefore?.ConvertAll(MapFingerprint);
            frame.FingerprintsAfter = frame.FingerprintsAfter?.ConvertAll(MapFingerprint);
        }

        private void MapDecisions(string oldId, string newId)
        {
            foreach (ScenarioDecision decision in _state.DecisionHistory ?? new List<ScenarioDecision>())
            {
                if (decision == null) continue;
                if (decision.ScenarioId == oldId)
                {
                    decision.ScenarioId = newId;
                    decision.SavedScenarioReplaced = false;
                }

                if (decision.TargetScenarioId == oldId) decision.TargetScenarioId = newId;
            }
        }

        private void MergeInvocationCount(string oldId, string newId)
        {
            List<ScenarioInvocationCount> counts = _state.InvocationCounts;
            ScenarioInvocationCount oldCount = counts?.Find(count => count != null && count.ScenarioId == oldId);
            if (oldCount == null) return;

            ScenarioInvocationCount newCount = counts.Find(count => count != null && count.ScenarioId == newId);
            if (newCount == null)
            {
                oldCount.ScenarioId = newId;
                return;
            }

            newCount.Count = Math.Max(newCount.Count, oldCount.Count);
            counts.Remove(oldCount);
        }
    }

    internal sealed class GameSaveMigrations
    {
        private readonly List<Step> _steps = new List<Step>();

        public void Add(string gameVersion, bool isCompatible, Action<ScenarioMigratingSave> migrate)
        {
            if (!ReleaseVersion.TryParse(gameVersion, out ReleaseVersion version))
                throw new ArgumentException(ReleaseVersion.NotAReleaseVersionMessage("Game version", gameVersion), nameof(gameVersion));
            if (migrate == null) throw new ArgumentNullException(nameof(migrate));
            if (_steps.Exists(step => step.Version.CompareTo(version) == 0))
                throw new ArgumentException($"A save migration for game version {gameVersion} is already registered.", nameof(gameVersion));

            _steps.Add(new Step(gameVersion, version, isCompatible, migrate));
            _steps.Sort((left, right) => left.Version.CompareTo(right.Version));
        }

        public string FindOldestGameVersionThatLoads(ReleaseVersion current) =>
            _steps.FindLast(step => !step.IsCompatible && step.Version <= current)?.VersionText;

        public bool TryMigrate(SequencerState state, string currentGameVersion, ScenarioDatabase database, out string error)
        {
            if (!ReleaseVersion.TryParse(currentGameVersion, out ReleaseVersion current))
                return Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("Game version", currentGameVersion));
            if (!ReleaseVersion.TryParse(state.GameVersion, out ReleaseVersion saved))
                return Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("The save's game version", state.GameVersion));

            if (saved > current) return TryAcceptNewerSave(state, currentGameVersion, current, out error);

            List<Step> needed = _steps.FindAll(step => step.Version > saved && step.Version <= current);
            if (needed.Count > 0 && !TryRunSteps(state, needed, database, out error)) return false;

            state.GameVersion = currentGameVersion;
            error = null;
            return true;
        }

        private static bool TryAcceptNewerSave(SequencerState state, string currentGameVersion, ReleaseVersion current, out string error)
        {
            error = null;
            string oldestText = state.OldestGameVersionThatLoads;
            if (string.IsNullOrEmpty(oldestText)) return true;
            if (!ReleaseVersion.TryParse(oldestText, out ReleaseVersion oldest))
                return Fail(out error, ReleaseVersion.NotAReleaseVersionMessage("The save's oldest game version", oldestText));
            if (oldest > current)
                return Fail(out error, $"This save needs game version {oldestText} or later. This is version {currentGameVersion}.");
            return true;
        }

        private static bool TryRunSteps(SequencerState state, List<Step> steps, ScenarioDatabase database, out string error)
        {
            ScenarioBlackboard blackboard = new ScenarioBlackboard();
            if (!blackboard.TryLoadFromJson(state.BlackboardJson, true, out _))
                return Fail(out error, "Save state contains malformed blackboard JSON.");

            ScenarioMigratingSave save = new ScenarioMigratingSave(state, database, blackboard);
            foreach (Step step in steps)
            {
                try
                {
                    step.Migrate(save);
                }
                catch (Exception exception)
                {
                    return Fail(out error, $"The save migration to game version {step.VersionText} failed: {exception.Message}");
                }
            }

            state.BlackboardJson = blackboard.ToJson();
            error = null;
            return true;
        }

        private sealed class Step
        {
            public Step(string versionText, ReleaseVersion version, bool isCompatible, Action<ScenarioMigratingSave> migrate)
            {
                VersionText = versionText;
                Version = version;
                IsCompatible = isCompatible;
                Migrate = migrate;
            }

            public string VersionText { get; }
            public ReleaseVersion Version { get; }
            public bool IsCompatible { get; }
            public Action<ScenarioMigratingSave> Migrate { get; }
        }
    }
}
