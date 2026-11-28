using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.TestTools;

namespace ScenarioEngine.Tests
{
    public sealed class ScenarioTextParserTests
    {
        [TestCase("NAR: Hello there|#12|")]
        [TestCase("@dialogue speaker:NAR text:\"Hello there|#12|\"")]
        [TestCase("@dialogue NAR \"Hello there|#12|\"")]
        public void ParseDocument_TrailingDialogueMarker_SeparatesTextAndId(string source)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");
            Assert.That(document.Diagnostics, Is.Empty);
            CommandTextDialogue dialogue = (CommandTextDialogue)document.Commands[0];
            Assert.That(dialogue.DialogueLine, Is.EqualTo("Hello there"));
            Assert.That(dialogue.LineId, Is.EqualTo("12"));
        }

        [TestCase("NAR: Hello|#|")]
        [TestCase("NAR: Hello|#12")]
        [TestCase("NAR: Hello|#12|more|#13|")]
        [TestCase("@dialogue speaker:NAR text:\"Hello|#12|\" id:13")]
        [TestCase("@choice label:\"Leave|#12|\" target:End id:13")]
        public void ParseDocument_InvalidOrConflictingTextMarker_ReportsError(string source)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");
            Assert.That(document.Diagnostics, Is.Not.Empty);
            Assert.That(document.Commands, Is.Empty);
        }

        [Test]
        public void ParseDocument_ChoiceMarkersAndLiteralOpenings_PreserveProse()
        {
            const string source = "NAR: Literal ||#tag||\nNAR: Literal ||#tag|||#1|\n" +
                "@choice label:\"Leave|#2|\" target:End\n@choice \"Stay|#3|\" Other";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");
            Assert.That(document.Diagnostics, Is.Empty);
            Assert.That(((CommandTextDialogue)document.Commands[0]).DialogueLine, Is.EqualTo("Literal |#tag|"));
            Assert.That(((CommandTextDialogue)document.Commands[0]).StableLineId, Is.Null);
            Assert.That(((CommandTextDialogue)document.Commands[1]).DialogueLine, Is.EqualTo("Literal |#tag|"));
            Assert.That(((CommandTextDialogue)document.Commands[1]).LineId, Is.EqualTo("1"));
            CommandChoice choices = (CommandChoice)document.Commands[2];
            Assert.That(choices.Choices[0].Label, Is.EqualTo("Leave"));
            Assert.That(choices.Choices[0].LabelLineId, Is.EqualTo("2"));
            Assert.That(choices.Choices[0].ChoiceId, Is.Empty);
            Assert.That(choices.Choices[1].Label, Is.EqualTo("Stay"));
            Assert.That(choices.Choices[1].LabelLineId, Is.EqualTo("3"));
            Assert.That(choices.Choices[1].ChoiceId, Is.Empty);
        }

        [TestCase("@choice BuyMap \"Buy a map\" MarketBuy", "BuyMap")]
        [TestCase("@choice \"Buy a map\" MarketBuy", "")]
        [TestCase("@choice BuyMap \"Buy a map\" target:MarketBuy", "BuyMap")]
        [TestCase("@choice id:BuyMap label:\"Buy a map\" target:MarketBuy", "BuyMap")]
        [TestCase("@choice target:MarketBuy label:\"Buy a map\"", "")]
        public void TryParse_ChoiceForms_ReadOptionalChoiceIdLabelAndTarget(string source, string expectedChoiceId)
        {
            bool parsed = ScenarioTextParser.TryParse(source, "test", out List<CommandBase> commands, out List<string> errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            ChoiceEntry option = ((CommandChoice)commands[0]).Choices[0];
            Assert.That(option.ChoiceId, Is.EqualTo(expectedChoiceId));
            Assert.That(option.Label, Is.EqualTo("Buy a map"));
            Assert.That(option.TextScenarioId, Is.EqualTo("MarketBuy"));
        }

        [TestCase("@choice \"Left\" LeftRoom nest:true\n@choice \"Right\" RightRoom", true)]
        [TestCase("@choice \"Left\" LeftRoom nest:false\n@choice \"Right\" RightRoom", false)]
        [TestCase("@choice \"Left\" LeftRoom\n@choice \"Right\" RightRoom", false)]
        public void TryParse_NestOnTheFirstChoiceLine_AppliesToTheWholeChoice(string source, bool expected)
        {
            bool parsed = ScenarioTextParser.TryParse(source, "test", out List<CommandBase> commands, out List<string> errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            CommandChoice choice = (CommandChoice)commands[0];
            Assert.That(choice.Choices, Has.Count.EqualTo(2));
            Assert.That(choice.NestsTarget, Is.EqualTo(expected));
        }

        [TestCase("@choice \"Left\" LeftRoom\n@choice \"Right\" RightRoom nest:true", "first @choice line")]
        [TestCase("@choice \"Left\" LeftRoom nest:sometimes", "not a valid boolean")]
        public void ParseDocument_MisplacedOrInvalidNest_ReportsError(string source, string expectedError)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Commands.OfType<CommandChoice>().Any(choice => choice.NestsTarget), Is.False);
            Assert.That(document.Diagnostics.Select(diagnostic => diagnostic.Message), Has.Some.Contains(expectedError));
        }

        [Test]
        public void TryParse_ChoiceUnquotedLabelAndTarget_IsNotReadAsChoiceId()
        {
            bool parsed = ScenarioTextParser.TryParse("@choice Leave Market", "test", out List<CommandBase> commands, out List<string> errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            ChoiceEntry option = ((CommandChoice)commands[0]).Choices[0];
            Assert.That(option.ChoiceId, Is.Empty);
            Assert.That(option.Label, Is.EqualTo("Leave"));
            Assert.That(option.TextScenarioId, Is.EqualTo("Market"));
        }

        [TestCase("@choice 2Maps \"Buy a map\" MarketBuy")]
        [TestCase("@choice id:buy-map label:\"Buy a map\" target:MarketBuy")]
        public void TryParse_ChoiceIdWithInvalidCharacters_IsRejected(string source)
        {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex(@"\[ScenarioParser\] Line 1: @choice: choice ID"));
            bool parsed = ScenarioTextParser.TryParse(source, "test", out _, out List<string> errors);

            Assert.That(parsed, Is.False);
            Assert.That(string.Join("\n", errors), Does.Contain("must start with a letter"));
        }

        [Test]
        public void TryParse_ChoiceMarkers_GoToLabelAndReasonLineIdsNotChoiceId()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@choice BuyMap \"Buy a map|#4|\" MarketBuy condition:Gold:GreaterThan:10 reason:\"Needs gold||cash|#5|\"",
                "test", out List<CommandBase> commands, out List<string> errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            ChoiceEntry option = ((CommandChoice)commands[0]).Choices[0];
            Assert.That(option.ChoiceId, Is.EqualTo("BuyMap"));
            Assert.That(option.Label, Is.EqualTo("Buy a map"));
            Assert.That(option.LabelLineId, Is.EqualTo("4"));
            Assert.That(option.UnavailableReason, Is.EqualTo("Needs gold|cash"));
            Assert.That(option.UnavailableReasonLineId, Is.EqualTo("5"));
        }

        [TestCase("@dialogue NAR \"Hello there\"", null)]
        [TestCase("@dialogue NAR \"Hello there\" greeting", "greeting")]
        [TestCase("@dialogue speaker:NAR \"Hello there\" greeting", "greeting")]
        [TestCase("@dialogue NAR text:\"Hello there\" greeting", "greeting")]
        [TestCase("@dialogue id:greeting NAR \"Hello there\"", "greeting")]
        [TestCase("@dialogue id:greeting speaker:NAR text:\"Hello there\"", "greeting")]
        public void ParseDocument_Dialogue_BindsSpeakerAndTextBeforeOptionalId(string source, string stableId)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Diagnostics, Is.Empty);
            Assert.That(document.Commands, Has.Count.EqualTo(1));
            CommandTextDialogue dialogue = (CommandTextDialogue)document.Commands[0];
            Assert.That(dialogue.SpeakerId, Is.EqualTo("NAR"));
            Assert.That(dialogue.DialogueLine, Is.EqualTo("Hello there"));
            Assert.That(dialogue.StableLineId, Is.EqualTo(stableId));
            Assert.That(dialogue.LineId, Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void TryParse_SetAssignmentList_ReadsEveryOperatorAndValueKind()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@set HasMap=true; Gold-=10; Karma++; Lives--; Route?='market'; Name=\"Al \\\"B\\\"; it's\"; Score+=2.5; Saved=Gold;",
                "test", out var commands, out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            List<VariableAssignment> assignments = ((CommandSetVariable)commands[0]).Assignments;
            Assert.That(assignments, Has.Count.EqualTo(8));
            AssertAssignment(assignments[0], "HasMap", VariableAssignmentOperation.Assign, VariableValueKind.Bool, "true");
            AssertAssignment(assignments[1], "Gold", VariableAssignmentOperation.Subtract, VariableValueKind.Int, "10");
            AssertAssignment(assignments[2], "Karma", VariableAssignmentOperation.Add, VariableValueKind.Int, "1");
            AssertAssignment(assignments[3], "Lives", VariableAssignmentOperation.Subtract, VariableValueKind.Int, "1");
            AssertAssignment(assignments[4], "Route", VariableAssignmentOperation.AssignIfUnset, VariableValueKind.String, "market");
            AssertAssignment(assignments[5], "Name", VariableAssignmentOperation.Assign, VariableValueKind.String, "Al \"B\"; it's");
            AssertAssignment(assignments[6], "Score", VariableAssignmentOperation.Add, VariableValueKind.Float, "2.5");
            AssertAssignment(assignments[7], "Saved", VariableAssignmentOperation.Assign, VariableValueKind.Variable, "Gold");
        }

        [TestCase("Gold", "Column 5: Expected '=', '?=', '+=', '-=', '++' or '--' after 'Gold'.")]
        [TestCase("Gold=", "Column 6: Expected a value or expression.")]
        [TestCase("Gold=1 Karma=2", "Column 8: Expected ';' between assignments.")]
        [TestCase("Gold+=true", "Column 7: 'Gold+=' needs a number.")]
        [TestCase("Name='open", "Column 6: Text starting here has no closing '.")]
        [TestCase("1Gold=1", "Column 1: Expected a variable name.")]
        [TestCase("Gold=1e5", "Column 6: '1e5' is not a number. Use digits with an optional '.' part, such as 10 or -2.5.")]
        [TestCase("Gold=99999999999", "Column 6: '99999999999' is too large for a whole number.")]
        [TestCase("Route=market place", "Column 14: Unexpected 'place'. Quote text, or join values with an operator such as + or &&.")]
        [TestCase("Gold=Gold +", "Column 12: Expected a value after this point.")]
        [TestCase("Gold=floor(Gold)", "Column 6: Unknown function 'floor'. Available: abs, min, max, clamp, random.")]
        [TestCase("Gold=clamp(Gold, 0)", "Column 6: clamp() takes 3 values: clamp(x, low, high).")]
        [TestCase("Gold=(Gold + 1", "Column 6: This '(' has no matching ')'.")]
        public void TryParseAssignments_Malformed_ReportsColumn(string text, string expected)
        {
            Assert.That(ScenarioTextParser.TryParseAssignments(text, out _, out string error), Is.False);
            Assert.That(error, Is.EqualTo(expected));
        }

        [Test]
        public void TryParseAssignments_Calculations_StoreExpressionText_AndKeepLiteralKinds()
        {
            bool parsed = ScenarioTextParser.TryParseAssignments(
                "Gold = Gold - Price * 2; Karma += Bonus; Lives = -3; Damage = max(0, Attack - Defense); Roll = random(1, 6)",
                out List<VariableAssignment> assignments, out string error);

            Assert.That(parsed, Is.True, error);
            AssertAssignment(assignments[0], "Gold", VariableAssignmentOperation.Assign, VariableValueKind.Expression, "Gold - Price * 2");
            AssertAssignment(assignments[1], "Karma", VariableAssignmentOperation.Add, VariableValueKind.Variable, "Bonus");
            AssertAssignment(assignments[2], "Lives", VariableAssignmentOperation.Assign, VariableValueKind.Int, "-3");
            AssertAssignment(assignments[3], "Damage", VariableAssignmentOperation.Assign, VariableValueKind.Expression, "max(0, Attack - Defense)");
            AssertAssignment(assignments[4], "Roll", VariableAssignmentOperation.Assign, VariableValueKind.Expression, "random(1, 6)");
            Assert.That(VariableAssignment.Format(assignments),
                Is.EqualTo("Gold=Gold - Price * 2; Karma+=Bonus; Lives=-3; Damage=max(0, Attack - Defense); Roll=random(1, 6)"));
        }

        [Test]
        public void TryParse_RemovedNamedSetForm_ExplainsTheNewSyntax()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"Line 1: @set key= value= type= was replaced\. Write the assignment directly"));
            bool parsed = ScenarioTextParser.TryParse("@set key=HasKey value=true type=bool", "test",
                out var commands, out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [TestCase("@branch condition:\"HasKey:IsTrue\" true=Rich", "Write 'true:Rich' instead of 'true=Rich'")]
        [TestCase("@choice label=\"Go\" target:End", "Write 'label:\"Go\"' instead of 'label=\"Go\"'")]
        public void TryParse_OldEqualsArgument_ShowsColonSpelling(string source, string hint)
        {
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape("named arguments use ':' now. " + hint)));
            bool parsed = ScenarioTextParser.TryParse(source, "test", out _, out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [Test]
        public void TryParse_IfConditions_OnBranchesAndChoices()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@branch if:\"Gold >= 10 && !HasMap\" Rich Poor\n" +
                "@nestbranch if:\"Name == 'Ann'\" true:Greet\n" +
                "@choice BuyMap \"Buy a map\" Market if:\"Gold >= Price\" set:\"Gold -= Price; HasMap = true\"",
                "test", out var commands, out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            CommandGoToTextBranch branch = (CommandGoToTextBranch)commands[0];
            Assert.That(branch.Condition.Expression, Is.EqualTo("Gold >= 10 && !HasMap"));
            Assert.That(branch.Condition.Conditions, Is.Empty);
            Assert.That(branch.ScenarioIdIfTrue, Is.EqualTo("Rich"));
            Assert.That(branch.ScenarioIdIfFalse, Is.EqualTo("Poor"));
            Assert.That(((CommandNestTextScenarioBranch)commands[1]).Condition.Expression, Is.EqualTo("Name == 'Ann'"));
            ChoiceEntry option = ((CommandChoice)commands[2]).Choices[0];
            Assert.That(option.AvailabilityCondition.Expression, Is.EqualTo("Gold >= Price"));
            AssertAssignment(option.Assignments[0], "Gold", VariableAssignmentOperation.Subtract, VariableValueKind.Variable, "Price");
        }

        [TestCase("@branch if:\"Gold > 1\" condition:\"Gold:GreaterThan:1\" true:A", "use if: or condition:, not both")]
        [TestCase("@choice Go A if:\"Gold > 1\" logic:Any", "use if: or condition:, not both")]
        [TestCase("@branch if:\"random(1, 6) > 3\" true:A", "random() can only be used in @set or set:")]
        [TestCase("@branch if:\"Gold > 1\" A B C", "too many positional arguments; expected at most 2")]
        public void TryParse_InvalidIfConditions_AreRejected(string source, string expected)
        {
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(expected)));
            Assert.That(ScenarioTextParser.TryParse(source, "test", out _, out _), Is.False);
        }

        [TestCase("@branch if:\"Gold >< 1\" true:A", 19, 19)]
        [TestCase("@set Gold = Gold +* 2", 19, 19)]
        [TestCase("@choice Go A set:\"Gold = 1 Karma = 2\"", 28, 32)]
        public void ParseDocument_ExpressionErrors_UnderlineTheOffendingToken(string source, int startColumn, int endColumn)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(document.Diagnostics[0].StartColumn, Is.EqualTo(startColumn), document.Diagnostics[0].Message);
            Assert.That(document.Diagnostics[0].EndColumn, Is.EqualTo(endColumn));
        }

        [Test]
        public void TryParse_ColonsInPositionalValues_StayPositional()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@log Note: check the gate\n" +
                "@branch Gold:GreaterThan:10 All Rich Poor\n" +
                "@branch HasKey:IsTrue true:Rich",
                "test", out var commands, out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(((CommandLog)commands[0]).Message, Is.EqualTo("Note: check the gate"));
            CommandGoToTextBranch numeric = (CommandGoToTextBranch)commands[1];
            Assert.That(numeric.Condition.Conditions[0].VariableKey, Is.EqualTo("Gold"));
            Assert.That(numeric.ScenarioIdIfFalse, Is.EqualTo("Poor"));
            Assert.That(((CommandGoToTextBranch)commands[2]).Condition.Conditions[0].VariableKey, Is.EqualTo("HasKey"));
        }

        [Test]
        public void TryParse_MisspelledArgumentName_IsReportedAsUnknown()
        {
            LogAssert.Expect(LogType.Error, new Regex("@branch: unknown named argument 'tru'"));
            bool parsed = ScenarioTextParser.TryParse("@branch condition:\"HasKey:IsTrue\" tru:Rich", "test",
                out _, out _);

            Assert.That(parsed, Is.False);
        }

        [Test]
        public void TryParse_ConditionsUseSemicolons_AndCommasStayInValues()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@branch condition:\"Gold:GreaterThan:10; Name:Equals:Smith, Alex; Code:Equals:a\\;b\" logic:Any true:Rich false:Poor\n" +
                "@choice BuyMap \"Buy a map\" Market condition:\"Gold:GreaterThan:9; HasStall:IsTrue\" set:\"HasMap=true; Gold-=10\"",
                "test", out var commands, out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            List<ScenarioCondition> conditions = ((CommandGoToTextBranch)commands[0]).Condition.Conditions;
            Assert.That(conditions, Has.Count.EqualTo(3));
            Assert.That(conditions[1].CompareValue, Is.EqualTo("Smith, Alex"));
            Assert.That(conditions[2].CompareValue, Is.EqualTo("a;b"));
            ChoiceEntry option = ((CommandChoice)commands[1]).Choices[0];
            Assert.That(option.AvailabilityCondition.Conditions, Has.Count.EqualTo(2));
            Assert.That(VariableAssignment.Format(option.Assignments), Is.EqualTo("HasMap=true; Gold-=10"));
        }

        [TestCase("@branch condition:DoorOpen:IsTrue,Gold:GreaterThan:10 true:A")]
        [TestCase("@choice label:Go target:A condition:DoorOpen:IsTrue,Gold:GreaterThan:10")]
        public void TryParse_CommaBetweenConditions_AsksForSemicolons(string source)
        {
            LogAssert.Expect(LogType.Error, new Regex(@"uses ','\. Use ';' between conditions"));
            Assert.That(ScenarioTextParser.TryParse(source, "test", out _, out _), Is.False);
        }

        [Test]
        public void TryParse_InvalidChoiceSet_ReportsTheChoiceLine()
        {
            LogAssert.Expect(LogType.Error, new Regex(@"Line 1: @choice set: Column 8: Expected a value or expression\."));
            Assert.That(ScenarioTextParser.TryParse("@choice label:Go target:A set:\"HasMap=\"", "test", out _, out _), Is.False);
        }

        private static void AssertAssignment(VariableAssignment assignment, string key, VariableAssignmentOperation operation,
            VariableValueKind kind, string value)
        {
            Assert.That(assignment.VariableKey, Is.EqualTo(key));
            Assert.That(assignment.Operation, Is.EqualTo(operation));
            Assert.That(assignment.ValueKind, Is.EqualTo(kind));
            Assert.That(assignment.Value, Is.EqualTo(value));
        }

        [Test]
        public void TryParse_UnterminatedQuote_ReturnsErrorAndNoCommand()
        {
            LogAssert.Expect(LogType.Error, "[ScenarioParser] Line 1: Unterminated quoted argument.");
            bool parsed = ScenarioTextParser.TryParse("@log msg:\"unterminated", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Is.Not.Empty);
        }

        [Test]
        public void TryParse_EscapedQuotesAndBackslash_PreservesNamedArgumentValue()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@log msg:\"He said \\\"yes indeed\\\" at C:\\\\Scenes\"", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(commands, Has.Count.EqualTo(1));
            CommandLog command = commands[0] as CommandLog;
            Assert.That(command, Is.Not.Null);
            Assert.That(command.Message, Is.EqualTo("He said \"yes indeed\" at C:\\Scenes"));
        }

        [Test]
        public void TryParse_QuotedPositionalValueContainingEquals_PreservesValue()
        {
            bool parsed = ScenarioTextParser.TryParse("@log \"Open=Door\"", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(((CommandLog)commands[0]).Message, Is.EqualTo("Open=Door"));
        }

        [TestCase("@delay time:1 typo:2", "[ScenarioParser] Line 1: @delay: unknown named argument 'typo'.")]
        [TestCase("@delay time:1 time:2", "[ScenarioParser] Line 1: @delay: duplicate named argument 'time'.")]
        [TestCase("@goto Target Extra", "[ScenarioParser] Line 1: @goto: too many positional arguments; expected at most 1.")]
        [TestCase("@unknown value:1", "[ScenarioParser] Line 1: Unknown command '@unknown'. If this is a project-specific command, register it via ScenarioTextParser.RegisterKeyword(\"unknown\", ...).")]
        public void TryParse_InvalidSyntax_ReturnsNoExecutableCommands(string source, string expectedLog)
        {
            LogAssert.Expect(LogType.Error, expectedLog);

            bool parsed = ScenarioTextParser.TryParse(source, "test", out var commands, out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Is.Not.Empty);
        }

        [Test]
        public void TryParse_ErrorBetweenValidCommands_ReturnsNoExecutableCommands()
        {
            const string source = "@log msg:\"before\"\n@delay time:invalid\n@log msg:\"after\"";
            LogAssert.Expect(LogType.Error, "[ScenarioParser] Line 2: @delay: 'invalid' is not a valid number.");

            bool parsed = ScenarioTextParser.TryParse(source, "test", out var commands, out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [Test]
        public void TryParse_Warning_RemainsSuccessful()
        {
            LogAssert.Expect(LogType.Warning, "[ScenarioParser] Line 1: @log: empty message.");

            bool parsed = ScenarioTextParser.TryParse("@log", "test", out var commands, out var errors);

            Assert.That(parsed, Is.True);
            Assert.That(commands, Has.Count.EqualTo(1));
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [TestCase("NAR: Hi {Name", 9, 9, "'{' has no closing '}'")]
        [TestCase("@dialogue speaker:NAR text:\"Hi {}\"", 32, 33, "The placeholder is empty")]
        [TestCase("@choice label:\"Pay {Gold; 1}\" target:End", 25, 25, "';' cannot appear in a text placeholder")]
        [TestCase("@choice label:\"Go\" target:End reason:\"Needs {random(1, 6)}\"", 45, 58, "random() cannot be used in text")]
        [TestCase("@choice label:\"About {Gold} coins\" target:End reason:\"{Gold\"", 55, 55, "'{' has no closing '}'")]
        [TestCase("@choice reason:\"Pay {Gold} first\" \"Pay {Gold\" End", 40, 40, "'{' has no closing '}'")]
        public void TryParseWithDiagnostics_InvalidTextPlaceholder_UnderlinesIt(string source, int startColumn, int endColumn, string message)
        {
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(message)));
            bool parsed = ScenarioTextParser.TryParseWithDiagnostics(source, "test", out List<CommandBase> commands,
                out List<ScenarioDiagnostic> diagnostics);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(diagnostics, Has.Count.EqualTo(1));
            Assert.That(diagnostics[0].Code, Is.EqualTo("SCN-PARSE"));
            Assert.That(diagnostics[0].Message, Does.StartWith(message));
            Assert.That(diagnostics[0].StartColumn, Is.EqualTo(startColumn));
            Assert.That(diagnostics[0].EndColumn, Is.EqualTo(endColumn));
        }

        [TestCase("NAR: Door: {HasKey || HasPass}", "Door: {HasKey || HasPass}", null)]
        [TestCase("NAR: A || B is {HasKey || HasPass}|#7|", "A | B is {HasKey || HasPass}", "7")]
        [TestCase("@dialogue speaker:NAR text:\"{HasKey || HasPass}\"", "{HasKey || HasPass}", null)]
        public void ParseDocument_LogicalOrInsideAPlaceholder_IsNotReadAsAnEscapedPipe(string source, string expectedText, string expectedId)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Diagnostics, Is.Empty);
            CommandTextDialogue dialogue = (CommandTextDialogue)document.Commands[0];
            Assert.That(dialogue.DialogueLine, Is.EqualTo(expectedText));
            Assert.That(dialogue.StableLineId, Is.EqualTo(expectedId));
        }

        [Test]
        public void ParseDocument_SpeakerLine_KeepsExpressionEscapesInsideAPlaceholderAndDecodesTheRest()
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(
                "NAR: Line one\\nLine two: {\"He said \\\"Hi\\\".\"}", "test");

            Assert.That(document.Diagnostics, Is.Empty);
            string text = ((CommandTextDialogue)document.Commands[0]).DialogueLine;
            Assert.That(text, Is.EqualTo("Line one\nLine two: {\"He said \\\"Hi\\\".\"}"));
            Assert.That(ScenarioPlaceholderText.TryFill(text, new ScenarioExpressionInputs { Blackboard = new ScenarioBlackboard() },
                out string shownText, out string error), Is.True, error);
            Assert.That(shownText, Is.EqualTo("Line one\nLine two: He said \"Hi\"."));
        }

        [TestCase("@choice label:\"A | B {Gold}\" target:End reason:\"A || B {Gold\"", "has no closing")]
        [TestCase("  @choice label:\"Buy\" target:End reason:\"A || B {target()}\"", "Unknown function 'target'")]
        [TestCase("@choice reason:\"A | B {Gold}\" \"A || B {Gold\" End", "has no closing")]
        [TestCase("@dialogue NAR \"A || B {Gold\" \"A | B {Gold\"", "has no closing")]
        public void TryParseWithDiagnostics_PlaceholderErrorInAnArgumentWithEscapedPipes_UnderlinesTheWholeLine(string source, string message)
        {
            LogAssert.Expect(LogType.Error, new Regex(message));

            ScenarioTextParser.TryParseWithDiagnostics(source, "test", out _, out List<ScenarioDiagnostic> diagnostics);

            Assert.That(diagnostics, Has.Count.EqualTo(1));
            Assert.That(diagnostics[0].StartColumn, Is.EqualTo(source.Length - source.TrimStart().Length + 1));
            Assert.That(diagnostics[0].EndColumn, Is.EqualTo(source.Length));
        }

        [Test]
        public void ParseDocument_LogicalOrInChoiceTexts_IsNotReadAsAnEscapedPipe()
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(
                "@choice label:\"Open ({HasKey || HasPass})|#3|\" target:End reason:\"{A || B} || none\"", "test");

            Assert.That(document.Diagnostics, Is.Empty);
            ChoiceEntry option = ((CommandChoice)document.Commands[0]).Choices[0];
            Assert.That(option.Label, Is.EqualTo("Open ({HasKey || HasPass})"));
            Assert.That(option.LabelLineId, Is.EqualTo("3"));
            Assert.That(option.UnavailableReason, Is.EqualTo("{A || B} | none"));
        }

        [Test]
        public void TryParse_TextInput_ReadsTheVariableAndTheDefaultText()
        {
            bool parsed = ScenarioTextParser.TryParse("@input MCName default:\"Alex Smith\"\n@input variable:Nick", "test",
                out List<CommandBase> commands, out List<string> errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            CommandTextInput withDefault = (CommandTextInput)commands[0];
            Assert.That(withDefault.VariableKey, Is.EqualTo("MCName"));
            Assert.That(withDefault.DefaultText, Is.EqualTo("Alex Smith"));
            Assert.That(((CommandTextInput)commands[1]).VariableKey, Is.EqualTo("Nick"));
        }

        [Test]
        public void TryParseWithDiagnostics_InvalidValue_ReportsExactLine()
        {
            LogAssert.Expect(LogType.Error, "[ScenarioParser] Line 2: @set: Column 6: Expected a value or expression.");
            bool parsed = ScenarioTextParser.TryParseWithDiagnostics("// comment\n@set Flag=", "test",
                out var commands, out var diagnostics);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(diagnostics, Has.Count.EqualTo(1));
            Assert.That(diagnostics[0].Line, Is.EqualTo(2));
            Assert.That(diagnostics[0].Code, Is.EqualTo("SCN-PARSE"));
        }

        [Test]
        public void ParseDocument_MixedExternalSource_PreservesUnknownTriviaAndChoiceSpan()
        {
            const string source = "# authored externally\r\n@delay time:2.0\r\n@future key:keep\r\n\r\n@choice First \"One\" End\r\n@choice Second \"Two\" End";

            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Text, Is.EqualTo(source));
            Assert.That(document.NewLine, Is.EqualTo("\r\n"));
            Assert.That(document.Commands, Has.Count.EqualTo(2));
            bool preservedTrivia = false;
            bool preservedUnknown = false;
            for (int nodeIndex = 0; nodeIndex < document.Nodes.Count; nodeIndex++)
            {
                ScenarioTextDocumentNode node = document.Nodes[nodeIndex];
                preservedTrivia |= node.Kind == ScenarioTextDocumentNodeKind.Trivia &&
                                   node.RawText == "# authored externally";
                preservedUnknown |= node.Kind == ScenarioTextDocumentNodeKind.Error &&
                                    node.RawText == "@future key:keep";
            }

            Assert.That(preservedTrivia, Is.True);
            Assert.That(preservedUnknown, Is.True);
            Assert.That(document.TryGetCommandNode(1, out ScenarioTextDocumentNode choice), Is.True);
            Assert.That(choice.RawText, Is.EqualTo("@choice First \"One\" End\r\n@choice Second \"Two\" End"));
        }

        [Test]
        public void ParseDocument_ErrorBetweenValidCommands_RetainsEditableCommandNodes()
        {
            const string source = "@log msg:\"before\"\n@delay time:invalid\n@log msg:\"after\"";

            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Commands, Has.Count.EqualTo(2));
            Assert.That(document.Diagnostics, Has.Count.EqualTo(1));
            Assert.That(document.TryGetCommandNode(0, out _), Is.True);
            Assert.That(document.TryGetCommandNode(1, out _), Is.True);
        }

        [Test]
        public void TryParse_ChoiceWithSoScenarioTargetType_PreservesTargetKind()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@choice id:Open label:\"Open\" target:AssetTarget targettype:SoScenario", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            CommandChoice choice = commands[0] as CommandChoice;
            Assert.That(choice.Choices[0].TargetType, Is.EqualTo(ScenarioTargetType.SoScenario));
            Assert.That(choice.Choices[0].SoScenarioId, Is.EqualTo("AssetTarget"));
        }

        [Test]
        public void TryParse_BranchesWithSoScenarioTargetType_CreateSoScenarioCommands()
        {
            const string source =
                "@branch condition:DoorOpen:IsTrue true:GoInside false:WalkAway targettype:SoScenario\n" +
                "@nestbranch DoorOpen:IsTrue All GoInside WalkAway targettype:SoScenario";

            bool parsed = ScenarioTextParser.TryParse(source, "test", out var commands, out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(commands, Has.Count.EqualTo(2));
            Assert.That(commands[0], Is.TypeOf<CommandGoToBranch>());
            Assert.That(commands[1], Is.TypeOf<CommandNestScenarioBranch>());
            CommandNestScenarioBranch nestBranch = (CommandNestScenarioBranch)commands[1];
            Assert.That(nestBranch.ScenarioIdIfTrue, Is.EqualTo("GoInside"));
            Assert.That(nestBranch.ScenarioIdIfFalse, Is.EqualTo("WalkAway"));
        }

        [Test]
        public void ParseDocument_MalformedChoiceAfterValidChoice_PreservesMalformedLineOutsideCommandSpan()
        {
            const string source = "@choice id:First label:\"First\" target:Next\n@choice id:Broken label:\"Broken\"\n@choice id:Last label:\"Last\" target:End";

            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

            Assert.That(document.Commands, Has.Count.EqualTo(2));
            Assert.That(((CommandChoice)document.Commands[0]).Choices, Has.Count.EqualTo(1));
            Assert.That(((CommandChoice)document.Commands[1]).Choices, Has.Count.EqualTo(1));
            Assert.That(document.TryGetCommandNode(0, out ScenarioTextDocumentNode choice), Is.True);
            Assert.That(choice.RawText, Is.EqualTo("@choice id:First label:\"First\" target:Next"));
            Assert.That(document.Nodes[1].RawText, Is.EqualTo("@choice id:Broken label:\"Broken\""));
        }

        [Test]
        public void TryParse_RawMultilineDialogue_IsRejectedWithoutPartialCommand()
        {
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("Unrecognised line"));

            bool parsed = ScenarioTextParser.TryParse("NAR: First line\nsecond line", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [Test]
        public void TryParse_EncodedDialogueNewline_RoundTripsAsSemanticNewline()
        {
            bool parsed = ScenarioTextParser.TryParse("NAR: First\\nSecond", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(((CommandTextDialogue)commands[0]).DialogueLine, Is.EqualTo("First\nSecond"));
        }

        [Test]
        public void TryParseWithDiagnostics_UnknownArgument_ReportsArgumentColumns()
        {
            LogAssert.Expect(LogType.Error, "[ScenarioParser] Line 1: @delay: unknown named argument 'typo'.");

            ScenarioTextParser.TryParseWithDiagnostics("  @delay time:1 typo:2", "test", out _,
                out var diagnostics);

            Assert.That(diagnostics, Has.Count.EqualTo(1));
            Assert.That(diagnostics[0].StartColumn, Is.EqualTo(17));
            Assert.That(diagnostics[0].EndColumn, Is.EqualTo(20));
        }

        [Test]
        public void TryParse_ChoiceWithNamedLabelTargetAndPositionalId_PreservesId()
        {
            bool parsed = ScenarioTextParser.TryParse("@choice label:Go target:End MyId", "test",
                out var commands, out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(((CommandChoice)commands[0]).Choices[0].ChoiceId, Is.EqualTo("MyId"));
        }

        [Test]
        public void TryParse_ChoiceInvalidLogicWithoutCondition_IsRejected()
        {
            LogAssert.Expect(LogType.Error,
                "[ScenarioParser] Line 1: @choice logic 'BadLogic' is invalid. Use All or Any.");

            bool parsed = ScenarioTextParser.TryParse(
                "@choice label:\"Continue\" target:\"Next\" logic:BadLogic", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Has.Count.EqualTo(1));
        }

        [Test]
        public void TryParse_ChoiceValidLogicWithoutCondition_IsAccepted()
        {
            bool parsed = ScenarioTextParser.TryParse(
                "@choice label:\"Continue\" target:\"Next\" logic:Any", "test", out var commands,
                out var errors);

            Assert.That(parsed, Is.True, string.Join("\n", errors));
            Assert.That(commands, Has.Count.EqualTo(1));
        }

    }
}