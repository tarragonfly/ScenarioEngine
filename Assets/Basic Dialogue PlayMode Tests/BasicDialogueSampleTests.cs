using System;
using System.Collections;
using System.Collections.Generic;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Samples.BasicDialogue.PlayModeTests
{
    public sealed class BasicDialogueSampleTests
    {
        private const string SampleSceneName = "BasicDialogue";
        private const int FramesBeforeGivingUp = 3600;

        private static readonly string[] SpanishChoices = { "Naranja", "Verde azulado" };

        private VisualElement _dialogueBox;

        [TearDown]
        public void FinishStageTransitionsBeforeTheNextSceneLoad()
        {
            CharacterStage stage = Object.FindAnyObjectByType<CharacterStage>();
            if (stage != null) stage.FinishTransitions();
        }

        [UnityTest]
        [Timeout(180000)]
        public IEnumerator Sample_PlaysToItsChoice_SavesRestoresAndCompletes() => UniTask.ToCoroutine(async () =>
        {
            await SceneManager.LoadSceneAsync(SampleSceneName).ToUniTask();
            ScenarioRunner runner = Object.FindAnyObjectByType<ScenarioRunner>();
            _dialogueBox = Object.FindAnyObjectByType<UIDocument>().rootVisualElement;

            await AnswerDialogueBoxUntilAsync(() => IsShown("choices"));
            ScenarioStateCaptureResult capture = await runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            bool readBack = SequencerState.TryReadJson(capture.State.ToJson(), out SequencerState saved, out string readError);
            Assert.That(readBack, Is.True, readError);
            await runner.StopScenarioAsync();

            UniTask<ScenarioRunResult> restoredRun = runner.RestoreStateAsync(saved).Preserve();
            await AnswerDialogueBoxUntilAsync(() => restoredRun.Status != UniTaskStatus.Pending);
            ScenarioRunResult restored = await restoredRun;

            Assert.That(restored.Status, Is.EqualTo(ScenarioRunStatus.Completed), restored.Message);
            Assert.That(restored.LastScenarioId, Is.EqualTo("SampleEnding"));
        });

        [UnityTest]
        [Timeout(180000)]
        public IEnumerator Sample_ShowsTheTranslatedSpeakerNameLineAndChoices() => UniTask.ToCoroutine(async () =>
        {
            await SceneManager.LoadSceneAsync(SampleSceneName).ToUniTask();
            ScenarioRunner runner = Object.FindAnyObjectByType<ScenarioRunner>();
            runner.FindTranslatedText = FindSpanish;
            _dialogueBox = Object.FindAnyObjectByType<UIDocument>().rootVisualElement;

            await AnswerDialogueBoxUntilAsync(() => IsShown("choices"));

            Assert.That(_dialogueBox.Q<Label>("speaker").text, Is.EqualTo("Guía"));
            Assert.That(_dialogueBox.Q<Label>("line").text, Is.EqualTo("Encantado, Alex. Elige un color de fondo."));
            List<Button> choices = _dialogueBox.Q<VisualElement>("choices").Query<Button>().ToList();
            Assert.That(choices.ConvertAll(choice => choice.text), Is.EqualTo(SpanishChoices));
            await runner.StopScenarioAsync();
        });

        [UnityTest]
        [Timeout(180000)]
        public IEnumerator LogicPreview_ShowsTheSourceTextOnARunnerWithALookup() => UniTask.ToCoroutine(async () =>
        {
            await SceneManager.LoadSceneAsync(SampleSceneName).ToUniTask();
            ScenarioRunner runner = Object.FindAnyObjectByType<ScenarioRunner>();
            PanelSettings panelSettings = Object.FindAnyObjectByType<UIDocument>().panelSettings;
            await runner.StopScenarioAsync();
            runner.FindTranslatedText = FindSpanish;
            int firstLine = runner.Database.GetScenario(SampleSceneName).Commands.FindIndex(command => command is CommandTextDialogue);
            GameObject previewObject = new GameObject("Scenario Preview Host");
            previewObject.SetActive(false);
            UIDocument document = previewObject.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            ScenarioPreviewHost host = previewObject.AddComponent<ScenarioPreviewHost>();
            host.Configure(runner, SampleSceneName, firstLine, null);
            host.ConfigureRevision(runner.Database.GetContentHash(SampleSceneName), null);
            host.ConfigureDependencies(new List<string>(), new List<string>(), ScenarioContentHash.CalculateForPreset(runner.DefaultPreset));
            previewObject.SetActive(true);

            await WaitUntilAsync(() => ShownLabels(document).Exists(text => text.StartsWith("Hi, I'm a placeholder", StringComparison.Ordinal)));

            Assert.That(ShownLabels(document), Has.Member("Guide"));
            await runner.StopScenarioAsync();
        });

        [Test]
        public void SaveWithSeenRenames_IsReadWithTheirIds()
        {
            string json = "{\"EngineVersion\":\"" + ScenarioEngineRelease.Version +
                "\",\"SeenRenames\":[{\"OldId\":\"Intro\",\"NewId\":\"Opening\"}]}";

            bool read = SequencerState.TryReadJson(json, out SequencerState saved, out string error);

            Assert.That(read, Is.True, error);
            Assert.That(saved.SeenRenames, Has.Count.EqualTo(1));
            Assert.That((saved.SeenRenames[0].OldId, saved.SeenRenames[0].NewId), Is.EqualTo(("Intro", "Opening")));
        }

        private static string FindSpanish(string scenarioId, string textId, string sourceText) => sourceText switch
        {
            "Guide" => "Guía",
            "Nice to meet you, {PlayerName}. Pick a background color." => "Encantado, {PlayerName}. Elige un color de fondo.",
            "Orange" => "Naranja",
            "Teal" => "Verde azulado",
            _ => "Texto en español.",
        };

        private static List<string> ShownLabels(UIDocument document) =>
            document.rootVisualElement.Query<Label>().ToList().ConvertAll(label => label.text);

        private static async UniTask WaitUntilAsync(Func<bool> isDone)
        {
            for (int frame = 0; frame < FramesBeforeGivingUp; frame++)
            {
                if (isDone()) return;
                await UniTask.Yield();
            }

            Assert.Fail($"The awaited state wasn't reached within {FramesBeforeGivingUp} frames.");
        }

        private async UniTask AnswerDialogueBoxUntilAsync(Func<bool> isDone)
        {
            for (int frame = 0; frame < FramesBeforeGivingUp; frame++)
            {
                if (isDone()) return;
                if (IsShown("continue")) Click(_dialogueBox.Q<Button>("continue"));
                else if (IsShown("name-entry")) Click(_dialogueBox.Q<Button>("confirm-name"));
                else if (IsShown("choices")) Click(_dialogueBox.Q<VisualElement>("choices").Q<Button>());
                await UniTask.Yield();
            }

            Assert.Fail($"The dialogue box didn't reach the awaited state within {FramesBeforeGivingUp} frames.");
        }

        private bool IsShown(string elementName) =>
            _dialogueBox.Q<VisualElement>(elementName).style.display == DisplayStyle.Flex;

        private static void Click(Button button)
        {
            if (button == null) return;
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }
    }
}
