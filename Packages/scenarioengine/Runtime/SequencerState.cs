using System;
using System.Collections.Generic;

using Object = UnityEngine.Object;

namespace ScenarioEngine
{
    public enum ScenarioCommandPhase
    {
        Active,
        Completed,
    }

    public enum ScenarioCaptureStatus
    {
        Captured,
        NotSaveableNow,
        Cancelled,
    }

    public sealed class ScenarioStateCaptureResult
    {
        public ScenarioCaptureStatus Status { get; }
        public SequencerState State { get; }
        public string Message { get; }

        internal ScenarioStateCaptureResult(ScenarioCaptureStatus status, SequencerState state, string message)
        {
            Status = status;
            State = state;
            Message = message;
        }
    }

    [Serializable]
    public class ScenarioFrame
    {
        public string ScenarioId;
        public int CommandIndex;
        public int InvocationOrdinal;
        public string ScenarioAssetGuid;
        public string CommandFingerprint;
        public List<string> FingerprintsBefore = new List<string>();
        public List<string> FingerprintsAfter = new List<string>();

        [NonSerialized] internal bool SavedScenarioReplaced;

        public ScenarioFrame Clone()
        {
            ScenarioFrame copy = (ScenarioFrame)MemberwiseClone();
            copy.FingerprintsBefore = FingerprintsBefore == null ? new List<string>() : new List<string>(FingerprintsBefore);
            copy.FingerprintsAfter = FingerprintsAfter == null ? new List<string>() : new List<string>(FingerprintsAfter);
            return copy;
        }
    }

    [Serializable]
    public class ScenarioInvocationCount
    {
        public string ScenarioId;
        public int Count;

        public ScenarioInvocationCount Clone()
        {
            return (ScenarioInvocationCount)MemberwiseClone();
        }
    }

    [Serializable]
    public class SavedSceneEffect
    {
        public string CommandTypeName;
        public string Key;
        public string Data;
        public string BaselineData;
        public long FirstWrite;

        [NonSerialized] internal Object Target;
        [NonSerialized] internal bool TracksTarget;
        [NonSerialized] internal bool ChangedScene;
        [NonSerialized] internal bool AwaitsRevert;

        internal bool TargetWasDestroyed => TracksTarget && Target == null;

        public SavedSceneEffect Clone()
        {
            SavedSceneEffect copy = (SavedSceneEffect)MemberwiseClone();
            copy.Target = null;
            copy.TracksTarget = false;
            copy.ChangedScene = false;
            copy.AwaitsRevert = false;
            return copy;
        }
    }

    [Serializable]
    public class SequencerState
    {
        public string EngineVersion;
        public string OldestEngineVersionThatLoads;
        public string GameVersion;
        public string OldestGameVersionThatLoads;
        public string DatabaseIdentity;
        public List<ScenarioFrame> CallStack = new List<ScenarioFrame>();
        public List<ScenarioInvocationCount> InvocationCounts = new List<ScenarioInvocationCount>();

        public string BlackboardJson;
        public List<ScenarioDecision> DecisionHistory = new List<ScenarioDecision>();
        public uint RandomState;
        public string StageJson;
        public List<SavedSceneEffect> SceneEffects = new List<SavedSceneEffect>();

        public ScenarioCommandPhase CommandPhase = ScenarioCommandPhase.Active;
        public string PickedChoiceTargetId;
        public string PickedChoiceTargetAssetGuid;
        public List<RenamedScenario> SeenRenames;

        [NonSerialized] internal bool PickedTargetReplaced;

        public string ToJson() => SaveFormatUpgrades.Write(this);

        public static bool TryReadJson(string json, out SequencerState state, out string error) =>
            SaveFormatUpgrades.TryRead(json, ScenarioEngineRelease.Version, SaveFormatUpgrades.All, out state, out error);

        public SequencerState Clone()
        {
            SequencerState copy = (SequencerState)MemberwiseClone();
            copy.CallStack = CallStack?.ConvertAll(frame => frame?.Clone());
            copy.InvocationCounts = InvocationCounts?.ConvertAll(count => count?.Clone());
            copy.DecisionHistory = DecisionHistory?.ConvertAll(decision => decision?.Clone());
            copy.SceneEffects = SceneEffects?.ConvertAll(effect => effect?.Clone());
            copy.SeenRenames = SeenRenames?.ConvertAll(rename => rename?.Clone());
            return copy;
        }
    }
}