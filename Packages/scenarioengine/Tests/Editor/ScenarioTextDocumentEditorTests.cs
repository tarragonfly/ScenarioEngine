using System.Collections.Generic;

using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioTextDocumentEditorTests
    {
        [Test]
        public void TryReplaceCommand_PreservesExternalSourceOutsideOwnedSpan()
        {
            const string source = "# keep this\n@delay time:1.0\n@future setting:external\nNAR: Keep this too";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryReplaceCommand(document, 0, "@delay time:2.5", out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo("# keep this\n@delay time:2.5\n@future setting:external\nNAR: Keep this too"));
        }

        [Test]
        public void TryRemoveCommand_PreservesUnknownCommandAndComments()
        {
            const string source = "# keep this\n@delay time:1.0\n@future setting:external";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryRemoveCommand(document, 0, out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo("# keep this\n@future setting:external"));
        }

        [TestCase(0, "# header\n@log msg:\"New\"\n@log msg:\"One\"\n# about two\n@log msg:\"Two\"")]
        [TestCase(1, "# header\n@log msg:\"One\"\n@log msg:\"New\"\n# about two\n@log msg:\"Two\"")]
        [TestCase(2, "# header\n@log msg:\"One\"\n# about two\n@log msg:\"Two\"\n@log msg:\"New\"")]
        public void TryInsertCommandAt_PutsTheStepAtThatPositionAndKeepsComments(int commandIndex, string expected)
        {
            const string source = "# header\n@log msg:\"One\"\n# about two\n@log msg:\"Two\"";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryInsertCommandAt(document, commandIndex, "@log msg:\"New\"",
                out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public void TryMoveCommand_MovesOnlyCommandLines()
        {
            const string source = "@delay time:1\n@log msg:\"keep\"\n# external comment";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryMoveCommand(document, 0, 1, out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo("@log msg:\"keep\"\n@delay time:1\n# external comment"));
        }

        [TestCase("\n", false, 0, 1, "Two,One,Three")]
        [TestCase("\n", true, 1, 0, "Two,One,Three")]
        [TestCase("\r\n", true, 0, 2, "Two,Three,One")]
        [TestCase("\r\n", false, 2, 0, "Three,One,Two")]
        public void TryMoveCommand_PreservesLineBoundariesAndFinalNewline(string newLine, bool hasFinalNewline,
            int sourceIndex, int destinationIndex, string expectedOrder)
        {
            string source = string.Join(newLine, "@log msg:\"One\"", "@log msg:\"Two\"", "@log msg:\"Three\"") +
                            (hasFinalNewline ? newLine : string.Empty);
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryMoveCommand(document, sourceIndex, destinationIndex,
                out string result);

            Assert.That(changed, Is.True);
            Assert.That(result.EndsWith(newLine), Is.EqualTo(hasFinalNewline));
            Assert.That(result.Contains(newLine), Is.True);
            if (newLine == "\r\n") Assert.That(result.Replace("\r\n", string.Empty), Does.Not.Contain("\n"));

            bool parsed = ScenarioTextParser.TryParse(result, "test", out System.Collections.Generic.List<CommandBase> commands,
                out System.Collections.Generic.List<string> errors);
            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(commands, Has.Count.EqualTo(3));
            string[] expectedMessages = expectedOrder.Split(',');
            for (int index = 0; index < expectedMessages.Length; index++)
                Assert.That(((CommandLog)commands[index]).Message, Is.EqualTo(expectedMessages[index]));
        }

        [Test]
        public void TryInsertCommand_AfterSelectedCommand_PreservesFollowingTrivia()
        {
            const string source = "@delay time:1\n# keep with following command\n@log msg:\"keep\"";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryInsertCommand(document, 0, "@delay time:2", out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo("@delay time:1\n@delay time:2\n# keep with following command\n@log msg:\"keep\""));
        }

        [TestCase("@delay time:1", "@delay time:1\n@log msg:\"new\"")]
        [TestCase("@delay time:1\n", "@delay time:1\n@log msg:\"new\"\n")]
        [TestCase("@delay time:1\r\n", "@delay time:1\r\n@log msg:\"new\"\r\n")]
        public void TryInsertCommand_AfterLastCommand_UsesOneLineBreak(string source, string expected)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryInsertCommand(document, 0, "@log msg:\"new\"", out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Is.EqualTo(expected));
        }

        [Test]
        public void TryReplaceCommand_MultilineReplacement_UsesDocumentNewlineStyle()
        {
            const string source = "@choice id:One label:\"One\" target:End\r\n# keep";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            bool changed = ScenarioTextDocumentEditor.TryReplaceCommand(document, 0,
                "@choice id:One label:\"One\" target:End\n@choice id:Two label:\"Two\" target:End",
                out string result);

            Assert.That(changed, Is.True);
            Assert.That(result, Does.Contain("End\r\n@choice"));
            Assert.That(result.Replace("\r\n", string.Empty), Does.Not.Contain("\n"));
        }

        [Test]
        public void Formatter_SetString_RoundTripsEmptyAndEscapedValue()
        {
            VariableAssignment text = new VariableAssignment
            {
                VariableKey = "PlayerName",
                ValueKind = VariableValueKind.String,
                Value = "line 1\n\"quoted\" it's; \\tab\t",
            };
            CommandSetVariable command = new CommandSetVariable { Assignments = { text } };

            AssertRoundTrip(command, parsed =>
            {
                VariableAssignment result = ((CommandSetVariable)parsed).Assignments[0];
                Assert.That(result.VariableKey, Is.EqualTo(text.VariableKey));
                Assert.That(result.Value, Is.EqualTo(text.Value));
                Assert.That(result.ValueKind, Is.EqualTo(VariableValueKind.String));
            });

            text.Value = string.Empty;
            AssertRoundTrip(command, parsed => Assert.That(((CommandSetVariable)parsed).Assignments[0].Value, Is.Empty));

            text.Value = "C:\\";
            AssertRoundTrip(command, parsed => Assert.That(((CommandSetVariable)parsed).Assignments[0].Value, Is.EqualTo("C:\\")));
        }

        [TestCase("2", "Score=2.0")]
        [TestCase(".5", "Score=0.5")]
        [TestCase("-3.", "Score=-3.0")]
        public void Formatter_FloatWrittenWithoutDecimals_KeepsItsType(string value, string expected)
        {
            CommandSetVariable command = new CommandSetVariable
            {
                Assignments = { new VariableAssignment { VariableKey = "Score", ValueKind = VariableValueKind.Float, Value = value } },
            };

            Assert.That(ScenarioCommandTextFormatter.TryFormat(command, out string source), Is.True);
            Assert.That(source, Is.EqualTo("@set " + expected));
            AssertRoundTrip(command, parsed =>
                Assert.That(((CommandSetVariable)parsed).Assignments[0].ValueKind, Is.EqualTo(VariableValueKind.Float)));
        }

        [Test]
        public void Formatter_SetAndChoiceAssignments_RoundTripEveryOperation()
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(
                "HasMap=true; Gold-=10; Karma++; Lives--; Route?='market'; Score+=2.5; Saved=Gold", out List<VariableAssignment> list,
                out string error), Is.True, error);
            AssertRoundTrip(new CommandSetVariable { Assignments = list }, parsed =>
                Assert.That(VariableAssignment.Format(((CommandSetVariable)parsed).Assignments),
                    Is.EqualTo("HasMap=true; Gold-=10; Karma+=1; Lives-=1; Route?='market'; Score+=2.5; Saved=Gold")));

            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry
            {
                ChoiceId = "BuyMap",
                Label = "Buy a map",
                TargetType = ScenarioTargetType.TextScenario,
                TextScenarioId = "Market",
                Assignments = list,
            });
            Assert.That(ScenarioCommandTextFormatter.TryFormat(choice, out string source), Is.True);
            Assert.That(source, Does.Contain("set:\"HasMap=true; Gold-=10; Karma+=1; Lives-=1; Route?='market'; Score+=2.5; Saved=Gold\""));
            AssertRoundTrip(choice, parsed =>
                Assert.That(VariableAssignment.Format(((CommandChoice)parsed).Choices[0].Assignments),
                    Is.EqualTo(VariableAssignment.Format(list))));
        }

        [Test]
        public void Formatter_NestedChoice_WritesNestOnceAndReadsBack()
        {
            CommandChoice choice = new CommandChoice { NestsTarget = true };
            choice.Choices.Add(new ChoiceEntry { Label = "Left", TargetType = ScenarioTargetType.TextScenario, TextScenarioId = "LeftRoom" });
            choice.Choices.Add(new ChoiceEntry { Label = "Right", TargetType = ScenarioTargetType.TextScenario, TextScenarioId = "RightRoom" });

            Assert.That(ScenarioCommandTextFormatter.TryFormat(choice, out string source), Is.True);

            string[] lines = source.Split('\n');
            Assert.That(lines[0], Does.EndWith(" nest:true"));
            Assert.That(lines[1], Does.Not.Contain("nest:"));
            AssertRoundTrip(choice, parsed => Assert.That(((CommandChoice)parsed).NestsTarget, Is.True));
        }

        [Test]
        public void Formatter_ExpressionsAndIfConditions_KeepTheirTextExactly()
        {
            Assert.That(ScenarioTextParser.TryParseAssignments("Gold = Gold - Price * 2; Title = \"Sir \" + Name; Roll = random(1, 6)",
                out List<VariableAssignment> list, out string error), Is.True, error);
            AssertRoundTrip(new CommandSetVariable { Assignments = list }, parsed =>
                Assert.That(VariableAssignment.Format(((CommandSetVariable)parsed).Assignments),
                    Is.EqualTo("Gold=Gold - Price * 2; Title=\"Sir \" + Name; Roll=random(1, 6)")));

            const string condition = "Gold >= Price && Name != 'A \"quoted\" \\\\ name'";
            CommandGoToTextBranch branch = new CommandGoToTextBranch
            {
                Condition = new ConditionGroup { Expression = condition },
                ScenarioIdIfTrue = "Rich",
                ScenarioIdIfFalse = "Poor",
            };
            Assert.That(ScenarioCommandTextFormatter.TryFormat(branch, out string branchSource), Is.True);
            Assert.That(branchSource, Does.StartWith("@branch if:\""));
            AssertRoundTrip(branch, parsed => Assert.That(((CommandGoToTextBranch)parsed).Condition.Expression, Is.EqualTo(condition)));

            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry
            {
                Label = "Buy a map",
                TargetType = ScenarioTargetType.TextScenario,
                TextScenarioId = "Market",
                AvailabilityCondition = new ConditionGroup { Expression = "Gold >= Price" },
                Assignments = list,
            });
            AssertRoundTrip(choice, parsed =>
            {
                ChoiceEntry option = ((CommandChoice)parsed).Choices[0];
                Assert.That(option.AvailabilityCondition.Expression, Is.EqualTo("Gold >= Price"));
                Assert.That(VariableAssignment.Format(option.Assignments), Is.EqualTo(VariableAssignment.Format(list)));
            });
        }

        [Test]
        public void Formatter_AssetConditionWithBothFormsOrARoll_HasNoTextForm()
        {
            CommandGoToTextBranch both = new CommandGoToTextBranch
            {
                Condition = new ConditionGroup
                {
                    Expression = "Gold > 1",
                    Conditions = { new ScenarioCondition { VariableKey = "HasMap", Operator = ConditionOperator.IsTrue } },
                },
                ScenarioIdIfTrue = "A",
            };
            CommandGoToTextBranch roll = new CommandGoToTextBranch
            {
                Condition = new ConditionGroup { Expression = "random(1, 6) > 3" },
                ScenarioIdIfTrue = "A",
            };

            Assert.That(ScenarioCommandTextFormatter.TryFormat(both, out _), Is.False);
            Assert.That(ScenarioCommandTextFormatter.TryFormat(roll, out _), Is.False);
        }

        [Test]
        public void Formatter_Dialogue_RoundTripsEncodedControlCharacters()
        {
            CommandTextDialogue command = new CommandTextDialogue
            {
                SpeakerId = "NAR",
                DialogueLine = "First\nSecond\rTabbed\tC:\\Scenes",
            };

            AssertRoundTrip(command, parsed =>
                Assert.That(((CommandTextDialogue)parsed).DialogueLine, Is.EqualTo(command.DialogueLine)));
        }

        [TestCase("Hello.", "12", "NAR: Hello.|#12|")]
        [TestCase("Literal |#12|", null, "NAR: Literal ||#12||")]
        [TestCase("Literal |#12|", "13", "NAR: Literal ||#12|||#13|")]
        [TestCase("A | B is {HasKey || HasPass}", "7", "NAR: A || B is {HasKey || HasPass}|#7|")]
        [TestCase("{{literal | braces}} and {A || B}", null, "NAR: {{literal || braces}} and {A || B}")]
        [TestCase("Quote: {\"He said \\\"Hi\\\".\"}", null, "NAR: Quote: {\"He said \\\"Hi\\\".\"}")]
        public void Formatter_Dialogue_WritesTrailingMarkersWithoutChangingProse(string prose, string id, string expected)
        {
            CommandTextDialogue command = new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = prose, StableLineId = id };
            Assert.That(ScenarioCommandTextFormatter.TryFormat(command, out string source), Is.True);
            Assert.That(source, Is.EqualTo(expected));
            AssertRoundTrip(command, parsed =>
            {
                Assert.That(((CommandTextDialogue)parsed).DialogueLine, Is.EqualTo(prose));
                Assert.That(((CommandTextDialogue)parsed).StableLineId, Is.EqualTo(id));
            });
        }

        [Test]
        public void Formatter_ScenarioIdsWithSpaces_RoundTrip()
        {
            CommandGoToTextScenario command = new CommandGoToTextScenario { TargetTextScenarioId = "Act 2 Opening" };

            AssertRoundTrip(command, parsed => Assert.That(
                ((CommandGoToTextScenario)parsed).TargetTextScenarioId, Is.EqualTo(command.TargetTextScenarioId)));
        }

        [Test]
        public void Formatter_BranchConditionDelimiters_RoundTrip()
        {
            CommandGoToTextBranch command = new CommandGoToTextBranch
            {
                Condition = new ConditionGroup
                {
                    Mode = LogicMode.Any,
                    Conditions =
                    {
                        new ScenarioCondition
                        {
                            VariableKey = "route:key",
                            Operator = ConditionOperator.Equals,
                            CompareValue = "A,B:C\\D",
                        },
                    },
                },
                ScenarioIdIfTrue = "True Route",
                ScenarioIdIfFalse = string.Empty,
            };

            AssertRoundTrip(command, parsed =>
            {
                CommandGoToTextBranch result = (CommandGoToTextBranch)parsed;
                Assert.That(result.Condition.Mode, Is.EqualTo(LogicMode.Any));
                Assert.That(result.Condition.Conditions[0].VariableKey, Is.EqualTo("route:key"));
                Assert.That(result.Condition.Conditions[0].CompareValue, Is.EqualTo("A,B:C\\D"));
                Assert.That(result.ScenarioIdIfTrue, Is.EqualTo("True Route"));
                Assert.That(result.ScenarioIdIfFalse, Is.Empty);
            });
        }

        [Test]
        public void Formatter_ChoiceLabelReasonAndTargets_RoundTrip()
        {
            CommandChoice command = new CommandChoice();
            command.Choices.Add(new ChoiceEntry
            {
                ChoiceId = "SayHello",
                Label = "Say \"hello\"",
                StableLabelLineId = "7",
                TargetType = ScenarioTargetType.TextScenario,
                TextScenarioId = "Next Scene",
                AvailabilityCondition = new ConditionGroup
                {
                    Conditions =
                    {
                        new ScenarioCondition
                        {
                            VariableKey = "flag",
                            Operator = ConditionOperator.Equals,
                            CompareValue = "a,b:c",
                        },
                    },
                },
                UnavailableBehavior = UnavailableChoiceBehavior.Disabled,
                UnavailableReason = "Not \"yet\"",
                StableUnavailableReasonLineId = "8",
            });

            AssertRoundTrip(command, parsed =>
            {
                ChoiceEntry result = ((CommandChoice)parsed).Choices[0];
                Assert.That(result.ChoiceId, Is.EqualTo("SayHello"));
                Assert.That(result.LabelLineId, Is.EqualTo("7"));
                Assert.That(result.UnavailableReasonLineId, Is.EqualTo("8"));
                Assert.That(result.Label, Is.EqualTo("Say \"hello\""));
                Assert.That(result.TextScenarioId, Is.EqualTo("Next Scene"));
                Assert.That(result.AvailabilityCondition.Conditions[0].CompareValue, Is.EqualTo("a,b:c"));
                Assert.That(result.UnavailableReason, Is.EqualTo("Not \"yet\""));
            });
        }

        [Test]
        public void Formatter_ChoiceWithoutCondition_PreservesUnavailableMetadata()
        {
            CommandChoice command = new CommandChoice();
            command.Choices.Add(new ChoiceEntry
            {
                Label = "Locked",
                TargetType = ScenarioTargetType.TextScenario,
                TextScenarioId = "Next",
                UnavailableBehavior = UnavailableChoiceBehavior.Hidden,
                UnavailableReason = "Need key",
            });

            AssertRoundTrip(command, parsed =>
            {
                ChoiceEntry result = ((CommandChoice)parsed).Choices[0];
                Assert.That(result.AvailabilityCondition, Is.Null);
                Assert.That(result.UnavailableBehavior, Is.EqualTo(UnavailableChoiceBehavior.Hidden));
                Assert.That(result.UnavailableReason, Is.EqualTo("Need key"));
            });
        }

        private static void AssertRoundTrip(CommandBase command, System.Action<CommandBase> assert)
        {
            bool formatted = ScenarioCommandTextFormatter.TryFormat(command, out string source);
            Assert.That(formatted, Is.True);
            bool parsed = ScenarioTextParser.TryParse(source, "test",
                out System.Collections.Generic.List<CommandBase> commands,
                out System.Collections.Generic.List<string> errors);
            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(commands, Has.Count.EqualTo(1));
            assert(commands[0]);
        }
    }
}