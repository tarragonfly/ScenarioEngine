using System;
using System.Collections.Generic;
using System.Linq;

namespace ScenarioEngine
{
    internal static class ScenarioCommandFingerprints
    {
        public const int NeighborCount = 3;
        internal const string RemovedScenarioPart = "\u0001removed";
        private const char Separator = '|';
        private const char AssetSeparator = '#';
        private const string ContentIdsSuffix = ":text";

        public static string Of(CommandBase command, ScenarioDatabase database)
        {
            if (command == null) return string.Empty;
            string type = command is CommandTextDialogue or CommandChoice
                ? command.GetType().Name + ContentIdsSuffix
                : command.GetType().Name;
            IEnumerable<string> parts = command switch
            {
                CommandTextDialogue dialogue => new[] { EncodePart(dialogue.ContentLineId) },
                CommandChoice choice => choice.Choices?.Select(option => EncodePart(option?.ContentLabelLineId)) ?? Enumerable.Empty<string>(),
                CommandBranchBase branch => new[] { TargetPart(branch.ScenarioIdIfTrue, database), TargetPart(branch.ScenarioIdIfFalse, database) },
                CommandNestScenario nest => new[] { TargetPart(nest.TargetScenarioId, database) },
                CommandNestTextScenario nest => new[] { TargetPart(nest.TargetTextScenarioId, database) },
                CommandGoToScenario goTo => new[] { TargetPart(goTo.TargetScenarioId, database) },
                CommandGoToTextScenario goTo => new[] { TargetPart(goTo.TargetTextScenarioId, database) },
                CommandPlayTextScenario play => new[] { TargetPart(FindPlayedScenarioId(play, database), database) },
                _ => Enumerable.Empty<string>(),
            };
            return string.Join(Separator, parts.Prepend(type));
        }

        public static List<string> Before(IReadOnlyList<CommandBase> commands, int commandIndex, ScenarioDatabase database)
        {
            List<string> result = new List<string>(NeighborCount);
            for (int index = Math.Max(0, commandIndex - NeighborCount); index < commandIndex && index < commands.Count; index++)
                result.Add(Of(commands[index], database));
            return result;
        }

        public static List<string> After(IReadOnlyList<CommandBase> commands, int commandIndex, ScenarioDatabase database)
        {
            List<string> result = new List<string>(NeighborCount);
            for (int index = commandIndex + 1; index <= commandIndex + NeighborCount && index < commands.Count; index++)
                result.Add(Of(commands[index], database));
            return result;
        }

        private static string FindPlayedScenarioId(CommandPlayTextScenario play, ScenarioDatabase database)
        {
            if (play.ScenarioAsset == null) return null;
            string catalogId = database == null ? null : database.FindTextScenarioId(play.ScenarioAsset);
            return catalogId ?? play.ScenarioAsset.name;
        }

        private static string TargetPart(string scenarioId, ScenarioDatabase database)
        {
            string assetGuid = database == null ? null : database.FindScenarioAssetGuid(scenarioId);
            return string.IsNullOrEmpty(assetGuid) ? EncodePart(scenarioId) : EncodePart(scenarioId) + AssetSeparator + assetGuid;
        }

        internal static string CommandTypeOf(string fingerprint)
        {
            if (string.IsNullOrEmpty(fingerprint)) return string.Empty;
            int separator = fingerprint.IndexOf(Separator);
            return separator < 0 ? fingerprint : fingerprint.Substring(0, separator);
        }

        internal static string MapScenarioIds(string fingerprint, Func<string, string> mapScenarioId)
        {
            return ReplaceTargetParts(fingerprint, (savedId, assetSuffix) =>
            {
                string mappedId = mapScenarioId(savedId);
                return mappedId == RemovedScenarioPart ? EncodePart(mappedId) : EncodePart(mappedId) + assetSuffix;
            });
        }

        internal static string MapScenarioIdToCatalog(string fingerprint, string oldId, string newId, ScenarioDatabase database)
        {
            return ReplaceTargetParts(fingerprint, (savedId, assetSuffix) =>
                savedId == oldId ? TargetPart(newId, database) : EncodePart(savedId) + assetSuffix);
        }

        private static string ReplaceTargetParts(string fingerprint, Func<string, string, string> replacePart)
        {
            if (string.IsNullOrEmpty(fingerprint)) return fingerprint;
            if (CommandTypeOf(fingerprint).EndsWith(ContentIdsSuffix, StringComparison.Ordinal)) return fingerprint;
            string[] parts = fingerprint.Split(Separator);
            for (int index = 1; index < parts.Length; index++)
            {
                if (parts[index].Length == 0) continue;
                int assetSeparator = parts[index].IndexOf(AssetSeparator);
                string savedId = DecodePart(assetSeparator < 0 ? parts[index] : parts[index].Substring(0, assetSeparator));
                string assetSuffix = assetSeparator < 0 ? string.Empty : parts[index].Substring(assetSeparator);
                parts[index] = replacePart(savedId, assetSuffix);
            }

            return string.Join(Separator, parts);
        }

        private static string EncodePart(string part) =>
            (part ?? string.Empty).Replace("%", "%25").Replace("|", "%7C").Replace("#", "%23");

        private static string DecodePart(string part) => part.Replace("%23", "#").Replace("%7C", "|").Replace("%25", "%");
    }
}
