using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEngine;
using UnityEngine.TestTools;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class TranslatedTextRunTests
    {
        private readonly List<Object> _created = new List<Object>();
        private readonly Dictionary<string, string> _spanish = new Dictionary<string, string>();
        private readonly List<(string ScenarioId, string TextId, string SourceText)> _lookups =
            new List<(string ScenarioId, string TextId, string SourceText)>();
        private readonly List<ScenarioDialogueRequest> _shownLines = new List<ScenarioDialogueRequest>();
        private readonly List<ResolvedChoice> _shownChoices = new List<ResolvedChoice>();
        private ScenarioRunner _runner;
        private ScenarioDatabase _database;

        [SetUp]
        public void SetUp()
        {
            GameObject runnerObject = new GameObject("Scenario Runner");
            _created.Add(runnerObject);
            _runner = runnerObject.AddComponent<ScenarioRunner>();
            _database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(_database);
            _database.Characters = TestCharacterCasts.With(new CharacterRecord("NAR", "Narrator"),
                new CharacterRecord("SMITH", "Smith of {Town}"));
            _created.Add(_database.Characters);
            _runner.Database = _database;
            _runner.SetCommandPreparer(new EmptyCommandPreparer());
            _runner.OnDialogueRequested = (request, _) =>
            {
                _shownLines.Add(request);
                return UniTask.CompletedTask;
            };
            _runner.OnChoiceRequested = (choices, _) =>
            {
                _shownChoices.AddRange(choices);
                return UniTask.FromResult(choices.FindIndex(choice => choice.IsEnabled));
            };
        }

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
            {
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            }

            _created.Clear();
            _spanish.Clear();
            _lookups.Clear();
            _shownLines.Clear();
            _shownChoices.Clear();
        }

        [Test]
        public async Task TranslatedScenario_ShowsEveryTextWithItsPlaceholdersFilled()
        {
            SoScenario start = NewShopScenario();
            CommandTextDialogue line = (CommandTextDialogue)start.Commands[1];
            ChoiceEntry buy = ((CommandChoice)start.Commands[2]).Choices[0];
            ChoiceEntry leave = ((CommandChoice)start.Commands[2]).Choices[1];
            ScenarioTextIds.Apply(start.Commands);
            _spanish["~n.SMITH"] = "Herrero de {Town}";
            _spanish[line.LineId] = "Tienes {Gold} monedas en {Town}.";
            _spanish[buy.LabelLineId] = "Comprar por {Price}";
            _spanish[buy.UnavailableReasonLineId] = "Te faltan {Price - Gold}";
            _spanish[leave.LabelLineId] = "Salir con {Gold}";
            _runner.FindTranslatedText = FindSpanish;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            ScenarioDialogueRequest shown = _shownLines.Single();
            Assert.That(shown.Speaker.Id, Is.EqualTo("SMITH"));
            Assert.That(shown.SpeakerName, Is.EqualTo("Herrero de Toledo"));
            Assert.That(shown.Line, Is.EqualTo("Tienes 5 monedas en Toledo."));
            Assert.That((shown.ScenarioId, shown.LineId), Is.EqualTo((start.ScenarioId, line.LineId)));
            Assert.That(shown.SourceLine, Is.EqualTo("You have {Gold} coins in {Town}."));
            Assert.That(_shownChoices.Select(choice => choice.Label), Is.EqualTo(new[] { "Comprar por 9", "Salir con 5" }));
            Assert.That(_shownChoices.Select(choice => choice.UnavailableReason), Is.EqualTo(new[] { "Te faltan 4", null }));
        }

        [Test]
        public async Task ResolvedChoice_CarriesTheIdsAndUnfilledSourceTextsOfItsLabelAndReason()
        {
            SoScenario start = NewShopScenario();
            ChoiceEntry buy = ((CommandChoice)start.Commands[2]).Choices[0];
            buy.StableUnavailableReasonLineId = "12";

            await _runner.PlayScenarioAsync(start);

            Assert.That(_shownChoices[0].ScenarioId, Is.EqualTo(start.ScenarioId));
            Assert.That(_shownChoices[0].LabelLineId, Is.EqualTo(buy.LabelLineId).And.StartsWith("~c."));
            Assert.That(_shownChoices[0].SourceLabel, Is.EqualTo("Buy for {Price}"));
            Assert.That(_shownChoices[0].Label, Is.EqualTo("Buy for 9"));
            Assert.That(_shownChoices[0].UnavailableReasonLineId, Is.EqualTo("12"));
            Assert.That(_shownChoices[0].SourceUnavailableReason, Is.EqualTo("You need {Price - Gold} more"));
            Assert.That(_shownChoices[0].UnavailableReason, Is.EqualTo("You need 4 more"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("  ")]
        public async Task TextWithoutATranslation_ShowsTheSourceTextAndLogsNothing(string notTranslated)
        {
            SoScenario start = NewShopScenario();
            _runner.FindTranslatedText = (_, _, _) => notTranslated;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            AssertShopShowsSourceTexts();
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public async Task Lookup_GetsTheUnfilledSourceOfShownTextsOnly()
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(Option("Hidden {Gold}", "Gold > 9", "Hidden reason", UnavailableChoiceBehavior.Hidden));
            choice.Choices.Add(Option("Disabled", "Gold > 9", "Needs {10 - Gold}", UnavailableChoiceBehavior.Disabled));
            choice.Choices.Add(Option("Disabled, no reason", "Gold > 9", "", UnavailableChoiceBehavior.Disabled));
            choice.Choices.Add(Option("Enabled", "Gold > 1", "Unused reason", UnavailableChoiceBehavior.Disabled));
            NewScenario("End");
            SoScenario start = NewScenario("Start", Set("Gold", VariableValueKind.Int, "5"), Line("You have {Gold}."), choice);
            _runner.FindTranslatedText = FindSpanish;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_lookups, Is.EqualTo(new[]
            {
                ("", "~n.NAR", "Narrator"),
                ("Start", ((CommandTextDialogue)start.Commands[1]).LineId, "You have {Gold}."),
                ("Start", choice.Choices[1].LabelLineId, "Disabled"),
                ("Start", choice.Choices[1].UnavailableReasonLineId, "Needs {10 - Gold}"),
                ("Start", choice.Choices[2].LabelLineId, "Disabled, no reason"),
                ("Start", choice.Choices[3].LabelLineId, "Enabled"),
            }));
        }

        [Test]
        public async Task Lookup_IsNotAskedInAHeadlessRun()
        {
            SoScenario start = NewShopScenario();
            _runner.OnDialogueRequested = null;
            _runner.OnChoiceRequested = null;
            _runner.FindTranslatedText = FindSpanish;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start, new ScenarioRunOptions { AllowHeadlessFallback = true });

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_lookups, Is.Empty);
        }

        [Test]
        public async Task LanguageSwitchedBetweenTwoLines_ShowsTheNextLineInTheNewLanguage()
        {
            string language = "es";
            SoScenario start = NewScenario("Start", Line("Hello."), new CallbackCommand(() => language = "fr"), Line("Hello."));
            _runner.FindTranslatedText = (_, _, sourceText) => $"{language}: {sourceText}";

            await _runner.PlayScenarioAsync(start);

            Assert.That(_shownLines.Select(shown => shown.Line), Is.EqualTo(new[] { "es: Hello.", "fr: Hello." }));
            Assert.That(_shownLines.Select(shown => shown.SpeakerName), Is.EqualTo(new[] { "es: Narrator", "fr: Narrator" }));
        }

        [Test]
        public async Task FastForwardedLine_ShowsItsTranslation()
        {
            SoScenario start = NewScenario("Start", new CallbackCommand(() => _runner.TriggerFastForward()), Line("Hello."));
            _runner.FindTranslatedText = (_, _, sourceText) => $"es: {sourceText}";

            await _runner.PlayScenarioAsync(start);

            Assert.That(_shownLines.Single().Line, Is.EqualTo("es: Hello."));
        }

        [Test]
        public async Task SameStableIdInTwoScenarios_ShowsEachScenariosOwnTranslation()
        {
            CommandTextDialogue hello = Line("Hello.");
            CommandTextDialogue goodbye = Line("Goodbye.");
            hello.StableLineId = "1";
            goodbye.StableLineId = "1";
            NewScenario("End", goodbye);
            SoScenario start = NewScenario("Start", hello, new CommandGoToScenario { TargetScenarioId = "End" });
            Dictionary<(string, string), string> spanish = new Dictionary<(string, string), string>
            {
                [("Start", "1")] = "Hola.",
                [("End", "1")] = "Adiós.",
            };
            _runner.FindTranslatedText = (scenarioId, textId, _) => spanish.GetValueOrDefault((scenarioId, textId));

            await _runner.PlayScenarioAsync(start);

            Assert.That(_shownLines.Select(shown => shown.Line), Is.EqualTo(new[] { "Hola.", "Adiós." }));
        }

        [TestCase("Hola {Gold", "has no closing")]
        [TestCase("Hola {Gold - Town}", "could not be worked out")]
        [TestCase("Hola {gold}", "'gold'")]
        [TestCase("Hola {Gold + Silver}", "'Silver'")]
        [TestCase("throw", "The table is closed")]
        public async Task TranslationThatCannotBeShown_ShowsTheSourceTextAndLogsOncePerRun(string translation, string problem)
        {
            SoScenario start = NewScenario("Start", Set("Gold", VariableValueKind.Int, "5"), Set("Town", VariableValueKind.String, "Toledo"),
                Line("Hi {Gold}."), Line("Hi {Gold}."));
            ScenarioTextIds.Apply(start.Commands);
            string lineId = ((CommandTextDialogue)start.Commands[2]).LineId;
            _runner.FindTranslatedText = (_, textId, _) =>
            {
                if (textId != lineId) return null;
                return translation == "throw" ? throw new InvalidOperationException("The table is closed") : translation;
            };

            for (int run = 0; run < 2; run++)
            {
                LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(lineId) + "(.|\n)*" + problem));
                ScenarioRunResult result = await _runner.PlayScenarioAsync(start);
                Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            }

            LogAssert.NoUnexpectedReceived();
            Assert.That(_shownLines.Select(shown => shown.Line), Is.EqualTo(new[] { "Hi 5.", "Hi 5.", "Hi 5.", "Hi 5." }));
        }

        [Test]
        public async Task TranslationWithAnUnsetVariable_IsShownWhenTheVariableIsInferredOrInTheSourceText()
        {
            _database.InferredVariables.Add(new InferredVariable { Key = "Silver", Type = VariableType.Int });
            _runner.FindTranslatedText = (_, _, sourceText) => sourceText == "Hi {Title}." ? "Hola {Title}, {Silver}." : null;

            await _runner.PlayScenarioAsync(NewScenario("Start", Line("Hi {Title}.")));

            Assert.That(_shownLines.Single().Line, Is.EqualTo("Hola , 0."));
            LogAssert.NoUnexpectedReceived();
        }

        [TestCase("Narrator", 0)]
        [TestCase("Hello.", 0)]
        [TestCase("Buy", 1)]
        public async Task LookupThatStopsTheRun_ShowsNothingMore(string stopAtText, int linesShownBefore)
        {
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(Option("Buy", null, null, UnavailableChoiceBehavior.Disabled));
            NewScenario("End");
            SoScenario start = NewScenario("Start", Line("Hello."), choice);
            _runner.FindTranslatedText = (_, _, sourceText) =>
            {
                if (sourceText == stopAtText) _runner.StopScenario();
                return null;
            };

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(_shownLines, Has.Count.EqualTo(linesShownBefore));
            Assert.That(_shownChoices, Is.Empty);
        }

        [Test]
        public async Task BrokenTranslationsOfChoiceTextsAndSpeakerName_ShowTheSourceTexts()
        {
            SoScenario start = NewShopScenario();
            _runner.FindTranslatedText = (_, _, _) => "{";
            for (int text = 0; text < 5; text++) LogAssert.Expect(LogType.Error, new Regex("has no closing"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            AssertShopShowsSourceTexts();
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public async Task TranslatedLabelThatShowsNoText_ShowsTheSourceLabel()
        {
            SoScenario start = NewShopScenario();
            start.Commands.Insert(0, Set("Nothing", VariableValueKind.String, ""));
            ChoiceEntry leave = ((CommandChoice)start.Commands[3]).Choices[1];
            ScenarioTextIds.Apply(start.Commands);
            _spanish[leave.LabelLineId] = "{Nothing}";
            _runner.FindTranslatedText = FindSpanish;
            LogAssert.Expect(LogType.Error, new Regex(Regex.Escape(leave.LabelLineId) + ".*shows no text"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_shownChoices[1].Label, Is.EqualTo("Leave with 5"));
        }

        [Test]
        public async Task TranslatedSpeakerNameThatShowsNoText_ShowsTheCharacterId()
        {
            _spanish["~n.NAR"] = "{Nothing}";
            _runner.FindTranslatedText = FindSpanish;

            await _runner.PlayScenarioAsync(NewScenario("Start", Set("Nothing", VariableValueKind.String, ""), Line("Hello.")));

            Assert.That(_shownLines.Single().SpeakerName, Is.EqualTo("NAR"));
        }

        [Test]
        public async Task SourceTextThatCannotBeFilled_FailsTheLineEvenWithATranslation()
        {
            _runner.FindTranslatedText = (_, _, _) => "Hola.";
            LogAssert.Expect(LogType.Error, new Regex(@"\[CommandTextDialogue\].*'\{Town - 1\}' could not be worked out"));
            LogAssert.Expect(LogType.Error, new Regex(@"\[ScenarioRunner\].*'\{Town - 1\}' could not be worked out"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(
                NewScenario("Start", Set("Town", VariableValueKind.String, "Toledo"), Line("Hi {Town - 1}.")));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(_shownLines, Is.Empty);
        }

        [Test]
        public async Task EventsTraceAndDecisions_AreTheSameWithAndWithoutALookup()
        {
            SoScenario start = NewShopScenario();
            List<string> events = new List<string>();
            _runner.OnBeforeCommandExecute += (scenarioId, index, command) => events.Add($"before {scenarioId} {index} {TextIdOf(command)}");
            _runner.OnAfterCommandExecute += (scenarioId, index, command) => events.Add($"after {scenarioId} {index} {TextIdOf(command)}");
            _runner.OnTrace += item => events.Add($"{item.Kind} {item.ScenarioId} {item.CommandIndex} {item.Message}");
            _runner.OnDecisionRecorded += pick => events.Add($"pick {pick.ScenarioId} {pick.CommandIndex} {pick.ChoiceId} {pick.SelectedIndex}");
            await _runner.PlayScenarioAsync(start, new ScenarioRunOptions { ResetBlackboard = true });
            List<string> withoutLookup = new List<string>(events);
            events.Clear();
            _runner.FindTranslatedText = (_, _, sourceText) => $"es: {sourceText}";

            await _runner.PlayScenarioAsync(start, new ScenarioRunOptions { ResetBlackboard = true });

            Assert.That(_shownLines[1].Line, Does.StartWith("es: "));
            Assert.That(withoutLookup, Is.Not.Empty);
            Assert.That(events, Is.EqualTo(withoutLookup));
        }

        [Test]
        public async Task PickOfADisabledOption_FailsWithTheSourceLabelInTheMessage()
        {
            SoScenario start = NewShopScenario();
            _runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);
            _runner.FindTranslatedText = (_, _, sourceText) => $"es: {sourceText}";
            LogAssert.Expect(LogType.Error, new Regex(@"\[CommandChoice\].*choice 'Buy for 9' is disabled"));
            LogAssert.Expect(LogType.Error, new Regex(@"\[ScenarioRunner\].*choice 'Buy for 9' is disabled"));

            ScenarioRunResult result = await _runner.PlayScenarioAsync(start);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task Save_IsTheSameWithALookupAndRestoresInTheLanguageOfTheRestore(bool savedWithLookup)
        {
            SoScenario start = NewScenario("Start", Line("First."), Line("Saved."), Line("Last."));
            TranslatedTextLookup spanish = (_, _, sourceText) => $"es: {sourceText}";
            SequencerState plainSave = await SaveAtSecondLineAsync(start, null);
            SequencerState translatedSave = await SaveAtSecondLineAsync(start, spanish);
            Assert.That(translatedSave.ToJson(), Is.EqualTo(plainSave.ToJson()));
            _runner.FindTranslatedText = savedWithLookup ? null : spanish;
            _runner.OnDialogueRequested = (request, _) =>
            {
                _shownLines.Add(request);
                return UniTask.CompletedTask;
            };

            ScenarioRunResult restored = await _runner.RestoreStateAsync(savedWithLookup ? translatedSave : plainSave);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.MovedFrames, Is.Empty);
            string[] expected = savedWithLookup ? new[] { "Saved.", "Last." } : new[] { "es: Saved.", "es: Last." };
            Assert.That(_shownLines.Select(shown => shown.Line), Is.EqualTo(expected));
        }

        [Test]
        public void SpeakerNameId_CannotBeWrittenAsAStableIdAndHasItsOwnPrefix()
        {
            string id = ScenarioTextIds.SpeakerNameId("NAR");

            Assert.That(id, Is.EqualTo("~n.NAR"));
            Assert.That(ScenarioTextIdMarker.CanWrite(id), Is.False);
            Assert.That(new[]
            {
                ScenarioTextIds.DialogueContentIdPrefix, ScenarioTextIds.ChoiceLabelContentIdPrefix,
                ScenarioTextIds.ChoiceReasonContentIdPrefix,
            }, Has.None.EqualTo(ScenarioTextIds.SpeakerNameIdPrefix));
        }

        private string FindSpanish(string scenarioId, string textId, string sourceText)
        {
            _lookups.Add((scenarioId, textId, sourceText));
            return _spanish.GetValueOrDefault(textId);
        }

        private async Task<SequencerState> SaveAtSecondLineAsync(SoScenario start, TranslatedTextLookup lookup)
        {
            int line = 0;
            _runner.FindTranslatedText = lookup;
            _runner.OnDialogueRequested = (_, ct) => ++line == 2 ? UniTask.Never(ct) : UniTask.CompletedTask;
            Task<ScenarioRunResult> run = _runner.PlayScenarioAsync(start, new ScenarioRunOptions { RandomSeed = 1u }).AsTask();
            ScenarioStateCaptureResult capture = await _runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await _runner.StopScenarioAsync();
            await run;
            return capture.State;
        }

        private void AssertShopShowsSourceTexts()
        {
            Assert.That(_shownLines.Single().SpeakerName, Is.EqualTo("Smith of Toledo"));
            Assert.That(_shownLines.Single().Line, Is.EqualTo("You have 5 coins in Toledo."));
            Assert.That(_shownChoices.Select(choice => choice.Label), Is.EqualTo(new[] { "Buy for 9", "Leave with 5" }));
            Assert.That(_shownChoices[0].UnavailableReason, Is.EqualTo("You need 4 more"));
        }

        private SoScenario NewShopScenario()
        {
            CommandSetVariable variables = Set("Gold", VariableValueKind.Int, "5");
            variables.Assignments.AddRange(Set("Price", VariableValueKind.Int, "9").Assignments);
            variables.Assignments.AddRange(Set("Town", VariableValueKind.String, "Toledo").Assignments);
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(Option("Buy for {Price}", "Gold >= Price", "You need {Price - Gold} more", UnavailableChoiceBehavior.Disabled));
            choice.Choices.Add(Option("Leave with {Gold}", null, null, UnavailableChoiceBehavior.Disabled));
            NewScenario("End");
            return NewScenario("Start", variables,
                new CommandTextDialogue { SpeakerId = "SMITH", DialogueLine = "You have {Gold} coins in {Town}." }, choice);
        }

        private SoScenario NewScenario(string id, params CommandBase[] commands)
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            _database.SoScenarios.Add(id, scenario);
            return scenario;
        }

        private static string TextIdOf(CommandBase command) => (command as CommandTextDialogue)?.LineId;

        private static CommandTextDialogue Line(string text) => new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = text };

        private static CommandSetVariable Set(string key, VariableValueKind kind, string value) => new CommandSetVariable
        {
            Assignments = { new VariableAssignment { VariableKey = key, ValueKind = kind, Value = value } },
        };

        private static ChoiceEntry Option(string label, string condition, string reason, UnavailableChoiceBehavior unavailableBehavior) => new ChoiceEntry
        {
            Label = label,
            TargetType = ScenarioTargetType.SoScenario,
            SoScenarioId = "End",
            AvailabilityCondition = new ConditionGroup { Expression = condition },
            UnavailableReason = reason,
            UnavailableBehavior = unavailableBehavior,
        };
    }
}
