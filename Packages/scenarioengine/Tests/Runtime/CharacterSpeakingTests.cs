using System.Collections.Generic;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;
using UnityEditor.Animations;

using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class CharacterSpeakingTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            _created.Clear();
        }

        [Test]
        public void SetSpeaking_OnACharacterThatIsNotShown_DoesNothing()
        {
            CharacterStage stage = Track(new GameObject("Character Stage")).AddComponent<CharacterStage>();

            Assert.DoesNotThrow(() => stage.SetSpeaking("GUIDE", true));
            Assert.DoesNotThrow(() => stage.SetSpeaking(null, true));
        }

        [Test]
        public void Look_KeepsVoiceLoudnessOnlyWhileSpeaking()
        {
            RecordingCharacterLook look = Track(new GameObject("Look")).AddComponent<RecordingCharacterLook>();

            look.SetVoiceLoudness(0.5f);
            float beforeSpeaking = look.VoiceLoudness;
            look.SetSpeaking(true);
            look.SetVoiceLoudness(1.5f);
            float whileSpeaking = look.VoiceLoudness;
            look.SetSpeaking(true);
            look.SetSpeaking(false);

            Assert.That(beforeSpeaking, Is.Zero);
            Assert.That(whileSpeaking, Is.EqualTo(1f));
            Assert.That(look.IsSpeaking, Is.False);
            Assert.That(look.VoiceLoudness, Is.Zero);
            Assert.That(look.SpeakingChanges, Is.EqualTo(new[] { true, false }));
        }

        [Test]
        public void MeasureLoudness_IsTheRootMeanSquareOfTheSamplesAtFullVolume()
        {
            float[] samples = { 0.2f, -0.2f, 0.2f, -0.2f };

            Assert.That(ScenarioVoicePlayer.MeasureLoudness(samples, 1f), Is.EqualTo(0.2f).Within(0.0001f));
            Assert.That(ScenarioVoicePlayer.MeasureLoudness(samples, 0.5f), Is.EqualTo(0.4f).Within(0.0001f));
            Assert.That(ScenarioVoicePlayer.MeasureLoudness(samples, 0f), Is.Zero);
        }

        [Test]
        public void AnimatorLook_SetsTheSpeakingBoolOfItsController()
        {
            AnimatorController controller = Track(new AnimatorController());
            controller.AddLayer("Base");
            controller.AddParameter("Speaking", AnimatorControllerParameterType.Bool);
            AnimatorCharacterLook look = NewLook(controller, "Speaking");
            Animator animator = look.GetComponent<Animator>();
            animator.Rebind();

            look.SetSpeaking(true);
            bool whileSpeaking = animator.GetBool("Speaking");
            look.SetSpeaking(false);

            Assert.That(whileSpeaking, Is.True);
            Assert.That(animator.GetBool("Speaking"), Is.False);
            List<string> problems = new List<string>();
            look.CollectProblems(problems);
            Assert.That(problems, Is.Empty);
        }

        [Test]
        public void AnimatorLook_ReportsASpeakingParameterTheControllerDoesNotHave()
        {
            AnimatorController controller = Track(new AnimatorController());
            controller.AddLayer("Base");
            AnimatorCharacterLook look = NewLook(controller, "Talking");
            List<string> problems = new List<string>();

            look.CollectProblems(problems);

            Assert.That(problems, Has.Exactly(1).Contains("'Talking'"));
        }

        private AnimatorCharacterLook NewLook(AnimatorController controller, string speakingParameter)
        {
            GameObject lookObject = Track(new GameObject("Look"));
            Animator animator = lookObject.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            AnimatorCharacterLook look = lookObject.AddComponent<AnimatorCharacterLook>();
            using SerializedObject serialized = new SerializedObject(look);
            serialized.FindProperty("_animator").objectReferenceValue = animator;
            serialized.FindProperty("_speakingParameter").stringValue = speakingParameter;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return look;
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}
