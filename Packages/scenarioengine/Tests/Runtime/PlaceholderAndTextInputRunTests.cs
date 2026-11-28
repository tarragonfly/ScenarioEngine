using System.Collections.Generic;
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
    public sealed class PlaceholderAndTextInputRunTests
    {
        private readonly List<Object> _created = new List<Object>();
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
                new CharacterRecord("MC", "{MCName}"), new CharacterRecord("BAD", "{MCName - 1}"));
            _created.Add(_database.Characters);
            _runner.Database = _database;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        [Test]
        public async Task DialogueAndChoiceText_ShowCurrentValues_AndTheStoredTextAndLineIdStayAsWritten()
        {
            TextAsset source = NewTextScenario("Start",
                "@set MCName='Ann'; Money=5\n" +
                "NAR: Hi {MCName}, you have {Money} and {{braces}}.\n" +
                "@choice label:\"Pay {Money}\" target:End if:\"Money > 9\" reason:\"Needs {10 - Money} more\"\n" +
                "@choice label:\"Leave\" target:End");
            NewTextScenario("End", "");
            CommandTextDialogue line = (CommandTextDialogue)_database.GetTextScenario(source).Commands[1];
            string lineIdBeforeTheRun = line.LineId;
            string spoken = null;
            List<ResolvedChoice> shownChoices = null;
            _runner.OnDialogueRequested = (_, _, text, _) =>
            {
                spoken = text;
                return UniTask.CompletedTask;
            };
            _runner.OnChoiceRequested = (choices, _) =>
            {
                shownChoices = choices;
                return UniTask.FromResult(1);
            };

            await _runner.PlayScenarioAsync(new InlineScenario("Outer", new CommandPlayTextScenario { ScenarioAsset = source }));

            Assert.That(_runner.LastFailure, Is.Null);
            Assert.That(spoken, Is.EqualTo("Hi Ann, you have 5 and {braces}."));
            Assert.That(shownChoices[0].Label, Is.EqualTo("Pay 5"));
            Assert.That(shownChoices[0].IsEnabled, Is.False);
            Assert.That(shownChoices[0].UnavailableReason, Is.EqualTo("Needs 5 more"));
            Assert.That(shownChoices[1].Label, Is.EqualTo("Leave"));
            Assert.That(line.DialogueLine, Is.EqualTo("Hi {MCName}, you have {Money} and {{braces}}."));
            Assert.That(line.LineId, Is.EqualTo(lineIdBeforeTheRun));
        }

        [Test]
        public async Task ChoiceReason_OfAnAvailableOption_IsNeverWorkedOut()
        {
            TextAsset source = NewTextScenario("Start",
                "@set Wait=6; Restocks=0; Stock=3\n" +
                "@choice label:\"Buy\" target:End if:\"Stock > 0\" reason:\"Back in {Wait / Restocks} days\"");
            NewTextScenario("End", "");
            List<ResolvedChoice> shownChoices = null;
            _runner.OnChoiceRequested = (choices, _) =>
            {
                shownChoices = choices;
                return UniTask.FromResult(0);
            };

            ScenarioRunResult result = await _runner.PlayScenarioAsync(new InlineScenario("Outer", new CommandPlayTextScenario { ScenarioAsset = source }));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(shownChoices[0].IsEnabled, Is.True);
            Assert.That(shownChoices[0].UnavailableReason, Is.Null);
        }

        [Test]
        public async Task ChoiceLabel_ThatShowsNoText_FailsBeforeTheChoicesAreShown()
        {
            TextAsset source = NewTextScenario("Start", "@set OfferName=''\n@choice label:\"{OfferName}\" target:End");
            NewTextScenario("End", "");
            int choiceRequests = 0;
            _runner.OnChoiceRequested = (_, _) =>
            {
                choiceRequests++;
                return UniTask.FromResult(0);
            };

            ExpectFailureLogs("CommandChoice", "shows no text");
            ScenarioRunResult result = await _runner.PlayScenarioAsync(new InlineScenario("Outer", new CommandPlayTextScenario { ScenarioAsset = source }));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(choiceRequests, Is.Zero);
        }

        [Test]
        public async Task DialogueText_ValueThatCannotBeWorkedOut_FailsTheLineAndStopsTheRun()
        {
            int shownLines = 0;
            _runner.OnDialogueRequested = (_, _, _, _) =>
            {
                shownLines++;
                return UniTask.CompletedTask;
            };
            _runner.Blackboard.SetString("Name", "Ann");
            InlineScenario scenario = new InlineScenario("Start",
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Hi {Name - 1}." },
                new CallbackCommand(() => _runner.Blackboard.SetBool("ReachedTheNextCommand", true)));

            ExpectFailureLogs("CommandTextDialogue", @"'\{Name - 1\}' could not be worked out");
            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(shownLines, Is.Zero);
            Assert.That(_runner.Blackboard.GetBool("ReachedTheNextCommand"), Is.False);
        }

        [TestCase("Ann", "Ann")]
        [TestCase("", "MC")]
        [TestCase(null, "MC")]
        public async Task SpeakerName_ShowsTheValueInTheDisplayNameOrTheIdWhenItIsEmpty(string name, string expectedSpeakerName)
        {
            string shownSpeakerName = null;
            _runner.OnDialogueRequested = (_, speakerName, _, _) =>
            {
                shownSpeakerName = speakerName;
                return UniTask.CompletedTask;
            };
            if (name != null) _runner.Blackboard.SetString("MCName", name);
            InlineScenario scenario = new InlineScenario("Start", new CommandTextDialogue { SpeakerId = "MC", DialogueLine = "Hello." });

            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(shownSpeakerName, Is.EqualTo(expectedSpeakerName));
        }

        [Test]
        public async Task SpeakerName_ValueThatCannotBeWorkedOut_FailsTheLineBeforeItIsShown()
        {
            int shownLines = 0;
            _runner.OnDialogueRequested = (_, _, _, _) =>
            {
                shownLines++;
                return UniTask.CompletedTask;
            };
            _runner.Blackboard.SetString("MCName", "Ann");
            InlineScenario scenario = new InlineScenario("Start", new CommandTextDialogue { SpeakerId = "BAD", DialogueLine = "Hello." });

            ExpectFailureLogs("CommandTextDialogue", "of speaker 'BAD'");
            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(shownLines, Is.Zero);
        }

        [TestCase("  Ann  ", "Ann")]
        [TestCase("   ", "Alex")]
        [TestCase("", "Alex")]
        public async Task TextInput_StoresTheTrimmedTextOrTheDefaultWhenLeftEmpty(string typedText, string expected)
        {
            string shownDefault = null;
            _runner.OnTextInputRequested = (defaultText, _) =>
            {
                shownDefault = defaultText;
                return UniTask.FromResult(typedText);
            };
            InlineScenario scenario = new InlineScenario("Start", new CommandTextInput { VariableKey = "MCName", DefaultText = "Alex" });

            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed));
            Assert.That(shownDefault, Is.EqualTo("Alex"));
            Assert.That(_runner.Blackboard.GetString("MCName"), Is.EqualTo(expected));
        }

        [Test]
        public async Task TextInput_WithoutAnInputBox_FailsAndStoresNothing()
        {
            InlineScenario scenario = new InlineScenario("Start", new CommandTextInput { VariableKey = "MCName", DefaultText = "Alex" });

            ExpectFailureLogs("CommandTextInput", "Text input UI is unavailable");
            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(_runner.Blackboard.Has("MCName"), Is.False);
        }

        [Test]
        public async Task TextInput_InputBoxThatCannotOpen_FailsAndStoresNothing()
        {
            _runner.OnTextInputRequested = (_, _) => UniTask.FromResult<string>(null);
            InlineScenario scenario = new InlineScenario("Start", new CommandTextInput { VariableKey = "MCName", DefaultText = "Alex" });

            ExpectFailureLogs("CommandTextInput", "could not be shown");
            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(_runner.Blackboard.Has("MCName"), Is.False);
        }

        [Test]
        public async Task TextInput_VariableDeclaredAsANumber_FailsAndStoresNothing()
        {
            _runner.Blackboard.SetInt("Money", 5);
            _runner.OnTextInputRequested = (_, _) => UniTask.FromResult("Ann");
            InlineScenario scenario = new InlineScenario("Start", new CommandTextInput { VariableKey = "Money", DefaultText = "Alex" });

            ExpectFailureLogs("CommandTextInput", "'Money' is Int");
            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Failed));
            Assert.That(_runner.Blackboard.GetInt("Money"), Is.EqualTo(5));
        }

        [Test]
        public async Task TextInput_DuringPreviewSetup_StoresTheDefaultWithoutOpeningTheInputBox()
        {
            int inputRequests = 0;
            string nameAtTheSelectedCommand = null;
            _runner.OnTextInputRequested = (_, _) =>
            {
                inputRequests++;
                return UniTask.FromResult("Typed");
            };
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = "Start";
            scenario.Commands.Add(new CommandTextInput { VariableKey = "MCName", DefaultText = "Alex" });
            scenario.Commands.Add(new CallbackCommand(() => nameAtTheSelectedCommand = _runner.Blackboard.GetString("MCName")));
            _database.SoScenarios.Add("Start", scenario);
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(1);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;

            ScenarioRunResult result = await _runner.PlayScenarioAsync(scenario, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(inputRequests, Is.Zero);
            Assert.That(nameAtTheSelectedCommand, Is.EqualTo("Alex"));
        }

        private static void ExpectFailureLogs(string commandName, string messagePattern)
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[" + commandName + @"\].*" + messagePattern));
            LogAssert.Expect(LogType.Error, new Regex(@"\[ScenarioRunner\].*" + commandName + ".*" + messagePattern));
        }

        private TextAsset NewTextScenario(string id, string text)
        {
            TextAsset source = new TextAsset(text);
            _created.Add(source);
            _database.TextScenarios.Add(id, source);
            return source;
        }
    }
}