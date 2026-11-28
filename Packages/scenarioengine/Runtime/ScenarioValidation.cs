using System;
using System.Collections.Generic;

namespace ScenarioEngine
{
    public enum ScenarioDiagnosticSeverity
    {
        Warning,
        Error,
    }

    [Serializable]
    public sealed class ScenarioDiagnostic
    {
        public ScenarioDiagnosticSeverity Severity;
        public string Code;
        public string Message;
        public string AssetPath;
        public int Line;
        public int CommandIndex;
        public int StartColumn;
        public int EndColumn;
        public string RelatedAssetPath;
        public int RelatedLine;

        public ScenarioDiagnostic(ScenarioDiagnosticSeverity severity, string code, string message,
            string assetPath = null, int line = 0, int commandIndex = -1)
        {
            Severity = severity;
            Code = code;
            Message = message;
            AssetPath = assetPath;
            Line = line;
            CommandIndex = commandIndex;
        }

        /// <summary>True when at least one diagnostic in the list is an error.</summary>
        public static bool AnyErrors(IReadOnlyList<ScenarioDiagnostic> diagnostics)
        {
            for (int index = 0; index < diagnostics.Count; index++)
            {
                if (diagnostics[index].Severity == ScenarioDiagnosticSeverity.Error) return true;
            }

            return false;
        }

        public override string ToString()
        {
            string location = string.IsNullOrEmpty(AssetPath) ? string.Empty : AssetPath;
            if (Line > 0) location += $":{Line}";
            if (StartColumn > 0) location += $":{StartColumn}";
            if (CommandIndex >= 0) location += $" [command {CommandIndex}]";
            return $"{location}: {Severity} {Code}: {Message}".TrimStart(':', ' ');
        }
    }

    public enum ScenarioRestorePolicy
    {
        Undefined,
        Skip,
        ReplayState,
        FlowControl,
    }
}