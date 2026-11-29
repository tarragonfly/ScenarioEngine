using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace ScenarioEngine.Editor
{
    internal static class VoiceRecordingScript
    {
        public const string Header = "Character,Scenario,Line,Key,Status,Text";

        private sealed class ScriptRow
        {
            public string Character;
            public string Scenario;
            public int Line;
            public string Key;
            public string Status;
            public string Text;
        }

        public static string Build(IEnumerable<VoiceOverRow> rows, bool clipsLoadedByGame)
        {
            List<ScriptRow> script = new List<ScriptRow>();
            foreach (VoiceOverRow row in rows)
            {
                string status = StatusOf(row);
                if (status == null || clipsLoadedByGame && status == "No clip") continue;
                script.Add(new ScriptRow
                {
                    Character = row.Speaker ?? string.Empty,
                    Scenario = row.ScenarioId ?? string.Empty,
                    Line = row.LineNumber,
                    Key = row.Kind == VoiceOverRowKind.LineWithoutKey ? row.SuggestedKey ?? string.Empty : row.Key ?? string.Empty,
                    Status = status,
                    Text = row.Text ?? string.Empty,
                });
            }

            script.Sort((left, right) =>
            {
                int comparison = string.CompareOrdinal(left.Character, right.Character);
                if (comparison == 0) comparison = string.CompareOrdinal(left.Scenario, right.Scenario);
                return comparison != 0 ? comparison : left.Line.CompareTo(right.Line);
            });

            StringBuilder csv = new StringBuilder(Header).Append('\n');
            foreach (ScriptRow row in script)
            {
                csv.Append(Quote(row.Character)).Append(',').Append(Quote(row.Scenario)).Append(',')
                    .Append(Quote(row.Line.ToString(CultureInfo.InvariantCulture))).Append(',').Append(Quote(row.Key)).Append(',')
                    .Append(Quote(row.Status)).Append(',').Append(Quote(row.Text)).Append('\n');
            }

            return csv.ToString();
        }

        public static bool IsInsideAssets(string path)
        {
            string assets = Path.GetFullPath("Assets").TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(assets, StringComparison.OrdinalIgnoreCase);
        }

        public static void Write(string path, string csv) => File.WriteAllText(path, csv, new UTF8Encoding(false));

        private static string StatusOf(VoiceOverRow row) => row.Kind switch
        {
            VoiceOverRowKind.LineWithoutKey => "New line",
            VoiceOverRowKind.LineWithoutClip or VoiceOverRowKind.KeptVoiceWithoutClip => "No clip",
            VoiceOverRowKind.TextChanged => "Text changed",
            _ => null,
        };

        private static string Quote(string value) => "\"" + (value ?? string.Empty).Replace("\"", "\"\"") + "\"";
    }
}
