using System;
using System.Collections.Generic;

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
        public string ScenarioContentHash;
        public int InvocationOrdinal;

        public ScenarioFrame Clone()
        {
            return (ScenarioFrame)MemberwiseClone();
        }
    }

    [Serializable]
    public class SequencerState
    {
        public const int CurrentVersion = 6;

        public int Version = CurrentVersion;
        public string DatabaseIdentity;
        public int SaveCompatibilityVersion;
        public List<ScenarioFrame> CallStack = new List<ScenarioFrame>();

        public string BlackboardSchemaHash;

        /// <summary>
        /// Serialized blackboard state captured at save time via <see cref="ScenarioBlackboard.ToJson"/>.
        /// Applied before the restore fast-forward chain begins so that branch conditions and
        /// all subsequent commands operate on the correct saved variable values.
        /// </summary>
        public string BlackboardJson;

        /// <summary>
        /// Decisions selected before this snapshot, including the source content hash
        /// captured at selection time even when that scenario has exited.
        /// </summary>
        public List<ScenarioDecision> DecisionHistory = new List<ScenarioDecision>();

        /// <summary>random() generator state at save time, so a loaded game continues the same sequence (version 6).</summary>
        public uint RandomState;

        public string StageJson;

        public ScenarioCommandPhase CommandPhase = ScenarioCommandPhase.Active;
    }
}