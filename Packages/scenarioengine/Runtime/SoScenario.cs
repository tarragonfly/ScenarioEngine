using System.Collections.Generic;
using UnityEngine;

namespace ScenarioEngine
{
    [CreateAssetMenu(fileName = "NewScenario", menuName = "Scenario Engine/SoScenario")]
    public class SoScenario : ScriptableObject, IScenario
    {
        [Header("Scenario Settings"), Delayed] public string ScenarioId;

        [SerializeReference]
        public List<CommandBase> Commands = new();

        string IScenario.ScenarioId => ScenarioId;
        List<CommandBase> IScenario.Commands => Commands;

        private void OnValidate()
        {
            if (Commands == null) return;
            foreach (CommandBase cmd in Commands)
            {
                if (cmd != null) cmd.OwnerScenarioId = ScenarioId;
            }
        }
    }
}