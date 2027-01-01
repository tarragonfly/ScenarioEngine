using System;
using System.Collections;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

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

        private VisualElement _dialogueBox;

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
