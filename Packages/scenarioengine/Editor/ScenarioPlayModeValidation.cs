using UnityEngine;

namespace ScenarioEngine.Editor
{
    public enum ScenarioPlayModeValidation
    {
        [InspectorName("Block on errors")]
        BlockOnErrors,

        [InspectorName("Log errors and enter")]
        LogErrorsAndEnter,

        Skip,
    }
}
