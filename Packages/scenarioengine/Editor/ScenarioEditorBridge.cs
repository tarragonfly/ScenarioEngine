using UnityEditor;

namespace ScenarioEngine.Editor
{
    [InitializeOnLoad]
    internal static class ScenarioEditorBridge
    {
        static ScenarioEditorBridge()
        {
            CommandBase.RegisterEditorProviders(
                () => ScenarioDebugSettings.BuildSoScenarioChoices(),
                () => ScenarioDebugSettings.BuildTextScenarioChoices(),
                () => ScenarioCharacterCatalog.BuildCharacterChoices(),
                () => ScenarioEditorWindow.ShowTechnicalDetails);
            CommandVoice.RegisterVoiceKeyChoices(ScenarioVoiceKeyChoices.Build);
            CharacterLook.RegisterPoseIdChoices(ScenarioCharacterCatalog.BuildPoseIdChoices);
            ScenarioCondition.RegisterBlackboardKeyDropdown(() => ScenarioDebugSettings.BuildBlackboardKeyChoices());
            ScenarioStarter.RegisterEditorOverrides(
                () => ScenarioPreviewLifecycle.IsLogicPreviewLoaded,
                () => ScenarioDebugSettings.IsEnabled ? ScenarioDebugSettings.EntryScenarioId : null);
        }
    }
}