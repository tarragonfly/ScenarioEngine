using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using Is = NUnit.Framework.Is;

namespace ScenarioEngine.Tests
{
    public sealed class VoiceCommandRunTests
    {
        private VoiceTestScene _scene;
        private readonly List<string> _heard = new List<string>();

        [TearDown]
        public void TearDown()
        {
            _scene?.Destroy();
            _scene = null;
            _heard.Clear();
        }

        [TestCase(true, "B: Root.3")]
        [TestCase(false, "B: -")]
        public async Task Binding_BeatsAutovoicingForItsLineOnly(bool autoVoicing, string secondLine)
        {
            _scene = new VoiceTestScene(autoVoicing);
            AddClips("IntroGUIDE3", "Root.2", "Root.3");
            SoScenario root = _scene.NewScenario("Root", Voice("IntroGUIDE3"), Line("A"), Line("B"));

            await PlayHearingEachLineAsync(root);

            Assert.That(_heard, Is.EqualTo(new[] { "A: IntroGUIDE3", secondLine }));
        }

        [Test]
        public async Task None_KeepsAnAutovoicedLineSilent()
        {
            _scene = new VoiceTestScene();
            AddClips("Root.2");
            SoScenario root = _scene.NewScenario("Root", Voice("none"), Line("A"));

            await PlayHearingEachLineAsync(root);

            Assert.That(_heard, Is.EqualTo(new[] { "A: -" }));
            Assert.That(_scene.Loader.LoadedKeys, Is.Empty);
        }

        [Test]
        public async Task VoiceBeforeAChoice_BindsNothingAndTheNextLinePlaysItsAutovoiceClip()
        {
            _scene = new VoiceTestScene();
            AddClips("IntroGUIDE3", "Next.1");
            _scene.NewScenario("Next", Line("A"));
            CommandChoice choice = new CommandChoice();
            choice.Choices.Add(new ChoiceEntry { Label = "Go", TargetType = ScenarioTargetType.SoScenario, SoScenarioId = "Next" });
            SoScenario root = _scene.NewScenario("Root", Voice("IntroGUIDE3"), choice);
            _scene.Runner.OnChoiceRequested = (_, _) => UniTask.FromResult(0);

            await PlayHearingEachLineAsync(root);

            Assert.That(CommandVoice.FindTargetLineIndex(root.Commands, 0), Is.EqualTo(-1));
            Assert.That(_heard, Is.EqualTo(new[] { "A: Next.1" }));
        }

        [Test]
        public async Task KeptLoop_PlaysUnderSeveralLinesUntilStop()
        {
            _scene = new VoiceTestScene();
            AddClips("Rain", "Root.2");
            SoScenario root = _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true), Line("A"), Line("B"), Line("C"),
                Voice("stop"), Line("D"));

            await PlayHearingEachLineAsync(root);

