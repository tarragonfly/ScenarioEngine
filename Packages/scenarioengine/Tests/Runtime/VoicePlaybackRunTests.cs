using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;
using UnityEngine.TestTools;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class VoicePlaybackRunTests
    {
        private VoiceTestScene _scene;

        [TearDown]
        public void TearDown()
        {
            AudioListener.pause = false;
            _scene?.Destroy();
            _scene = null;
        }

        [Test]
        public void ForLine_UsesTheSourceLineInATextScenarioAndTheStepNumberInAnAssetScenario()
        {
            TextScenario text = ScenarioTextParser.Parse("@char GUIDE\nGUIDE: Hello.\n", "BasicDialogue");
            CommandTextDialogue textLine = (CommandTextDialogue)text.Commands[1];
            CommandTextDialogue assetLine = new CommandTextDialogue { CommandIndex = 6 };

            Assert.That(ScenarioVoiceKeys.ForLine("BasicDialogue", textLine), Is.EqualTo("BasicDialogue.2"));
            Assert.That(ScenarioVoiceKeys.ForLine("Intro", assetLine), Is.EqualTo("Intro.7"));
        }

        [TestCase("BasicDialogue.12", true)]
        [TestCase("IntroGUIDE3", true)]
        [TestCase("Act_1-b", true)]
        [TestCase("", false)]
        [TestCase("Has space", false)]
        [TestCase("none", false)]
        [TestCase("STOP", false)]
        [TestCase("Ünicode", false)]
        public void IsValidKey_AcceptsOnlyTheAllowedCharactersAndNoReservedWord(string key, bool valid)
        {
            Assert.That(ScenarioVoiceKeys.IsValidKey(key), Is.EqualTo(valid));
        }

        [Test]
        public void TryParseLineKey_SplitsAtTheLastDotAndNeedsDigitsAfterIt()
        {
            Assert.That(ScenarioVoiceKeys.TryParseLineKey("Act.1.12", out string scenarioId, out int number), Is.True);
            Assert.That(scenarioId, Is.EqualTo("Act.1"));
            Assert.That(number, Is.EqualTo(12));
            Assert.That(ScenarioVoiceKeys.TryParseLineKey("IntroGUIDE3", out _, out _), Is.False);
            Assert.That(ScenarioVoiceKeys.TryParseLineKey("Act.1b", out _, out _), Is.False);
            Assert.That(ScenarioVoiceKeys.TryParseLineKey("Act.", out _, out _), Is.False);
        }

        [Test]
        public async Task AutoVoicingOff_PlaysNothing()
        {
            _scene = new VoiceTestScene(autoVoicing: false);
            _scene.Loader.Add("Root.1");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Hello"));

            ScenarioRunResult result = await _scene.PlayRecordingVoiceAtEachLineAsync(root);

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "Hello: -" }));
            Assert.That(_scene.Loader.LoadedKeys, Is.Empty);
        }

        [Test]
        public async Task VoicedLine_PlaysWhileShownAndStopsOnAdvance()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Root.1");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Hello"), VoiceTestScene.Line("Unvoiced"));
            bool playingWhenShown = false;
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                if (request.Line == "Hello") playingWhenShown = _scene.Player.IsLineVoicePlaying && _scene.Player.LineSource.clip != null;
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(playingWhenShown, Is.True);
            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start Root.1 GUIDE", "finish Root.1 GUIDE", "missing Root.2" }));
        }

        [Test]
        public async Task StopOnAdvanceOff_KeepsPlayingUntilTheNextLineStarts()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            _scene.Loader.Add("Root.1");
            _scene.Loader.Add("Root.3");
            string voiceAfterFirstLine = null;
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("First"),
                new CallbackCommand(() => voiceAfterFirstLine = _scene.Player.CurrentLineVoiceKey), VoiceTestScene.Line("Second"));

            await _scene.PlayRecordingVoiceAtEachLineAsync(root);

            Assert.That(voiceAfterFirstLine, Is.EqualTo("Root.1"));
            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "First: Root.1", "Second: Root.3" }));
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start Root.1 GUIDE", "finish Root.1 GUIDE", "start Root.3 GUIDE", "finish Root.3 GUIDE" }));
        }

        [Test]
        public async Task LineWithoutAClip_StopsThePreviousVoiceAndRaisesClipMissing()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            _scene.Loader.Add("Root.1");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Voiced"), VoiceTestScene.Line("Unvoiced"));

            await _scene.PlayRecordingVoiceAtEachLineAsync(root);

            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "Voiced: Root.1", "Unvoiced: -" }));
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start Root.1 GUIDE", "finish Root.1 GUIDE", "missing Root.2" }));
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Root.1" }));
        }

        [Test]
        public async Task FastForward_PlaysNothing()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Root.1");
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("First"), VoiceTestScene.Line("Second"));
            _scene.Runner.OnDialogueRequested = (_, _) =>
            {
                _scene.PlayedVoiceAtEachLine.Add(_scene.Player.CurrentLineVoiceKey ?? "-");
                return UniTask.CompletedTask;
            };
            _scene.Runner.OnBeforeCommandExecute += (_, _, _) => _scene.Runner.TriggerFastForward();

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "-", "-" }));
            Assert.That(_scene.Loader.LoadedKeys, Is.Empty);
        }

        [Test]
        public async Task RestoringASaveAtAVoicedLine_PlaysThatLinesVoiceOnce()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Before"), VoiceTestScene.Line("Saved here"),
                VoiceTestScene.Line("After"));
            SequencerState saved = await _scene.SaveAtLineAsync(root, "Saved here");
            _scene.Loader.LoadedKeys.Clear();
            _scene.Events.Clear();

            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                _scene.PlayedVoiceAtEachLine.Add($"{request.Line}: {_scene.Player.CurrentLineVoiceKey ?? "-"}");
                return UniTask.CompletedTask;
            };
            ScenarioRunResult restored = await _scene.Runner.RestoreStateAsync(saved);

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "Saved here: Root.2", "After: -" }));
            Assert.That(_scene.Loader.LoadedKeys, Is.EqualTo(new[] { "Root.2", "Root.3" }));
        }

        [Test]
        public async Task StopScenario_StopsTheVoiceAndRaisesLineVoiceFinished()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            _scene.Loader.Add("Root.1");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Hello"));
            UniTaskCompletionSource shown = new UniTaskCompletionSource();
            _scene.Runner.OnDialogueRequested = (_, ct) =>
            {
                shown.TrySetResult();
                return UniTask.Never(ct);
            };
            Task<ScenarioRunResult> active = _scene.Runner.PlayScenarioAsync(root).AsTask();
            await shown.Task;
            Assert.That(_scene.Player.IsLineVoicePlaying, Is.True);

            await _scene.Runner.StopScenarioAsync();
            await active;

            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start Root.1 GUIDE", "finish Root.1 GUIDE" }));
        }

        [Test]
        public async Task RunEnd_StopsAVoiceThatKeepsPlayingPastItsLine()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            _scene.Loader.Add("Root.1");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Last line"));

            await _scene.PlayRecordingVoiceAtEachLineAsync(root);

            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start Root.1 GUIDE", "finish Root.1 GUIDE" }));
        }

        [Test]
        public async Task SetSpeakerVolume_ChangesTheSpeakersNextLineAlsoWhenTheScriptTypesAnotherCase()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Root.1");
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Guide", "guide"), VoiceTestScene.Line("Narrator", "NAR"));
            _scene.Player.SetSpeakerVolume("Guide", 0.25f);
            float guideVolume = -1f;
            float narratorVolume = -1f;
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                if (request.Speaker.Id == "GUIDE") guideVolume = _scene.Player.LineSource.volume;
                else narratorVolume = _scene.Player.LineSource.volume;
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(guideVolume, Is.EqualTo(0.25f));
            Assert.That(narratorVolume, Is.EqualTo(1f));
            Assert.That(_scene.Events[0], Is.EqualTo("start Root.1 GUIDE"));
        }

        [Test]
        public async Task WaitForLineVoice_CompletesWhenTheClipEndsAndNotWhilePaused()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Clip", 0.5f);
            await _scene.Player.PlayAsync("Clip", "GUIDE", default);
            Task waiting = _scene.Player.WaitForLineVoiceAsync(default).AsTask();

            _scene.Player.PauseVoice();
            _scene.Player.AdvanceVoiceTime(1f);
            Assert.That(waiting.IsCompleted, Is.False);
            _scene.Player.ResumeVoice();
            AudioListener.pause = true;
            _scene.Player.AdvanceVoiceTime(1f);
            Assert.That(waiting.IsCompleted, Is.False);
            AudioListener.pause = false;
            _scene.Player.AdvanceVoiceTime(0.3f);
            Assert.That(waiting.IsCompleted, Is.False);
            _scene.Player.AdvanceVoiceTime(0.3f);

            await waiting;
            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start Clip GUIDE", "finish Clip GUIDE" }));
        }

        [Test]
        public async Task SameKeyOnTwoLines_ReleasesOncePerLoadAfterTheNextClipStarts()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            _scene.Loader.Add("Greeting");
            SoScenario root = _scene.NewScenario("Root", new CommandVoice { Key = "Greeting" }, VoiceTestScene.Line("First"),
                new CommandVoice { Key = "Greeting" }, VoiceTestScene.Line("Second"));
            List<string> releasedWhenSecondShown = null;
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                if (request.Line == "Second") releasedWhenSecondShown = new List<string>(_scene.Loader.ReleasedKeys);
                return UniTask.CompletedTask;
            };

            await _scene.Runner.PlayScenarioAsync(root);

            Assert.That(releasedWhenSecondShown, Is.EqualTo(new[] { "Greeting" }));
            Assert.That(_scene.Loader.LoadedKeys.Count, Is.EqualTo(2));
            Assert.That(_scene.Loader.ReleasedKeys.Count, Is.EqualTo(2));
        }

        [Test]
        public async Task LoadFinishingAfterStop_DoesNotPlayAndReleasesTheClip()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Late");
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            Task playing = _scene.Player.PlayAsync("Late", "GUIDE", default).AsTask();

            _scene.Player.StopAll();
            _scene.Loader.LoadGate.TrySetResult();
            await playing;

            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Late" }));
            Assert.That(_scene.Events, Is.Empty);
        }

        [Test]
        public async Task OlderLoadFinishingAfterANewerOne_IsReleasedWithoutReplacingIt()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Old");
            _scene.Loader.Add("New");
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            Task older = _scene.Player.PlayAsync("Old", "GUIDE", default).AsTask();
            UniTaskCompletionSource olderGate = _scene.Loader.LoadGate;
            _scene.Loader.LoadGate = null;

            await _scene.Player.PlayAsync("New", "GUIDE", default);
            olderGate.TrySetResult();
            await older;

            Assert.That(_scene.Player.CurrentLineVoiceKey, Is.EqualTo("New"));
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Old" }));
        }

        [Test]
        public async Task CancellationAfterTheClipLoaded_ReleasesIt()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Slow");
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            Task playing = _scene.Player.PlayAsync("Slow", "GUIDE", cancellation.Token).AsTask();

            cancellation.Cancel();
            _scene.Loader.LoadGate.TrySetResult();

            Assert.That(async () => await playing, Throws.InstanceOf<OperationCanceledException>());
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Slow" }));
            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
        }

        [Test]
        public async Task LoaderThatThrowsOnRelease_StillLetsStopScenarioFinish()
        {
            _scene = new VoiceTestScene(stopOnAdvance: false);
            _scene.Loader.Add("Rain");
            _scene.Loader.ThrowsOnRelease = true;
            SoScenario root = _scene.NewScenario("Root", new CommandVoice { Key = "Rain", Keep = true, Loop = true }, VoiceTestScene.Line("Hello"));
            UniTaskCompletionSource shown = new UniTaskCompletionSource();
            _scene.Runner.OnDialogueRequested = (_, ct) =>
            {
                shown.TrySetResult();
                return UniTask.Never(ct);
            };
            Task<ScenarioRunResult> active = _scene.Runner.PlayScenarioAsync(root).AsTask();
            await shown.Task;
            LogAssert.Expect(LogType.Exception, new Regex("told to throw while releasing 'Rain'"));

            ScenarioRunResult stopped = await _scene.Runner.StopScenarioAsync();
            await active;

            Assert.That(stopped.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(_scene.Player.IsKeptVoicePlaying, Is.False);
        }

        [Test]
        public async Task LoadThatNeverFinishes_StillLetsStopScenarioFinishAndIsReleasedWhenItArrives()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Root.1");
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Hello"));
            bool lineShown = false;
            _scene.Runner.OnDialogueRequested = (_, _) =>
            {
                lineShown = true;
                return UniTask.CompletedTask;
            };
            Task<ScenarioRunResult> active = _scene.Runner.PlayScenarioAsync(root).AsTask();

            ScenarioRunResult stopped = await _scene.Runner.StopScenarioAsync();
            await active;
            _scene.Loader.LoadGate.TrySetResult();
            await UniTask.Yield();

            Assert.That(stopped.Status, Is.EqualTo(ScenarioRunStatus.Cancelled));
            Assert.That(lineShown, Is.False);
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Root.1" }));
            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
        }

        [Test]
        public async Task ClipEndingWhileTheNextLoads_DoesNotSilenceTheNextClip()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("First", 0.1f);
            _scene.Loader.Add("Second");
            await _scene.Player.PlayAsync("First", "GUIDE", default);
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            Task second = _scene.Player.PlayAsync("Second", "GUIDE", default).AsTask();

            _scene.Player.AdvanceVoiceTime(1f);
            _scene.Loader.LoadGate.TrySetResult();
            await second;

            Assert.That(_scene.Player.CurrentLineVoiceKey, Is.EqualTo("Second"));
            Assert.That(_scene.Events, Is.EqualTo(new[] { "start First GUIDE", "finish First GUIDE", "start Second GUIDE" }));
        }

        [Test]
        public async Task ClipStartedFromAFinishCallback_IsNotOverwritten()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("First");
            _scene.Loader.Add("Second");
            _scene.Loader.Add("FromCallback");
            await _scene.Player.PlayAsync("First", "GUIDE", default);
            List<bool> speaking = new List<bool>();
            _scene.Player.SpeakingChanged += (_, isSpeaking) => speaking.Add(isSpeaking);
            bool replayed = false;
            _scene.Player.LineVoiceFinished += (key, _) =>
            {
                if (key != "First" || replayed) return;
                replayed = true;
                _scene.Player.PlayAsync("FromCallback", "GUIDE", default).Forget();
            };

            await _scene.Player.PlayAsync("Second", "GUIDE", default);

            Assert.That(_scene.Player.CurrentLineVoiceKey, Is.EqualTo("FromCallback"));
            Assert.That(speaking[speaking.Count - 1], Is.True);
            Assert.That(_scene.Loader.ReleasedKeys, Is.EquivalentTo(new[] { "First", "Second" }));
            Assert.That(_scene.Loader.LoadedKeys.Count - _scene.Loader.ReleasedKeys.Count, Is.EqualTo(1));
        }

        [Test]
        public async Task LoadSlowerThanTheTimeout_ShowsTheLineWithoutVoiceAndReleasesTheClipLater()
        {
            _scene = new VoiceTestScene();
            using (SerializedObject serialized = new SerializedObject(_scene.Player))
            {
                serialized.FindProperty("_loadTimeoutSeconds").floatValue = 0.05f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            _scene.Loader.Add("Slow");
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            LogAssert.Expect(LogType.Warning, new Regex("'Slow' didn't load within"));

            await _scene.Player.PlayAsync("Slow", "GUIDE", default);
            _scene.Loader.LoadGate.TrySetResult();
            await UniTask.Yield();

            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(_scene.Events, Is.EqualTo(new[] { "missing Slow" }));
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Slow" }));
        }

        [Test]
        public async Task FastForwardDuringALoad_ShowsTheLineAndReleasesTheClipWhenItArrives()
        {
            _scene = new VoiceTestScene();
            using (SerializedObject serialized = new SerializedObject(_scene.Player))
            {
                serialized.FindProperty("_loadTimeoutSeconds").floatValue = 0f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            _scene.Loader.Add("Root.1");
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            SoScenario root = _scene.NewScenario("Root", VoiceTestScene.Line("Hello"));
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                _scene.PlayedVoiceAtEachLine.Add($"{request.Line}: {_scene.Player.CurrentLineVoiceKey ?? "-"}");
                return UniTask.CompletedTask;
            };
            Task<ScenarioRunResult> active = _scene.Runner.PlayScenarioAsync(root).AsTask();

            _scene.Runner.TriggerFastForward();
            ScenarioRunResult result = await active;
            _scene.Loader.LoadGate.TrySetResult();
            await UniTask.Yield();

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "Hello: -" }));
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Root.1" }));
            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
        }

        [Test]
        public async Task LoaderFinishingOnAWorkerThread_StartsTheClipOnTheMainThread()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Worker");
            _scene.Loader.CompletesOnWorkerThread = true;
            int mainThread = Thread.CurrentThread.ManagedThreadId;
            int startedOnThread = -1;
            _scene.Player.LineVoiceStarted += (_, _) => startedOnThread = Thread.CurrentThread.ManagedThreadId;

            await _scene.Player.PlayAsync("Worker", "GUIDE", default);

            Assert.That(startedOnThread, Is.EqualTo(mainThread));
            Assert.That(_scene.Player.CurrentLineVoiceKey, Is.EqualTo("Worker"));
        }

        [Test]
        public async Task StartSubscriberThatStopsTheVoice_LeavesTheSpeakerNotSpeaking()
        {
            _scene = new VoiceTestScene();
            _scene.Loader.Add("Clip");
            List<bool> speaking = new List<bool>();
            _scene.Player.SpeakingChanged += (_, isSpeaking) => speaking.Add(isSpeaking);
            _scene.Player.LineVoiceStarted += (_, _) => _scene.Player.StopLineVoice();

            await _scene.Player.PlayAsync("Clip", "GUIDE", default);

            Assert.That(_scene.Player.IsLineVoicePlaying, Is.False);
            Assert.That(speaking, Is.EqualTo(new[] { false }));
        }

        [Test]
        public async Task FastForwardDuringAKeptVoiceLoad_DoesNotStartTheLinesOwnLoad()
        {
            _scene = new VoiceTestScene();
            using (SerializedObject serialized = new SerializedObject(_scene.Player))
            {
                serialized.FindProperty("_loadTimeoutSeconds").floatValue = 0f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            _scene.Loader.Add("Rain");
            _scene.Loader.Add("Root.2");
            SoScenario root = _scene.NewScenario("Root", new CommandVoice { Key = "Rain", Keep = true, Loop = true }, VoiceTestScene.Line("Hello"));
            _scene.Runner.OnBeforeCommandExecute += (_, index, _) =>
            {
                if (index == 0) _scene.Runner.TriggerFastForward();
                else _scene.Runner.StopFastForward();
            };
            _scene.Runner.OnDialogueRequested = (request, _) =>
            {
                _scene.PlayedVoiceAtEachLine.Add($"{request.Line}: {_scene.Player.CurrentLineVoiceKey ?? "-"}");
                return UniTask.CompletedTask;
            };
            _scene.Loader.LoadGate = new UniTaskCompletionSource();
            Task<ScenarioRunResult> active = _scene.Runner.PlayScenarioAsync(root).AsTask();

            _scene.Runner.TriggerFastForward();
            ScenarioRunResult result = await active;
            _scene.Loader.LoadGate.TrySetResult();
            await UniTask.Yield();

            Assert.That(result.Status, Is.EqualTo(ScenarioRunStatus.Completed), result.Message);
            Assert.That(_scene.PlayedVoiceAtEachLine, Is.EqualTo(new[] { "Hello: -" }));
            Assert.That(_scene.Loader.LoadedKeys, Is.EqualTo(new[] { "Rain" }));
            Assert.That(_scene.Loader.ReleasedKeys, Is.EqualTo(new[] { "Rain" }));
        }

        [Test]
        public void LibraryEntriesAddedAfterALookup_AreFound()
        {
            VoiceLibrary library = ScriptableObject.CreateInstance<VoiceLibrary>();
            try
            {
                Assert.That(library.TryFind("Late", out _), Is.False);
                library.Entries.Add(new VoiceClipEntry { Key = "Late" });

                Assert.That(library.TryFind("late", out VoiceClipEntry entry), Is.True);
                Assert.That(entry.Key, Is.EqualTo("Late"));
            }
            finally
            {
                Object.DestroyImmediate(library);
            }
        }
    }
}
