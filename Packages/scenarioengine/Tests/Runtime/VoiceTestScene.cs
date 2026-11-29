using System.Collections.Generic;
using System.Threading.Tasks;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    internal sealed class VoiceTestScene
    {
        private readonly List<Object> _created = new List<Object>();

        public readonly ScenarioRunner Runner;
        public readonly ScenarioDatabase Database;
        public readonly VoiceLibrary Library;
        public readonly RecordingVoiceClipLoader Loader = new RecordingVoiceClipLoader();
        public readonly ScenarioVoicePlayer Player;
        public readonly List<string> Events = new List<string>();

        public VoiceTestScene(bool autoVoicing = true, bool stopOnAdvance = true)
        {
            GameObject runnerObject = Track(new GameObject("Scenario Runner"));
            Runner = runnerObject.AddComponent<ScenarioRunner>();
            Runner.SetCommandPreparer(new EmptyCommandPreparer());
            Database = Track(ScriptableObject.CreateInstance<ScenarioDatabase>());
            Database.AssignRandomIdentityIfMissing();
            GameObject lookPrefab = Track(new GameObject("Guide Look"));
            lookPrefab.AddComponent<RecordingCharacterLook>();
            Database.Characters = Track(TestCharacterCasts.With(new CharacterRecord("GUIDE", "Guide").WithLookPrefab(lookPrefab),
                new CharacterRecord("NAR", "NAR")));
            Library = Track(ScriptableObject.CreateInstance<VoiceLibrary>());
            Library.AutoVoicing = autoVoicing;
            Database.Voices = Library;
            Runner.Database = Database;

            Player = runnerObject.AddComponent<ScenarioVoicePlayer>();
            using (SerializedObject serialized = new SerializedObject(Player))
            {
                serialized.FindProperty("_runner").objectReferenceValue = Runner;
                serialized.FindProperty("_stopOnAdvance").boolValue = stopOnAdvance;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            Player.SetClipLoader(Loader);
            Runner.SetVoicePlayer(Player);
            Player.LineVoiceStarted += (key, speaker) => Events.Add($"start {key} {speaker}");
            Player.LineVoiceFinished += (key, speaker) => Events.Add($"finish {key} {speaker}");
            Player.ClipMissing += key => Events.Add($"missing {key}");
        }

        public CharacterStage Stage { get; private set; }

        public void AttachStage()
        {
            GameObject stageObject = Track(new GameObject("Character Stage"));
            Stage = stageObject.AddComponent<CharacterStage>();
            using (SerializedObject serialized = new SerializedObject(Stage))
            {
                serialized.FindProperty("_runner").objectReferenceValue = Runner;
                SerializedProperty slots = serialized.FindProperty("_slots");
                string[] slotNames = { "Left", "Center", "Right" };
                slots.arraySize = slotNames.Length;
                for (int index = 0; index < slotNames.Length; index++)
                {
                    Transform anchor = new GameObject(slotNames[index]).transform;
                    anchor.SetParent(stageObject.transform, false);
                    SerializedProperty slot = slots.GetArrayElementAtIndex(index);
                    slot.FindPropertyRelative("_name").stringValue = slotNames[index];
                    slot.FindPropertyRelative("_anchor").objectReferenceValue = anchor;
                }
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            Runner.AttachStage(Stage);
        }

        public RecordingCharacterLook ShownLook(string characterId)
        {
            Transform shown = Stage.transform.Find(characterId);
            Assert.That(shown, Is.Not.Null, $"'{characterId}' is not on the stage.");
            return shown.GetComponent<RecordingCharacterLook>();
        }

        public T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }

        public void Destroy()
        {
            Loader.DestroyClips();
            for (int index = _created.Count - 1; index >= 0; index--)
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            _created.Clear();
        }

        public SoScenario NewScenario(string id, params CommandBase[] commands)
        {
            SoScenario scenario = Track(ScriptableObject.CreateInstance<SoScenario>());
            scenario.ScenarioId = id;
            scenario.Commands.AddRange(commands);
            Database.SoScenarios.Add(id, scenario);
            return scenario;
        }

        public static CommandTextDialogue Line(string text, string speaker = "GUIDE") =>
            new CommandTextDialogue { SpeakerId = speaker, DialogueLine = text };

        public List<string> PlayedVoiceAtEachLine { get; } = new List<string>();

        public UniTask<ScenarioRunResult> PlayRecordingVoiceAtEachLineAsync(IScenario scenario)
        {
            Runner.OnDialogueRequested = (_, _, line, _) =>
            {
                PlayedVoiceAtEachLine.Add($"{line}: {Player.CurrentLineVoiceKey ?? "-"}");
                return UniTask.CompletedTask;
            };
            return Runner.PlayScenarioAsync(scenario);
        }

        public async Task<SequencerState> SaveAtLineAsync(IScenario root, string line)
        {
            UniTaskCompletionSource savedLine = new UniTaskCompletionSource();
            Runner.OnDialogueRequested = (_, _, shownLine, ct) =>
                shownLine == line ? savedLine.Task.AttachExternalCancellation(ct) : UniTask.CompletedTask;
            Task<ScenarioRunResult> active = Runner.PlayScenarioAsync(root).AsTask();
            ScenarioStateCaptureResult capture = await Runner.CaptureStateAsync();
            Assert.That(capture.Status, Is.EqualTo(ScenarioCaptureStatus.Captured), capture.Message);
            await Runner.StopScenarioAsync();
            await active;
            return capture.State;
        }
    }
}