            Assert.That(_heard, Is.EqualTo(new[] { "A: Root.2 under Rain", "B: - under Rain", "C: - under Rain", "D: -" }));
            Assert.That(_scene.Player.IsKeptVoicePlaying, Is.False);
        }

        [Test]
        public async Task NonLoopingKeptClip_ClearsItselfWhenItEnds()
        {
            _scene = new VoiceTestScene();
            AddClips("Bell");
            SoScenario root = _scene.NewScenario("Root", Voice("Bell", keep: true), Line("A"), Line("Saved"));
            bool playingBeforeItEnded = false;
            SequencerState saved = null;
            _scene.Runner.OnDialogueRequested = (request, ct) =>
            {
                if (request.Line == "A")
                {
                    playingBeforeItEnded = _scene.Player.IsKeptVoicePlaying;
                    _scene.Player.AdvanceVoiceTime(1f);
                }
                else saved = _scene.Runner.CaptureStateAsync(ct).GetAwaiter().GetResult().State;
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(playingBeforeItEnded, Is.True);
            Assert.That(KeptVoiceEffect(saved).Data, Is.Empty);
        }

        [Test]
        public async Task KeptLoop_KeepsPlayingAcrossANestedScenarioAndAGoTo()
        {
            _scene = new VoiceTestScene();
            AddClips("Rain");
            _scene.NewScenario("Child", Line("In child"));
            _scene.NewScenario("Next", Line("After goto"));
            SoScenario root = _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true),
                new CommandNestScenario { TargetScenarioId = "Child" }, new CommandGoToScenario { TargetScenarioId = "Next" });

            await PlayHearingEachLineAsync(root);

            Assert.That(_heard, Is.EqualTo(new[] { "In child: - under Rain", "After goto: - under Rain" }));
        }

        [Test]
        public async Task FastForward_ThroughAVoiceAndItsLine_PlaysNothingAndUsesUpTheBinding()
        {
            _scene = new VoiceTestScene();
            AddClips("IntroGUIDE3", "Rain", "Root.4");
            SoScenario root = _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true), Voice("IntroGUIDE3"), Line("A"), Line("B"));
            bool keptPlayingWhileSkipping = false;
            _scene.Runner.OnBeforeCommandExecute += (_, index, _) =>
            {
                if (index < 3) _scene.Runner.TriggerFastForward();
                else _scene.Runner.StopFastForward();
            };
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                if (request.Line == "A") keptPlayingWhileSkipping = _scene.Player.IsKeptVoicePlaying;
                _heard.Add(Heard(request.Line));
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(keptPlayingWhileSkipping, Is.False);
            Assert.That(_heard, Is.EqualTo(new[] { "A: -", "B: Root.4 under Rain" }));
            Assert.That(_scene.Loader.LoadedKeys, Has.No.Member("IntroGUIDE3"));
        }

        [TestCase("IntroGUIDE3", "Saved: IntroGUIDE3")]
        [TestCase("none", "Saved: -")]
        public async Task RestoringRightAfterAVoice_PlaysWhatThatVoiceBinds(string key, string expected)
        {
            _scene = new VoiceTestScene();
            AddClips("IntroGUIDE3", "Root.3");
            SoScenario root = _scene.NewScenario("Root", Line("Before"), Voice(key), Line("Saved"));
            SequencerState saved = await _scene.SaveAtLineAsync(root, "Saved");

            ScenarioRunResult restored = await RestoreHearingEachLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_heard, Is.EqualTo(new[] { expected }));
        }

        [Test]
        public async Task RestoringTenLinesAfterAVoice_PlaysTheResumedLinesAutovoiceClip()
        {
            _scene = new VoiceTestScene();
            AddClips("IntroGUIDE3", "Root.12");
            List<CommandBase> commands = new List<CommandBase> { Voice("IntroGUIDE3") };
            for (int index = 1; index <= 10; index++) commands.Add(Line("Line " + index));
            commands.Add(Line("Saved"));
            SoScenario root = _scene.NewScenario("Root", commands.ToArray());
            SequencerState saved = await _scene.SaveAtLineAsync(root, "Saved");

            await RestoreHearingEachLineAsync(saved);

            Assert.That(_heard, Is.EqualTo(new[] { "Saved: Root.12" }));
        }

        [Test]
        public async Task RestoringASaveWhoseLineMoved_StillFindsThatLinesVoice()
        {
            _scene = new VoiceTestScene();
            AddClips("IntroGUIDE3");
            SoScenario root = _scene.NewScenario("Root", Voice("IntroGUIDE3"), Line("Saved"));
            SequencerState saved = await _scene.SaveAtLineAsync(root, "Saved");
            root.Commands.Insert(0, Line("Added above"));
            root.Commands.Insert(0, Line("Added first"));

            ScenarioRunResult restored = await RestoreHearingEachLineAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_heard, Is.EqualTo(new[] { "Saved: IntroGUIDE3" }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task RestoringUnderAKeptLoop_StartsTheLoopAtTheResumedLine(bool loopStartsBeforeAGoTo)
        {
            _scene = new VoiceTestScene();
            AddClips("Rain");
            IScenario saveScenario;
            if (loopStartsBeforeAGoTo)
            {
                _scene.NewScenario("Next", Line("A"), Line("Saved"));
                saveScenario = _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true), new CommandGoToScenario { TargetScenarioId = "Next" });
            }
            else saveScenario = _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true), Line("A"), Line("Saved"));
            SequencerState saved = await _scene.SaveAtLineAsync(saveScenario, "Saved");
            Assert.That(_scene.Player.IsKeptVoicePlaying, Is.False);

            await RestoreHearingEachLineAsync(saved);

            Assert.That(_heard, Is.EqualTo(new[] { "Saved: - under Rain" }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task RestoringAfterTheKeptVoiceEnded_StartsNoKeptVoice(bool endedByStop)
        {
            _scene = new VoiceTestScene();
            AddClips("Rain", "Bell");
            SoScenario root = endedByStop
                ? _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true), Line("A"), Voice("stop"), Line("Saved"))
                : _scene.NewScenario("Root", Voice("Bell", keep: true), Line("A"), Line("Saved"));
            _scene.Player.KeptVoiceStarted += _ => _scene.Player.AdvanceVoiceTime(1f);
            SequencerState saved = await _scene.SaveAtLineAsync(root, "Saved");

            await RestoreHearingEachLineAsync(saved);

            Assert.That(_heard, Is.EqualTo(new[] { "Saved: -" }));
            Assert.That(KeptVoiceEffect(saved).Data, Is.Empty);
        }

        [Test]
        public void FindBindingForLine_ReturnsTheLaterOfTwoBindingsAndNullAcrossAChoice()
        {
            CommandVoice first = Voice("First");
            CommandVoice second = Voice("Second");
            List<CommandBase> stacked = new List<CommandBase> { first, Voice("Rain", keep: true), second, Line("A") };
            List<CommandBase> acrossChoice = new List<CommandBase> { first, new CommandChoice(), Line("A") };
            List<CommandBase> afterAnotherLine = new List<CommandBase> { first, Line("Earlier"), Line("A") };

            Assert.That(CommandVoice.FindBindingForLine(stacked, 3), Is.SameAs(second));
            Assert.That(CommandVoice.FindTargetLineIndex(stacked, 0), Is.EqualTo(3));
            Assert.That(CommandVoice.FindBindingForLine(acrossChoice, 2), Is.Null);
            Assert.That(CommandVoice.FindBindingForLine(afterAnotherLine, 2), Is.Null);
        }

        [TestCase(3, "B: Second")]
        [TestCase(2, "B: Root.3")]
        public async Task PreviewSetupThroughAVoice_PlaysNothingAndBindsOnlyTheStartLine(int startIndex, string expected)
        {
            _scene = new VoiceTestScene();
            AddClips("First", "Second", "Root.3", "Root.4");
            SoScenario root = startIndex == 3
                ? _scene.NewScenario("Root", Voice("First"), Line("A"), Voice("Second"), Line("B"))
                : _scene.NewScenario("Root", Voice("First"), Line("A"), Line("B"));
            ScenarioRunOptions options = ScenarioRunOptions.CreatePreview(startIndex);
            options.PreviewStartMode = ScenarioPreviewStartMode.ReplaySetupToSelection;
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                _heard.Add(Heard(request.Line));
                return UniTask.CompletedTask;
            };

            ScenarioRunResult result = await _scene.Runner.PlayScenarioFromCommandAsync(root, startIndex, options);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_heard, Is.EqualTo(new[] { expected }));
            Assert.That(_scene.Loader.LoadedKeys, Has.No.Member("First"));
        }

        [Test]
        public async Task ScenarioStartedWhenTheLastVoiceFinishes_KeepsItsKeptVoice()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            AddClips("Root.1", "Rain");
            SoScenario root = _scene.NewScenario("Root", Line("A"));
            SoScenario next = _scene.NewScenario("Next", Voice("Rain", keep: true, loop: true), Line("B"));
            UniTaskCompletionSource lineB = new UniTaskCompletionSource();
            Task<ScenarioRunResult> second = null;
            _scene.Player.LineVoiceFinished += (key, _) =>
            {
                if (key == "Root.1" && second == null) second = _scene.Runner.PlayScenarioAsync(next).AsTask();
            };
            _scene.Runner.OnDialogueRequested = (request, ct) => request.Line == "B" ? lineB.Task.AttachExternalCancellation(ct) : UniTask.CompletedTask;

            await _scene.Runner.PlayScenarioAsync(root);
            await UniTask.Yield();
            bool keptPlayingInTheNextRun = _scene.Player.IsKeptVoicePlaying;
            lineB.TrySetResult();
            await second;

            Assert.That(keptPlayingInTheNextRun, Is.True);
        }

        [Test]
        public async Task StartingCleanAtALine_PlaysTheVoiceWrittenBeforeIt()
        {
            _scene = new VoiceTestScene(autoVoicing: false);
            AddClips("IntroGUIDE3");
            SoScenario root = _scene.NewScenario("Root", Line("A"), Voice("IntroGUIDE3"), Line("B"));
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                _heard.Add(Heard(request.Line));
                return UniTask.CompletedTask;
            };

            ScenarioRunResult result = await _scene.Runner.PlayScenarioFromCommandAsync(root, 2, ScenarioRunOptions.CreatePreview(2));

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_heard, Is.EqualTo(new[] { "B: IntroGUIDE3" }));
        }

        [Test]
        public async Task VolumeAboveOne_PlaysAtVolumeOne()
        {
            _scene = new VoiceTestScene();
            AddClips("IntroGUIDE3");
            CommandVoice loud = Voice("IntroGUIDE3");
            loud.Volume = 1.5f;
            SoScenario root = _scene.NewScenario("Root", loud, Line("A"));
            float volume = -1f;
            _scene.Runner.OnDialogueRequested = (_, _) =>
            {
                volume = _scene.Player.LineSource.volume;
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(volume, Is.EqualTo(1f));
        }

        [Test]
        public async Task RunEnd_StopsBothChannelsAndForgetsTheKeptVoice()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            AddClips("Rain", "Root.2");
            SoScenario root = _scene.NewScenario("Root", Voice("Rain", keep: true, loop: true), Line("A"));
            await PlayHearingEachLineAsync(root);
            Assert.That(_heard, Is.EqualTo(new[] { "A: Root.2 under Rain" }));

            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Player.IsKeptVoicePlaying, Is.False);
            SoScenario next = _scene.NewScenario("Next", Line("Saved"));
            SequencerState saved = await _scene.SaveAtLineAsync(next, "Saved");
            Assert.That(KeptVoiceEffect(saved).Data, Is.Empty);
        }

        private void AddClips(params string[] keys)
        {
            foreach (string key in keys) _scene.Loader.Add(key, 0.5f);
        }

        private string Heard(string line)
        {
            string heard = $"{line}: {_scene.Player.CurrentLineVoiceKey ?? "-"}";
            return _scene.Player.IsKeptVoicePlaying ? heard + " under " + _scene.Player.CurrentKeptVoiceKey : heard;
        }

        private UniTask<ScenarioRunResult> PlayHearingEachLineAsync(IScenario scenario)
        {
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                _heard.Add(Heard(request.Line));
                return UniTask.CompletedTask;
            };
            return _scene.Runner.PlayScenarioAsync(scenario);
        }

        private UniTask<ScenarioRunResult> RestoreHearingEachLineAsync(SequencerState saved)
        {
            _heard.Clear();
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                if (request.Line == "Saved") _heard.Add(Heard(request.Line));
                return UniTask.CompletedTask;
            };
            return _scene.Runner.RestoreStateAsync(saved);
        }

        private static SavedSceneEffect KeptVoiceEffect(SequencerState saved) =>
            saved.SceneEffects.Single(effect => effect.Key == ScenarioVoicePlayer.KeptVoiceEffectKey);

        private static CommandVoice Voice(string key, bool keep = false, bool loop = false) =>
            new CommandVoice { Key = key, Keep = keep, Loop = loop };

        private static CommandTextDialogue Line(string text) => VoiceTestScene.Line(text);
    }
}
