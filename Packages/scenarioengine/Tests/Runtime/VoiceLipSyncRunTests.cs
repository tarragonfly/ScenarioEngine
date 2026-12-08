using System.Collections.Generic;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using Is = NUnit.Framework.Is;

namespace ScenarioEngine.Tests
{
    public sealed class VoiceLipSyncRunTests
    {
        private VoiceTestScene _scene;
        private readonly List<string> _speaking = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _scene = new VoiceTestScene(stopOnAdvance: true);
            _scene.AttachStage();
            _scene.Player.SpeakingChanged += (speaker, speaking) => _speaking.Add($"{speaker} {(speaking ? "on" : "off")}");
        }

        [TearDown]
        public void TearDown()
        {
            _scene.Destroy();
            _speaking.Clear();
        }

        [Test]
        public async Task VoicedLine_MarksTheShownLookSpeakingUntilTheLineEnds()
        {
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", ShowGuide(), VoiceTestScene.Line("Hello"));
            List<bool> callsWhileShown = null;
            _scene.Runner.OnDialogueRequested = (_, _, _, _) =>
            {
                callsWhileShown = new List<bool>(_scene.ShownLook("GUIDE").SpeakingChanges);
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(callsWhileShown, Is.EqualTo(new[] { true }));
            Assert.That(_speaking, Is.EqualTo(new[] { "GUIDE on", "GUIDE off" }));
        }

        [Test]
        public async Task VoicedLine_LetsTheStageGiveItsLoudnessToTheSpeakerOnly()
        {
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", ShowGuide(), VoiceTestScene.Line("Hello", "guide"));
            RecordingCharacterLook look = null;
            string speakerWhileShown = null;
            float loudnessWhileShown = -1f;
            float loudnessFromAnotherSpeaker = -1f;
            _scene.Runner.OnDialogueRequested = (_, _, _, _) =>
            {
                look = _scene.ShownLook("GUIDE");
                speakerWhileShown = _scene.Player.CurrentLineSpeakerId;
                _scene.Stage.SetVoiceLoudness(speakerWhileShown, 0.4f);
                loudnessWhileShown = look.VoiceLoudness;
                _scene.Stage.SetVoiceLoudness("NAR", 0.9f);
                loudnessFromAnotherSpeaker = look.VoiceLoudness;
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(speakerWhileShown, Is.EqualTo("GUIDE"));
            Assert.That(loudnessWhileShown, Is.EqualTo(0.4f));
            Assert.That(loudnessFromAnotherSpeaker, Is.EqualTo(0.4f));
            Assert.That(look.IsSpeaking, Is.False);
            Assert.That(look.VoiceLoudness, Is.Zero);
        }

        [Test]
        public async Task SpeakerTypedInAnotherCase_StillReachesTheShownLook()
        {
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", ShowGuide(), VoiceTestScene.Line("Hello", "guide"));
            RecordingCharacterLook look = null;
            _scene.Runner.OnDialogueRequested = (_, _, _, _) =>
            {
                look = _scene.ShownLook("GUIDE");
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(look.SpeakingChanges, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public async Task AdvancingBeforeTheClipEnds_SendsSpeakingOff()
        {
            _scene.Loader.Add("Root.2", 5f);
            SoScenario root = _scene.NewScenario("Root", ShowGuide(), VoiceTestScene.Line("Hello"), new CallbackCommand(() =>
                _speaking.Add("after advance")));

            await _scene.PlayRecordingVoiceAtEachLineAsync(root);

            Assert.That(_speaking, Is.EqualTo(new[] { "GUIDE on", "GUIDE off", "after advance" }));
        }

        [Test]
        public async Task NextVoicedLine_EndsThePreviousSpeakerBeforeTheNewOneStarts()
        {
            _scene = Replace(new VoiceTestScene(stopOnAdvance: false));
            _scene.Loader.Add("Root.1");
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Guide"), VoiceTestScene.Line("Narrator", "NAR"));

            await _scene.PlayRecordingVoiceAtEachLineAsync(root);

            Assert.That(_speaking, Is.EqualTo(new[] { "GUIDE on", "GUIDE off", "NAR on", "NAR off" }));
        }

        [Test]
        public async Task StopScenario_SendsSpeakingOff()
        {
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", ShowGuide(), VoiceTestScene.Line("Hello"));
            UniTaskCompletionSource shown = new UniTaskCompletionSource();
            _scene.Runner.OnDialogueRequested = (_, _, _, ct) =>
            {
                shown.TrySetResult();
                return UniTask.Never(ct);
            };
            Task<ScenarioRunResult> active = _scene.Runner.PlayScenarioAsync(root).AsTask();
            await shown.Task;
            RecordingCharacterLook look = _scene.ShownLook("GUIDE");

            await _scene.Runner.StopScenarioAsync();
            await active;

            Assert.That(look.SpeakingChanges, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public async Task UnvoicedLine_SendsNothing()
        {
            SoScenario root = _scene.NewScenario("Root", ShowGuide(), VoiceTestScene.Line("Hello"));
            RecordingCharacterLook look = null;
            _scene.Runner.OnDialogueRequested = (_, _, _, _) =>
            {
                look = _scene.ShownLook("GUIDE");
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(look.SpeakingChanges, Is.Empty);
            Assert.That(_speaking, Is.Empty);
        }

        private VoiceTestScene Replace(VoiceTestScene replacement)
        {
            _scene.Destroy();
            replacement.Player.SpeakingChanged += (speaker, speaking) => _speaking.Add($"{speaker} {(speaking ? "on" : "off")}");
            return replacement;
        }

        private static CommandShowCharacter ShowGuide() => new CommandShowCharacter { CharacterId = "GUIDE", Pose = "Idle", Slot = "Center" };
    }
}
