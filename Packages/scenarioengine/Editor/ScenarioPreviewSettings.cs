using System;
using System.Collections.Generic;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    public static class ScenarioPreviewSettings
    {
        private const string PreviewStartPendingKey = "ScenarioEditor.PreviewStartPending";
        private const string OverridesKeyPrefix = "ScenarioEditor.PreviewOverrides.";
        private const string DecisionsKeyPrefix = "ScenarioEditor.PreviewDecisions.";
        private const string RandomSeedKeyPrefix = "ScenarioEditor.PreviewRandomSeed.";

        public const uint DefaultRandomSeed = ScenarioRunOptions.DefaultPreviewRandomSeed;
        private static readonly Dictionary<string, List<ScenarioPreviewDecision>> s_workingDecisions =
            new Dictionary<string, List<ScenarioPreviewDecision>>(StringComparer.Ordinal);

        [Serializable]
        public sealed class VariableOverride
        {
            public string Key;
            public string Value;
            public VariableType Type;
        }

        [Serializable]
        private sealed class OverrideCollection
        {
            public List<VariableOverride> Values = new List<VariableOverride>();
        }

        [Serializable]
        private sealed class DecisionCollection
        {
            public List<ScenarioPreviewDecision> Values = new List<ScenarioPreviewDecision>();
        }

        public static List<ScenarioPreviewDecision> GetDecisions(string scenarioId, bool workingBuffer)
        {
            string key = ProjectEditorPrefs.Key(DecisionsKeyPrefix, scenarioId);
            if (workingBuffer && s_workingDecisions.TryGetValue(key, out List<ScenarioPreviewDecision> working))
                return working.ConvertAll(value => value.Clone());
            string json = EditorPrefs.GetString(key, string.Empty);
            DecisionCollection saved = string.IsNullOrEmpty(json) ? null : UnityEngine.JsonUtility.FromJson<DecisionCollection>(json);
            return saved?.Values ?? new List<ScenarioPreviewDecision>();
        }

        public static void SetDecisions(string scenarioId, bool workingBuffer, List<ScenarioPreviewDecision> decisions)
        {
            string key = ProjectEditorPrefs.Key(DecisionsKeyPrefix, scenarioId);
            if (workingBuffer)
            {
                s_workingDecisions[key] = decisions.ConvertAll(value => value.Clone());
                return;
            }
            EditorPrefs.SetString(key, UnityEngine.JsonUtility.ToJson(new DecisionCollection { Values = decisions }));
        }

        public static bool IsPreviewStartPending => SessionState.GetBool(PreviewStartPendingKey, false);

        public static void MarkPreviewStartPending()
        {
            SessionState.SetBool(PreviewStartPendingKey, true);
        }

        public static void ClearPreviewStartPending()
        {
            SessionState.EraseBool(PreviewStartPendingKey);
        }

        public static List<VariableOverride> GetOverrides(string scenarioId)
        {
            string json = EditorPrefs.GetString(GetOverridesKey(scenarioId), string.Empty);
            OverrideCollection collection = string.IsNullOrWhiteSpace(json)
                ? null
                : UnityEngine.JsonUtility.FromJson<OverrideCollection>(json);
            List<VariableOverride> result = new List<VariableOverride>();
            if (collection?.Values == null) return result;
            for (int overrideIndex = 0; overrideIndex < collection.Values.Count; overrideIndex++)
            {
                VariableOverride value = collection.Values[overrideIndex];
                if (value == null) continue;
                result.Add(new VariableOverride {Key = value.Key, Value = value.Value, Type = value.Type});
            }

            return result;
        }

        public static void SetOverrides(string scenarioId, List<VariableOverride> overrides)
        {
            OverrideCollection collection = new OverrideCollection {Values = overrides ?? new List<VariableOverride>()};
            EditorPrefs.SetString(GetOverridesKey(scenarioId), UnityEngine.JsonUtility.ToJson(collection));
        }

        public static uint GetRandomSeed(string scenarioId)
        {
            string text = EditorPrefs.GetString(ProjectEditorPrefs.Key(RandomSeedKeyPrefix, scenarioId), string.Empty);
            return uint.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                out uint seed) ? seed : DefaultRandomSeed;
        }

        public static void SetRandomSeed(string scenarioId, uint seed)
        {
            EditorPrefs.SetString(ProjectEditorPrefs.Key(RandomSeedKeyPrefix, scenarioId),
                seed.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        private static string GetOverridesKey(string scenarioId)
        {
            return ProjectEditorPrefs.Key(OverridesKeyPrefix, string.IsNullOrWhiteSpace(scenarioId) ? "(none)" : scenarioId);
        }
    }
}