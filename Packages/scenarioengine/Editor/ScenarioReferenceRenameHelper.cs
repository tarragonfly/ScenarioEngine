using System;

namespace ScenarioEngine.Editor
{
    /// <summary>Renames supported scenario references in commands and source scenario text.</summary>
    public static class ScenarioReferenceRenameHelper
    {
        public static bool RenameReferences(CommandBase command, string oldId, string newId)
        {
            if (command == null || string.IsNullOrWhiteSpace(oldId) || string.IsNullOrWhiteSpace(newId) ||
                string.Equals(oldId, newId, StringComparison.Ordinal)) return false;

            switch (command)
            {
                case CommandGoToScenario goTo:
                    return TryRename(ref goTo.TargetScenarioId, oldId, newId);
                case CommandGoToTextScenario goTo:
                    return TryRename(ref goTo.TargetTextScenarioId, oldId, newId);
                case CommandNestScenario nest:
                    return TryRename(ref nest.TargetScenarioId, oldId, newId);
                case CommandNestTextScenario nest:
                    return TryRename(ref nest.TargetTextScenarioId, oldId, newId);
                case CommandBranchBase branch:
                    return RenameBranch(branch.ScenarioIdIfTrue, branch.ScenarioIdIfFalse, oldId, newId,
                        out branch.ScenarioIdIfTrue, out branch.ScenarioIdIfFalse);
                case CommandChoice choice:
                    return RenameChoices(choice, oldId, newId);
                default:
                    return false;
            }
        }

        public static bool TryRenameReferences(string scenarioText, string scenarioId, string oldId, string newId,
            out string text)
        {
            text = scenarioText ?? string.Empty;
            if (string.IsNullOrWhiteSpace(oldId) || string.IsNullOrWhiteSpace(newId) ||
                string.Equals(oldId, newId, StringComparison.Ordinal)) return false;

            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(text, scenarioId);
            bool changed = false;
            for (int commandIndex = 0; commandIndex < document.Commands.Count; commandIndex++)
            {
                CommandBase command = document.Commands[commandIndex];
                if (!RenameReferences(command, oldId, newId)) continue;
                // Raw parsing has no external IDs. Preserve legacy IDs until explicit migration captures them.
                if (!ScenarioCommandTextFormatter.TryFormat(command, out string replacement)) continue;
                if (!ScenarioTextDocumentEditor.TryReplaceCommand(document, commandIndex, replacement, out text))
                    return changed;

                changed = true;
                document = ScenarioTextParser.ParseDocument(text, scenarioId);
            }

            return changed;
        }

        private static bool RenameChoices(CommandChoice choice, string oldId, string newId)
        {
            if (choice.Choices == null) return false;

            bool changed = false;
            for (int choiceIndex = 0; choiceIndex < choice.Choices.Count; choiceIndex++)
            {
                ChoiceEntry entry = choice.Choices[choiceIndex];
                if (entry == null) continue;
                if (entry.TargetType == ScenarioTargetType.SoScenario)
                    changed |= TryRename(ref entry.SoScenarioId, oldId, newId);
                else
                    changed |= TryRename(ref entry.TextScenarioId, oldId, newId);
            }

            return changed;
        }

        private static bool RenameBranch(string trueId, string falseId, string oldId, string newId, out string renamedTrueId,
            out string renamedFalseId)
        {
            renamedTrueId = trueId;
            renamedFalseId = falseId;
            bool changed = TryRename(ref renamedTrueId, oldId, newId);
            changed |= TryRename(ref renamedFalseId, oldId, newId);
            return changed;
        }

        private static bool TryRename(ref string value, string oldId, string newId)
        {
            if (!string.Equals(value, oldId, StringComparison.Ordinal)) return false;
            value = newId;
            return true;
        }
    }
}