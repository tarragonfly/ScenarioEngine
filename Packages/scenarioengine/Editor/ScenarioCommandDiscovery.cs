using UnityEditor;

namespace ScenarioEngine.Editor
{
    /// <summary>Finds [ScenarioKeyword] commands when the editor loads, so scripts parse before any scenario is opened.</summary>
    [InitializeOnLoad]
    internal static class ScenarioCommandDiscovery
    {
        static ScenarioCommandDiscovery()
        {
            ScenarioCommandAutoRegister.Register();
        }
    }
}