using System.Collections.Generic;

using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioReferenceRenameHelperTests
    {
        [Test]
        public void RenameReferences_DirectCommands_RenamesAllSupportedTargets()
        {
            CommandBase[] commands =
            {
                new CommandGoToScenario { TargetScenarioId = "Old" },
                new CommandGoToTextScenario { TargetTextScenarioId = "Old" },
                new CommandNestScenario { TargetScenarioId = "Old" },
                new CommandNestTextScenario { TargetTextScenarioId = "Old" },
            };

            foreach (CommandBase command in commands)
                Assert.That(ScenarioReferenceRenameHelper.RenameReferences(command, "Old", "New"), Is.True);

            Assert.That(((CommandGoToScenario)commands[0]).TargetScenarioId, Is.EqualTo("New"));
            Assert.That(((CommandGoToTextScenario)commands[1]).TargetTextScenarioId, Is.EqualTo("New"));
            Assert.That(((CommandNestScenario)commands[2]).TargetScenarioId, Is.EqualTo("New"));
            Assert.That(((CommandNestTextScenario)commands[3]).TargetTextScenarioId, Is.EqualTo("New"));
        }

        [Test]
        public void RenameReferences_BranchCommands_RenamesTrueAndFalseTargets()
        {
            CommandBase[] commands =
            {
                new CommandGoToBranch { ScenarioIdIfTrue = "Old", ScenarioIdIfFalse = "Keep" },
                new CommandGoToTextBranch { ScenarioIdIfTrue = "Keep", ScenarioIdIfFalse = "Old" },
                new CommandNestScenarioBranch { ScenarioIdIfTrue = "Old", ScenarioIdIfFalse = "Old" },
                new CommandNestTextScenarioBranch { ScenarioIdIfTrue = "Keep", ScenarioIdIfFalse = "Old" },
            };

            foreach (CommandBase command in commands)
                Assert.That(ScenarioReferenceRenameHelper.RenameReferences(command, "Old", "New"), Is.True);

            Assert.That(((CommandGoToBranch)commands[0]).ScenarioIdIfTrue, Is.EqualTo("New"));
            Assert.That(((CommandGoToTextBranch)commands[1]).ScenarioIdIfFalse, Is.EqualTo("New"));
            Assert.That(((CommandNestScenarioBranch)commands[2]).ScenarioIdIfTrue, Is.EqualTo("New"));
            Assert.That(((CommandNestScenarioBranch)commands[2]).ScenarioIdIfFalse, Is.EqualTo("New"));
            Assert.That(((CommandNestTextScenarioBranch)commands[3]).ScenarioIdIfFalse, Is.EqualTo("New"));
        }

        [Test]
        public void RenameReferences_Choice_RenamesOnlyTheActiveTarget()
        {
            CommandChoice command = new CommandChoice
            {
                Choices = new List<ChoiceEntry>
                {
                    new ChoiceEntry { TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Old", TextScenarioId = "Keep" },
                    new ChoiceEntry { TargetType = ScenarioTargetType.TextScenario, SoScenarioId = "Keep", TextScenarioId = "Old" },
                },
            };

            bool changed = ScenarioReferenceRenameHelper.RenameReferences(command, "Old", "New");

            Assert.That(changed, Is.True);
            Assert.That(command.Choices[0].SoScenarioId, Is.EqualTo("New"));
            Assert.That(command.Choices[0].TextScenarioId, Is.EqualTo("Keep"));
            Assert.That(command.Choices[1].SoScenarioId, Is.EqualTo("Keep"));
            Assert.That(command.Choices[1].TextScenarioId, Is.EqualTo("New"));
        }

        [Test]
        public void TryRenameReferences_PreservesTriviaUnknownLinesAndNewlines()
        {
            const string source = "# keep comment\r\n@future target:Old\r\n@goto scenario:Old\r\n@choice id:One label:\"Go\" target:Old\r\n// keep comment";

            bool changed = ScenarioReferenceRenameHelper.TryRenameReferences(source, "test", "Old", "New", out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo("# keep comment\r\n@future target:Old\r\n@goto scenario:\"New\"\r\n@choice id:One label:\"Go\" target:\"New\"\r\n// keep comment"));
        }
    }
}