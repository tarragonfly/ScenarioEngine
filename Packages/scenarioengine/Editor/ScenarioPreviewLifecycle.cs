using UnityEditor;
using UnityEditor.SceneManagement;

using UnityEngine;
using UnityEngine.SceneManagement;

namespace ScenarioEngine.Editor
{
    [InitializeOnLoad]
    public static class ScenarioPreviewLifecycle
    {
        internal const string PreviewSceneName = "__ScenarioPreview";
        private const string PreviewSceneNameKey = "ScenarioEditor.PreviewSceneName";

        static ScenarioPreviewLifecycle()
        {
            EditorApplication.playModeStateChanged += HandlePlayModeStateChanged;
            EditorApplication.delayCall += CloseStalePreviewScene;
        }

        public static void Track(Scene scene)
        {
            SessionState.SetString(PreviewSceneNameKey, scene.name);
        }

        public static bool IsLogicPreviewLoaded => FindPreviewHost(SceneManager.GetSceneByName(PreviewSceneName)) != null;

        /// <summary>The preview host in a loaded scene, or null when the scene holds none.</summary>
        internal static ScenarioPreviewHost FindPreviewHost(Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded) return null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                ScenarioPreviewHost host = root.GetComponentInChildren<ScenarioPreviewHost>(true);
                if (host != null) return host;
            }

            return null;
        }

        public static void ClosePreviewScene()
        {
            string name = SessionState.GetString(PreviewSceneNameKey, string.Empty);
            for (int sceneIndex = SceneManager.sceneCount - 1; sceneIndex >= 0; sceneIndex--)
            {
                Scene scene = SceneManager.GetSceneAt(sceneIndex);
                if (!IsPreviewScene(scene, name)) continue;
                EditorSceneManager.CloseScene(scene, true);
            }

            SessionState.EraseString(PreviewSceneNameKey);
            ScenarioPreviewSettings.ClearPreviewStartPending();
            ScenarioRuntimeTraceBridge.ClearPreviewRunner();
        }

        private static void CloseStalePreviewScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            ClosePreviewScene();
        }

        private static bool IsPreviewScene(Scene scene, string trackedName)
        {
            if (!scene.isLoaded) return false;
            if (!string.IsNullOrWhiteSpace(trackedName) && scene.name == trackedName) return true;
            return FindPreviewHost(scene) != null;
        }

        private static void HandlePlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode) ClosePreviewScene();
            if (state == PlayModeStateChange.EnteredPlayMode) ScenarioPreviewSettings.ClearPreviewStartPending();
            if (state == PlayModeStateChange.ExitingPlayMode) ScenarioRuntimeTraceBridge.ClearPreviewRunner();
        }
    }
}