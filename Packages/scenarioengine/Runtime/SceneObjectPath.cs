using System;
using System.Collections.Generic;
using System.Text;

using UnityEngine;
using UnityEngine.SceneManagement;

using Object = UnityEngine.Object;

namespace ScenarioEngine
{
    public static class SceneObjectPath
    {
        private const string DontDestroyOnLoadSceneName = "DontDestroyOnLoad";

        public static bool TryWrite(Transform target, out string path, out string problem)
        {
            path = null;
            if (target == null || !target.gameObject.scene.IsValid())
            {
                problem = "it is not an object in a loaded scene.";
                return false;
            }

            Scene scene = target.gameObject.scene;
            int sameSceneCount = CountLoadedScenes(SceneIdentity(scene), out _);
            if (sameSceneCount > 1)
            {
                problem = $"{sameSceneCount} loaded scenes are '{SceneIdentity(scene)}'.";
                return false;
            }

            List<string> segments = new List<string>();
            for (Transform current = target; current != null; current = current.parent)
            {
                IReadOnlyList<Transform> siblings = current.parent == null ? RootTransforms(current.gameObject.scene) : Children(current.parent);
                int sameNameCount = CountNamed(siblings, current.name, out _);
                if (sameNameCount > 1)
                {
                    problem = $"{sameNameCount} objects named '{current.name}' share its path. Give it a unique name.";
                    return false;
                }

                segments.Add(Escape(current.name));
            }

            segments.Add(Escape(SceneIdentity(scene)));
            segments.Reverse();
            path = string.Join("/", segments);
            problem = null;
            return true;
        }

        public static bool TryFind(string path, out Transform target, out string problem)
        {
            target = null;
            List<string> segments = SplitPath(path);
            if (segments == null || segments.Count < 2)
            {
                problem = $"'{path}' is not a scene object path.";
                return false;
            }

            if (!TryFindLoadedScene(segments[0], out Scene scene, out problem)) return false;

            IReadOnlyList<Transform> candidates = RootTransforms(scene);
            for (int index = 1; index < segments.Count; index++)
            {
                int sameNameCount = CountNamed(candidates, segments[index], out Transform match);
                if (sameNameCount != 1)
                {
                    problem = sameNameCount == 0
                        ? $"'{path}': no object named '{segments[index]}' was found."
                        : $"'{path}': {sameNameCount} objects are named '{segments[index]}'.";
                    target = null;
                    return false;
                }

                target = match;
                candidates = Children(match);
            }

            problem = null;
            return true;
        }

        private static int CountNamed(IReadOnlyList<Transform> candidates, string name, out Transform firstMatch)
        {
            firstMatch = null;
            int count = 0;
            foreach (Transform candidate in candidates)
            {
                if (!string.Equals(candidate.name, name, StringComparison.Ordinal)) continue;
                if (count == 0) firstMatch = candidate;
                count++;
            }

            return count;
        }

        public static string SceneIdentity(Scene scene) => string.IsNullOrEmpty(scene.path) ? scene.name : scene.path;

        private static int CountLoadedScenes(string sceneIdentity, out Scene scene)
        {
            scene = default;
            int matches = 0;
            for (int index = 0; index < SceneManager.sceneCount; index++)
            {
                Scene loaded = SceneManager.GetSceneAt(index);
                if (!loaded.isLoaded || !string.Equals(SceneIdentity(loaded), sceneIdentity, StringComparison.Ordinal)) continue;
                scene = loaded;
                matches++;
            }

            return matches;
        }

        private static bool TryFindLoadedScene(string sceneIdentity, out Scene scene, out string problem)
        {
            int matches = CountLoadedScenes(sceneIdentity, out scene);
            if (matches == 0 && sceneIdentity == DontDestroyOnLoadSceneName && Application.isPlaying)
            {
                scene = DontDestroyOnLoadScene();
                matches = 1;
            }

            problem = matches switch
            {
                0 => $"the scene '{sceneIdentity}' is not loaded.",
                1 => null,
                _ => $"{matches} loaded scenes are '{sceneIdentity}'.",
            };
            return problem == null;
        }

        private static Scene DontDestroyOnLoadScene()
        {
            GameObject probe = new GameObject("Scene Object Path Probe");
            Object.DontDestroyOnLoad(probe);
            Scene scene = probe.scene;
            Object.DestroyImmediate(probe);
            return scene;
        }

        private static IReadOnlyList<Transform> RootTransforms(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            List<Transform> transforms = new List<Transform>(roots.Length);
            foreach (GameObject root in roots)
                if (root != null) transforms.Add(root.transform);
            return transforms;
        }

        private static IReadOnlyList<Transform> Children(Transform parent)
        {
            List<Transform> children = new List<Transform>(parent.childCount);
            for (int index = 0; index < parent.childCount; index++) children.Add(parent.GetChild(index));
            return children;
        }

        private static string Escape(string name)
        {
            return (name ?? string.Empty).Replace("\\", "\\\\").Replace("/", "\\/");
        }

        private static List<string> SplitPath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            List<string> segments = new List<string>();
            StringBuilder current = new StringBuilder();
            for (int index = 0; index < path.Length; index++)
            {
                char character = path[index];
                if (character == '\\' && index + 1 < path.Length)
                {
                    current.Append(path[++index]);
                    continue;
                }

                if (character == '/')
                {
                    segments.Add(current.ToString());
                    current.Clear();
                    continue;
                }

                current.Append(character);
            }

            segments.Add(current.ToString());
            return segments;
        }
    }
}
