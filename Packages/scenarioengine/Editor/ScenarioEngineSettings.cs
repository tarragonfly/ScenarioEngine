using System.Collections.Generic;
using System.IO;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    [FilePath("ProjectSettings/ScenarioEngineSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    public class ScenarioEngineSettings : ScriptableSingleton<ScenarioEngineSettings>
    {
        [Tooltip("Folder scanned for SoScenario assets.")]
        public string SoScenariosRootPath = "Assets/Scenarios/SoScenarios";

        [Tooltip("Folder scanned for .scn text scenarios.")]
        public string TextScenariosRootPath = "Assets/Scenarios/Text";

        [Tooltip("The generated scenario database the runner plays from.")]
        public string ScenarioDatabasePath = "Assets/Scenarios/Database/_ScenarioDatabase.asset";

        [Tooltip("The blackboard preset that declares the variables scenarios may use.")]
        public string BlackboardPresetPath = "Assets/Scenarios/Database/_DefaultBlackboardPreset.asset";

        [Tooltip("The asset holding every character, their shared defaults and the stage slots.")]
        public string CharactersAssetPath = "Assets/Scenarios/Characters.asset";

        [Tooltip("Prefab with a ScenarioRunner that Logic Preview instantiates. Empty: the preview adds a runner with no command preparer.")]
        public string RunnerPrefabPath = string.Empty;

        [Tooltip("PanelSettings asset Logic Preview draws its dialogue box with. Empty: the asset that comes with Scenario Engine.")]
        public string PreviewPanelSettingsPath = string.Empty;

        [Tooltip("What entering Play Mode does about scenario validation errors: block on them, log them and enter, or skip validation.")]
        public ScenarioPlayModeValidation PlayModeValidation;

        public void Save() => Save(true);

        public static bool IsSetUpInProject =>
            File.Exists(GetFilePath()) || AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(instance.ScenarioDatabasePath) != null;

        [SettingsProvider]
        public static SettingsProvider CreateSettingsProvider()
        {
            return new SettingsProvider("Project/Scenario Engine", SettingsScope.Project)
            {
                label = "Scenario Engine",
                guiHandler = _ =>
                {
                    EditorGUILayout.Space(4);
                    EditorGUILayout.HelpBox(
                        "Scenario Engine's paths, characters and stage slots are edited in its own configuration window.",
                        MessageType.None);
                    if (GUILayout.Button("Open Configuration", GUILayout.Width(160))) ScenarioEngineConfigWindow.Open();
                },
                keywords = new HashSet<string>(new[]
                {
                    "Scenario", "Engine", "Dialogue", "Character", "Speaker", "Stage", "Slot", "Database", "Path"
                })
            };
        }
    }
}