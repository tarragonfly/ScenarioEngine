using System;

namespace ScenarioEngine
{
    public sealed class ScenarioExecutionFailure
    {
        public string ScenarioId { get; }
        public int CommandIndex { get; }
        public string CommandType { get; }
        public string ExecutionMode { get; }
        public string Message { get; }
        public Exception Exception { get; }

        public ScenarioExecutionFailure(string scenarioId, int commandIndex, CommandBase command,
            string executionMode, string message, Exception exception = null)
        {
            ScenarioId = scenarioId;
            CommandIndex = commandIndex;
            CommandType = command?.GetType().Name ?? "(none)";
            ExecutionMode = executionMode;
            Message = message;
            Exception = exception;
        }

        public override string ToString()
        {
            return $"Scenario '{ScenarioId}', command [{CommandIndex}] {CommandType}, {ExecutionMode}: {Message}";
        }
    }
}
