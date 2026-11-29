using System;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal enum VoiceOverTab
    {
        MissingClips,
        NewClips,
        UnusedClips,
        Coverage,
    }

    internal enum VoiceOverRowKind
    {
        LineWithoutClip,
        LineWithoutKey,
        KeptVoiceWithoutClip,
        TextChanged,
        RelinkReview,
        NewClip,
        UnusedEntry,
        ScenarioCoverage,
        SpeakerCoverage,
        LoadTypeFinding,
    }

    internal sealed class VoiceOverRow
    {
        public VoiceOverRowKind Kind;
        public string ScenarioId;
        public string AssetPath;
        public bool IsTextScenario;
        public int Step = -1;
        public int SourceLine;
        public string Speaker;
        public string Key;
        public string Text;
        public string LinkedText;
        public AudioClip Clip;
        public string ClipPath;
        public string Title;
        public string NextStep;
        public string SuggestedKey;
        public ScenarioVoiceLine MatchingLine;
        public bool HasInvalidFileName;
        public bool HasDuplicateFileName;
        public DateTime ClipCreatedUtc;
        public int LinesNeedingVoice;
        public int LinesWithClip;
        public ScenarioVoiceLine Line;

        public int LineNumber => Step < 0 ? 0 : ScenarioVoiceKeys.LineNumber(SourceLine, Step);

        public VoiceOverTab Tab => Kind switch
        {
            VoiceOverRowKind.NewClip => VoiceOverTab.NewClips,
            VoiceOverRowKind.UnusedEntry => VoiceOverTab.UnusedClips,
            VoiceOverRowKind.ScenarioCoverage or VoiceOverRowKind.SpeakerCoverage or VoiceOverRowKind.LoadTypeFinding => VoiceOverTab.Coverage,
            _ => VoiceOverTab.MissingClips,
        };

        public string CoverageText => $"{LinesWithClip} of {LinesNeedingVoice} lines voiced, {Percent(LinesWithClip, LinesNeedingVoice)}%";

        public static int Percent(int part, int whole) => whole == 0 ? 100 : (int)Math.Floor(100.0 * part / whole);
    }
}
