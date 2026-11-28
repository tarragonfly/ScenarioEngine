using System.Collections.Generic;

namespace ScenarioEngine
{
/// <summary>
/// Common contract shared by SoScenario (ScriptableObject) and TextScenario (parsed from .scn text files).
/// ScenarioEngine accepts either type interchangeably.
/// </summary>
public interface IScenario
{
    string ScenarioId { get; }
    List<CommandBase> Commands { get; }
}
}