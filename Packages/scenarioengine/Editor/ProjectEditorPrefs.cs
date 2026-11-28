using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal static class ProjectEditorPrefs
    {
        public static string Key(string prefix, string name) => prefix + Application.dataPath + "." + name;
    }
}