using System;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    internal sealed class TemporaryBlackboardPreset : IDisposable
    {
        private const string PresetPath = "Assets/__TemporaryBlackboardPreset.asset";

        private readonly string _settings;
        private readonly IDisposable _projectValidationSuppression;

        public TemporaryBlackboardPreset(params BlackboardPresetEntry[] entries)
        {
            _settings = EditorJsonUtility.ToJson(ScenarioEngineSettings.instance);
            _projectValidationSuppression = ScenarioBuildValidator.SuppressResourceAndBindingValidationForGeneratedContent();
            ScenarioBlackboardPreset preset = ScriptableObject.CreateInstance<ScenarioBlackboardPreset>();
            preset.Entries.AddRange(entries);
            AssetDatabase.CreateAsset(preset, PresetPath);
            ScenarioEngineSettings.instance.BlackboardPresetPath = PresetPath;
            ScenarioProjectIndex.Invalidate();
        }

        public static TemporaryBlackboardPreset WithGoldAndDoorOpen()
        {
            return new TemporaryBlackboardPreset(
                new BlackboardPresetEntry { Key = "Gold", Type = VariableType.Int },
                new BlackboardPresetEntry { Key = "DoorOpen", Type = VariableType.Bool });
        }

        public void Dispose()
        {
            EditorJsonUtility.FromJsonOverwrite(_settings, ScenarioEngineSettings.instance);
            AssetDatabase.DeleteAsset(PresetPath);
            _projectValidationSuppression.Dispose();
            ScenarioProjectIndex.Invalidate();
        }
    }
}