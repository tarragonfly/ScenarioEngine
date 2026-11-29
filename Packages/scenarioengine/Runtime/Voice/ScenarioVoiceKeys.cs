using System;
using System.Globalization;

namespace ScenarioEngine
{
    public static class ScenarioVoiceKeys
    {
        public const string SilentKey = "none";
        public const string StopKey = "stop";
        public const string AllowedCharacters = "A-Z, a-z, 0-9, _ . -";

        public static readonly StringComparer KeyComparer = StringComparer.OrdinalIgnoreCase;

        public static string ForLine(string scenarioId, CommandTextDialogue line) =>
            ForLine(scenarioId, LineNumber(line.SourceLine, line.CommandIndex));

        public static string ForLine(string scenarioId, int lineNumber) =>
            scenarioId + "." + lineNumber.ToString(CultureInfo.InvariantCulture);

        public static int LineNumber(int sourceLine, int commandIndex) => sourceLine > 0 ? sourceLine : commandIndex + 1;

        public static bool IsReserved(string key) =>
            KeyComparer.Equals(key, SilentKey) || KeyComparer.Equals(key, StopKey);

        public static bool HasOnlyAllowedCharacters(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            foreach (char character in key)
            {
                bool allowed = character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.' or '-';
                if (!allowed) return false;
            }

            return true;
        }

        public static bool IsValidKey(string key) => HasOnlyAllowedCharacters(key) && !IsReserved(key);

        public static bool TryParseLineKey(string key, out string scenarioId, out int number)
        {
            scenarioId = null;
            number = 0;
            if (string.IsNullOrEmpty(key)) return false;
            int dot = key.LastIndexOf('.');
            if (dot <= 0 || dot == key.Length - 1) return false;
            for (int index = dot + 1; index < key.Length; index++)
                if (key[index] < '0' || key[index] > '9') return false;
            if (!int.TryParse(key.Substring(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out number) || number <= 0)
                return false;

            scenarioId = key.Substring(0, dot);
            return true;
        }
    }
}
