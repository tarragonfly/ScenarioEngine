using System;
using System.Collections.Generic;

using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioEditorWordingTests
    {
        [Test]
        public void BuildCommandSummary_UsesCharacterNamesAndChoiceLabels()
        {
            var characterNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["NAR"] = "Narrator" };
            var knownSpeaker = new CommandTextDialogue { SpeakerId = "nar", DialogueLine = "Hello." };
            var unknownSpeaker = new CommandTextDialogue { SpeakerId = "XYZ", DialogueLine = "Hi." };
            var choice = new CommandChoice
            {
                Choices = { new ChoiceEntry { Label = "Stay" }, new ChoiceEntry { Label = "Leave" } },
            };

            Assert.That(ScenarioEditorWindow.BuildCommandSummary(0, knownSpeaker, characterNames), Is.EqualTo("1. Narrator: Hello."));
            Assert.That(ScenarioEditorWindow.BuildCommandSummary(1, unknownSpeaker, characterNames), Is.EqualTo("2. XYZ: Hi."));
            Assert.That(ScenarioEditorWindow.BuildCommandSummary(2, choice), Is.EqualTo("3. Choice: Stay / Leave"));
            Assert.That(ScenarioEditorWindow.BuildCommandSummary(3, new CommandChoice()), Is.EqualTo("4. Choice (no options yet)"));
        }

        [Test]
        public void DescribeUnwritableStep_NamesTheBraceProblemInALineOrAChoiceText()
        {
            CommandTextDialogue line = new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "It costs {50 gold" };
            CommandChoice choice = new CommandChoice
            {
                Choices = { new ChoiceEntry { Label = "Pay", TextScenarioId = "End", TargetType = ScenarioTargetType.TextScenario, UnavailableReason = "Needs {}" } },
            };

            Assert.That(ScenarioEditorWindow.DescribeUnwritableStep(line), Does.StartWith("'{' has no closing '}'"));
            Assert.That(ScenarioEditorWindow.DescribeUnwritableStep(choice), Does.StartWith("The placeholder is empty"));
        }

        [Test]
        public void CharacterEditorName_IsTheIdWhenTheDisplayNameHoldsAPlaceholder()
        {
            CharacterProfile mainCharacter = CharacterProfile.Resolve(null, new CharacterRecord("MC", "{MCName}"));
            CharacterProfile narrator = CharacterProfile.Resolve(null, new CharacterRecord("NAR", "Narrator"));

            Assert.That(ScenarioCharacterCatalog.EditorName(mainCharacter), Is.EqualTo("MC"));
            Assert.That(ScenarioCharacterCatalog.MenuLabel(mainCharacter), Is.EqualTo("MC"));
            Assert.That(ScenarioCharacterCatalog.EditorName(narrator), Is.EqualTo("Narrator"));
            Assert.That(ScenarioCharacterCatalog.MenuLabel(narrator), Is.EqualTo("Narrator (NAR)"));
            CharacterProfile guide = CharacterProfile.Resolve(null, new CharacterRecord("GDE", "Guide {{East}}"));
            Assert.That(ScenarioCharacterCatalog.EditorName(guide), Is.EqualTo("Guide {East}"));
        }

        [Test]
        public void DescribeChoiceCondition_ReadsAsAShortSentence()
        {
            var option = new ChoiceEntry
            {
                AvailabilityCondition = new ConditionGroup
                {
                    Mode = LogicMode.Any,
                    Conditions =
                    {
                        new ScenarioCondition { VariableKey = "MetGuard", Operator = ConditionOperator.IsTrue },
                        new ScenarioCondition { VariableKey = "Name", Operator = ConditionOperator.NotEquals, CompareValue = "Ana" },
                    },
                },
                UnavailableBehavior = UnavailableChoiceBehavior.Disabled,
            };

            Assert.That(ScenarioStepCardFields.DescribeChoiceCondition(new ChoiceEntry()), Is.EqualTo("Always"));
            Assert.That(ScenarioStepCardFields.DescribeChoiceCondition(option),
                Is.EqualTo("If MetGuard or Name is not Ana, else greyed out"));
        }

        [TestCase("goto", "Leave", "Camp", false, "Jumps to Camp, from choice \"Leave\"")]
        [TestCase("goto", "true", "Camp", true, "Camp jumps here, when the condition is true")]
        [TestCase("nest", null, "Shop", false, "Plays Shop inside this one")]
        [TestCase("goto", null, null, false, "Jumps to a missing scenario")]
        [TestCase("custom", null, "Camp", false, "custom: Camp")]
        public void DescribeLink_ReadsAsASentence(string edgeKind, string linkLabel, string otherScenarioId, bool incoming,
            string expected)
        {
            Assert.That(ScenarioLinksTab.DescribeLink(edgeKind, linkLabel, otherScenarioId, incoming), Is.EqualTo(expected));
        }
    }
}