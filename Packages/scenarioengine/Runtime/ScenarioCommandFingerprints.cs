using System;
using System.Collections.Generic;
using System.Linq;

namespace ScenarioEngine
{
    internal static class ScenarioCommandFingerprints
    {
        public const int NeighborCount = 3;
        private const char Separator = '|';

        public static string Of(CommandBase command)
        {
            if (command == null) return string.Empty;
            string type = command.GetType().Name;
            IEnumerable<string> parts = command switch
            {
                CommandTextDialogue dialogue => new[] { dialogue.ContentLineId },
                CommandChoice choice => choice.Choices?.Select(option => option?.ContentLabelLineId) ?? Enumerable.Empty<string>(),
                CommandBranchBase branch => new[] { branch.ScenarioIdIfTrue, branch.ScenarioIdIfFalse },
                CommandNestScenario nest => new[] { nest.TargetScenarioId },
                CommandNestTextScenario nest => new[] { nest.TargetTextScenarioId },
                CommandGoToScenario goTo => new[] { goTo.TargetScenarioId },
                CommandGoToTextScenario goTo => new[] { goTo.TargetTextScenarioId },
                CommandPlayTextScenario play => new[] { play.ScenarioAsset == null ? null : play.ScenarioAsset.name },
                _ => Enumerable.Empty<string>(),
            };
            return string.Join(Separator, parts.Prepend(type).Select(part => part ?? string.Empty));
        }

        public static List<string> Before(IReadOnlyList<CommandBase> commands, int commandIndex)
        {
            List<string> result = new List<string>(NeighborCount);
            for (int index = Math.Max(0, commandIndex - NeighborCount); index < commandIndex && index < commands.Count; index++)
                result.Add(Of(commands[index]));
            return result;
        }

        public static List<string> After(IReadOnlyList<CommandBase> commands, int commandIndex)
        {
            List<string> result = new List<string>(NeighborCount);
            for (int index = commandIndex + 1; index <= commandIndex + NeighborCount && index < commands.Count; index++)
                result.Add(Of(commands[index]));
            return result;
        }

        internal static string MapScenarioIds(string fingerprint, Func<string, string> mapScenarioId)
        {
            if (string.IsNullOrEmpty(fingerprint)) return fingerprint;
            string[] parts = fingerprint.Split(Separator);
            for (int index = 1; index < parts.Length; index++)
                if (parts[index].Length > 0) parts[index] = mapScenarioId(parts[index]);
            return string.Join(Separator, parts);
        }
    }
}
