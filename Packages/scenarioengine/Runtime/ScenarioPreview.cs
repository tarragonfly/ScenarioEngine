using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    public enum ScenarioRunStatus
    {
        Completed,
        Cancelled,
        Failed,
        Replaced,
        PreviewSetupBlocked,
        StartOver,
    }

    [Serializable]
    public sealed class ScenarioRunResult
    {
        public string RunId;
        public string RootScenarioId;
        public string LastScenarioId;
        public int CommandIndex = -1;
        public string ExecutionMode;
        public ScenarioRunStatus Status;
        public string Message;
        public string ExceptionDetails;
        public List<ScenarioMovedFrame> MovedFrames = new List<ScenarioMovedFrame>();
        public List<ScenarioResetVariable> ResetVariables = new List<ScenarioResetVariable>();
        public List<string> DiscardedVariables = new List<string>();
    }

    [Serializable]
    public sealed class ScenarioResetVariable
    {
        public string Key;
        public VariableType SavedType;
        public VariableType CurrentType;

        public override string ToString() =>
            $"Saved variable '{Key}' was {VariableTypes.Name(SavedType)} and is now {VariableTypes.Name(CurrentType)}. It takes its preset default, or stays unset without a preset entry.";
    }

    public enum ScenarioFrameMoveReason
    {
        CommandFoundAtAnotherIndex,
        CommandChanged,
        ResumedAfterEarlierCommand,
        ResumedAtScenarioStart,
        ResumedAfterNestCommand,
        PickedOptionRemoved,
        PickedChoiceAskedAgain,
        ScenarioRemoved,
        LeftOutAboveRemovedScenario,
        NoLongerANestTarget,
        ParentFrameMoved,
    }

    [Serializable]
    public sealed class ScenarioMovedFrame
    {
        public string ScenarioId;
        public int SavedCommandIndex;
        public int CommandIndex = -1;
        public ScenarioFrameMoveReason Reason;

        public override string ToString()
        {
            string resumes = CommandIndex < 0 ? "is no longer resumed" : $"resumes at step {CommandIndex + 1}";
            return $"Saved frame '{ScenarioId}' step {SavedCommandIndex + 1} {resumes}: {Reason}.";
        }
    }

    [Serializable]
    public sealed class ScenarioVariableOverride
    {
        public string Key;
        public string Value;
        public VariableType Type;

        public bool ApplyTo(ScenarioBlackboard blackboard)
        {
            if (blackboard == null || string.IsNullOrWhiteSpace(Key)) return false;
            if (!VariableTypes.TryParseText(Type, Value, out object value)) return false;
            blackboard.Set(Key, value);
            return true;
        }
    }

    /// <summary>Controls an explicit scenario run, primarily for Play Mode previews.</summary>
    public sealed class ScenarioRunOptions
    {
        /// <summary>random() seed for preview runs that do not choose one, so replaying a setup repeats its rolls.</summary>
        public const uint DefaultPreviewRandomSeed = 1u;

        public int StartCommandIndex;
        public ScenarioPreviewStartMode PreviewStartMode;
        public string SourceRevisionHash;
        public readonly List<ScenarioPreviewDecision> PreviewDecisions = new List<ScenarioPreviewDecision>();
        public bool ResetBlackboard;
        public bool ApplyDefaultPreset;
        public bool RecordTrace = true;
        public bool AllowHeadlessFallback;
        public bool AllowMissingCharacterStage;
        public readonly List<ScenarioVariableOverride> VariableOverrides = new List<ScenarioVariableOverride>();

        /// <summary>
        /// Seed for random() in this run. Null picks a fresh seed. Previews pass the Test tab's seed so replaying
        /// the same setup rolls the same numbers.
        /// </summary>
        public uint? RandomSeed;

        public static ScenarioRunOptions CreatePreview(int startCommandIndex)
        {
            return new ScenarioRunOptions
            {
                StartCommandIndex = Math.Max(0, startCommandIndex),
                ResetBlackboard = true,
                ApplyDefaultPreset = true,
                RecordTrace = true,
                RandomSeed = DefaultPreviewRandomSeed,
            };
        }
    }

    public enum ScenarioPreviewStartMode
    {
        StartCleanAtSelection,
        ReplaySetupToSelection,
    }

    [Serializable]
    public sealed class ScenarioPreviewDecision
    {
        public string RootScenarioId;
        public string RootRevisionHash;
        public string ScenarioId;
        public string SourceRevisionHash;
        public int InvocationOrdinal;
        public int CommandIndex;
        public string SetupStateHash;
        /// <summary>Authored choice ID; empty for an unnamed option, which is matched by <see cref="OptionIndex"/>.</summary>
        public string ChoiceId;
        public int OptionIndex;
        public string TargetScenarioId;
        public ScenarioTargetType TargetType;

        public ScenarioPreviewDecision Clone() => (ScenarioPreviewDecision)MemberwiseClone();
    }

    [Serializable]
    public sealed class ScenarioPreviewChoiceOption
    {
        public string ChoiceId;
        /// <summary>Position of the option in its choice command, including hidden options.</summary>
        public int OptionIndex;
        public string Label;
        public string TargetScenarioId;
        public ScenarioTargetType TargetType;
        public bool IsEnabled;
        public string UnavailableReason;
    }

    /// <summary>A detached question retained for the scenario editor window, never a live UI callback.</summary>
    [Serializable]
    public sealed class ScenarioPreviewChoice
    {
        public ScenarioPreviewDecision Location;
        public string Message;
        public readonly List<ScenarioPreviewChoiceOption> Options = new List<ScenarioPreviewChoiceOption>();
    }

    public enum ScenarioTraceEventKind
    {
        CommandStarted,
        CommandCompleted,
        CommandFailed,
        ConditionEvaluated,
        BranchSelected,
        ChoiceSelected,
        VariableChanged,
        ScenarioStarted,
        ScenarioCompleted,
        PreviewSetupSkipped,
        PreviewSetupBlocked,
        PreviewSetupCompleted,
    }

    [Serializable]
    public sealed class ScenarioTraceEvent
    {
        public string RunId;
        public int Sequence;
        public ScenarioTraceEventKind Kind;
        public string ScenarioId;
        public int CommandIndex;
        public string Message;
        public ScenarioConditionGroupEvaluation ConditionEvaluation;
        public ScenarioDecision Decision;
    }

    [Serializable]
    public sealed class ScenarioDecision
    {
        public string ScenarioId;
        public int InvocationOrdinal;
        public int CommandIndex;
        public int VisitOrdinal;
        public string ChoiceId;
        public int SelectedIndex;
        public string TargetScenarioId;

        [NonSerialized] internal bool SavedScenarioReplaced;

        public ScenarioDecision Clone()
        {
            return (ScenarioDecision)MemberwiseClone();
        }
    }
}