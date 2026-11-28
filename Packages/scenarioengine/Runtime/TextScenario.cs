using System.Collections.Generic;
using UnityEngine;

namespace ScenarioEngine
{
    /// <summary>
    /// Runtime representation of a .scn text file, produced by ScenarioTextParser.
    /// Unlike SoScenario, this is a plain C# class, not a ScriptableObject.
    /// </summary>
    public class TextScenario : IScenario
    {
        public string ScenarioId { get; }
        public List<CommandBase> Commands { get; }

        /// <summary>The TextAsset this scenario was parsed from, used for error context.</summary>
        public TextAsset SourceAsset { get; }

        public TextScenario(string scenarioId, List<CommandBase> commands, TextAsset sourceAsset = null)
        {
            ScenarioId  = scenarioId;
            Commands    = commands;
            SourceAsset = sourceAsset;
        }
    }
}