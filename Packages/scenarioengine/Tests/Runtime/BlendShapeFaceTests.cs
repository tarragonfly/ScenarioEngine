using System;
using System.Collections.Generic;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class BlendShapeFaceTests
    {
        private static readonly string[] ShapeNames = { "MTH_Open", "MTH_Open_Flat", "MTH_Open_Half", "EYE_Blink_L", "EYE_Blink_R" };

        private readonly List<Object> _created = new List<Object>();
        private RecordingCharacterLook _look;
        private SkinnedMeshRenderer _renderer;
        private BlendShapeFace _face;

        [SetUp]
        public void SetUp()
        {
            Mesh mesh = Track(new Mesh { name = "Face" });
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            foreach (string shape in ShapeNames) mesh.AddBlendShapeFrame(shape, 100f, new Vector3[3], null, null);

            GameObject lookObject = Track(new GameObject("Look"));
            _look = lookObject.AddComponent<RecordingCharacterLook>();
            _renderer = lookObject.AddComponent<SkinnedMeshRenderer>();
            _renderer.sharedMesh = mesh;
            _face = lookObject.AddComponent<BlendShapeFace>();
            Configure(face => face.FindProperty("_faceRenderer").objectReferenceValue = _renderer);
        }

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            _created.Clear();
        }

        [Test]
        public void Mouth_OpensWithTheLoudnessWhileTheCharacterSpeaks()
        {
            UseMouth(smoothingSeconds: 0f);
            _look.SetSpeaking(true);

            _look.SetVoiceLoudness(0.11f);
            _face.Advance(0.02f);
            float halfLoud = Weight("MTH_Open");
            _look.SetVoiceLoudness(0.3f);
            _face.Advance(0.02f);
            float loud = Weight("MTH_Open");
            _look.SetSpeaking(false);
            _face.Advance(0.02f);

            Assert.That(halfLoud, Is.EqualTo(50f).Within(0.01f));
            Assert.That(loud, Is.EqualTo(100f));
            Assert.That(Weight("MTH_Open"), Is.Zero);
        }

        [Test]
        public void Mouth_FollowsTheLoudnessOverItsSmoothingSeconds()
        {
            UseMouth(smoothingSeconds: 0.1f);
            _look.SetSpeaking(true);
            _look.SetVoiceLoudness(0.2f);

            _face.Advance(0.1f);

            Assert.That(Weight("MTH_Open"), Is.EqualTo(100f * (1f - Mathf.Exp(-1f))).Within(0.01f));
        }

        [Test]
        public void Mouth_WithNoMouthShape_IsLeftToTheAnimator()
        {
            SetWeight("MTH_Open", 30f);
            _look.SetSpeaking(true);
            _look.SetVoiceLoudness(1f);

            _face.Advance(0.1f);

            Assert.That(Weight("MTH_Open"), Is.EqualTo(30f));
        }

        [Test]
        public void Mouth_WithAFlatMouthShape_BlendsFromTheFlatShapeToTheOpenShapeWithTheLoudness()
        {
            UseMouth(smoothingSeconds: 0f);
            UseFlatMouthShape("MTH_Open_Flat", smallestOpenMouthHeight: 0.25f);
            _look.SetSpeaking(true);

            _look.SetVoiceLoudness(0.11f);
            _face.Advance(0.02f);
            float halfLoudOpen = Weight("MTH_Open");
            float halfLoudFlat = Weight("MTH_Open_Flat");
            _look.SetVoiceLoudness(0.3f);
            _face.Advance(0.02f);

            Assert.That(halfLoudOpen, Is.EqualTo(50f).Within(0.01f));
            Assert.That(halfLoudFlat, Is.EqualTo(50f).Within(0.01f));
            Assert.That(Weight("MTH_Open"), Is.EqualTo(100f));
            Assert.That(Weight("MTH_Open_Flat"), Is.Zero);
        }

        [Test]
        public void Mouth_WithAFlatMouthShape_IsClosedBelowTheSmallestOpenMouthHeight()
        {
            UseMouth(smoothingSeconds: 0f);
            UseFlatMouthShape("MTH_Open_Flat", smallestOpenMouthHeight: 0.25f);
            _look.SetSpeaking(true);

            _look.SetVoiceLoudness(0.047f);
            _face.Advance(0.02f);
            float quietOpen = Weight("MTH_Open");
            float quietFlat = Weight("MTH_Open_Flat");
            _look.SetVoiceLoudness(0.3f);
            _face.Advance(0.02f);
            _look.SetSpeaking(false);
            _face.Advance(0.02f);

            Assert.That(quietOpen, Is.Zero);
            Assert.That(quietFlat, Is.Zero);
            Assert.That(Weight("MTH_Open"), Is.Zero);
            Assert.That(Weight("MTH_Open_Flat"), Is.Zero);
        }

        [Test]
        public void Mouth_WithAHalfOpenMouthShape_KeepsTheOpenShapeFullAndLowersItWithTheHalfShape()
        {
            UseMouth(smoothingSeconds: 0f);
            UseHalfOpenMouthShape("MTH_Open_Half", smallestOpenMouthHeight: 0.25f);
            _look.SetSpeaking(true);

            _look.SetVoiceLoudness(0.11f);
            _face.Advance(0.02f);
            float halfLoudOpen = Weight("MTH_Open");
            float halfLoudHalf = Weight("MTH_Open_Half");
            _look.SetVoiceLoudness(0.155f);
            _face.Advance(0.02f);
            float threeQuartersLoudOpen = Weight("MTH_Open");
            float threeQuartersLoudHalf = Weight("MTH_Open_Half");
            _look.SetVoiceLoudness(0.3f);
            _face.Advance(0.02f);

            Assert.That(halfLoudOpen, Is.EqualTo(100f));
            Assert.That(halfLoudHalf, Is.EqualTo(100f).Within(0.01f));
            Assert.That(threeQuartersLoudOpen, Is.EqualTo(100f));
            Assert.That(threeQuartersLoudHalf, Is.EqualTo(50f).Within(0.01f));
            Assert.That(Weight("MTH_Open"), Is.EqualTo(100f));
            Assert.That(Weight("MTH_Open_Half"), Is.Zero);
        }

        [Test]
        public void Mouth_WithAHalfOpenMouthShape_ShowsHalfHeightFromTheSmallestOpenMouthHeightAndIsClosedBelowIt()
        {
            UseMouth(smoothingSeconds: 0f);
            UseHalfOpenMouthShape("MTH_Open_Half", smallestOpenMouthHeight: 0.25f);
            _look.SetSpeaking(true);

            _look.SetVoiceLoudness(0.047f);
            _face.Advance(0.02f);
            float quietOpen = Weight("MTH_Open");
            float quietHalf = Weight("MTH_Open_Half");
            _look.SetVoiceLoudness(0.074f);
            _face.Advance(0.02f);
            float lowOpen = Weight("MTH_Open");
            float lowHalf = Weight("MTH_Open_Half");
            _look.SetSpeaking(false);
            _face.Advance(0.02f);

            Assert.That(quietOpen, Is.Zero);
            Assert.That(quietHalf, Is.Zero);
            Assert.That(lowOpen, Is.EqualTo(100f));
            Assert.That(lowHalf, Is.EqualTo(100f));
            Assert.That(Weight("MTH_Open"), Is.Zero);
            Assert.That(Weight("MTH_Open_Half"), Is.Zero);
        }

        [Test]
        public void Mouth_WithAHalfOpenAndAFlatMouthShape_LeavesTheFlatShapeClosed()
        {
            UseMouth(smoothingSeconds: 0f);
            UseFlatMouthShape("MTH_Open_Flat", smallestOpenMouthHeight: 0.25f);
            UseHalfOpenMouthShape("MTH_Open_Half", smallestOpenMouthHeight: 0.25f);
            _look.SetSpeaking(true);
            _look.SetVoiceLoudness(0.11f);

            _face.Advance(0.02f);

            Assert.That(Weight("MTH_Open"), Is.EqualTo(100f));
            Assert.That(Weight("MTH_Open_Half"), Is.EqualTo(100f).Within(0.01f));
            Assert.That(Weight("MTH_Open_Flat"), Is.Zero);
        }

        [Test]
        public void Mouth_WhenTheHalfOpenShapeIsSwitchedOff_BlendsWithTheFlatShapeAndClearsTheHalfShape()
        {
            UseMouth(smoothingSeconds: 0f);
            UseFlatMouthShape("MTH_Open_Flat", smallestOpenMouthHeight: 0.25f);
            UseHalfOpenMouthShape("MTH_Open_Half", smallestOpenMouthHeight: 0.25f);
            _look.SetSpeaking(true);
            _look.SetVoiceLoudness(0.11f);
            _face.Advance(0.02f);
            float halfShapeWhileOn = Weight("MTH_Open_Half");

            Configure(face => face.FindProperty("_usesHalfOpenMouthShape").boolValue = false);
            _face.Advance(0.02f);

            Assert.That(halfShapeWhileOn, Is.EqualTo(100f).Within(0.01f));
            Assert.That(Weight("MTH_Open"), Is.EqualTo(50f).Within(0.01f));
            Assert.That(Weight("MTH_Open_Flat"), Is.EqualTo(50f).Within(0.01f));
            Assert.That(Weight("MTH_Open_Half"), Is.Zero);
        }

        [Test]
        public void Blink_ClosesAndOpensTheEyesAfterTheTimeBetweenBlinks()
        {
            UseBlinking(doubleBlinkChance: 0f);

            _face.Advance(0.5f);
            float beforeBlink = Weight("EYE_Blink_L");
            _face.Advance(0.6f);
            float halfwayLeft = Weight("EYE_Blink_L");
            float halfwayRight = Weight("EYE_Blink_R");
            _face.Advance(0.15f);

            Assert.That(beforeBlink, Is.Zero);
            Assert.That(halfwayLeft, Is.EqualTo(100f).Within(0.01f));
            Assert.That(halfwayRight, Is.EqualTo(100f).Within(0.01f));
            Assert.That(Weight("EYE_Blink_L"), Is.Zero);
        }

        [Test]
        public void Blink_WhenTheDoubleBlinkChanceHits_BlinksAgainRightAway()
        {
            UseBlinking(doubleBlinkChance: 1f);

            _face.Advance(1.1f);
            _face.Advance(0.15f);
            float betweenBlinks = Weight("EYE_Blink_L");
            _face.Advance(0.15f);

            Assert.That(betweenBlinks, Is.Zero);
            Assert.That(Weight("EYE_Blink_L"), Is.EqualTo(50f).Within(0.01f));
        }

        [Test]
        public void Blink_WhenOff_LeavesTheEyeShapesAlone()
        {
            Configure(face => SetShapes(face.FindProperty("_blinkShapes"), "EYE_Blink_L"));
            SetWeight("EYE_Blink_L", 42f);

            _face.Advance(10f);

            Assert.That(Weight("EYE_Blink_L"), Is.EqualTo(42f));
        }

        [Test]
        public void CollectProblems_ReportsUnknownShapesAndAnOpenLoudnessNotAboveTheClosedOne()
        {
            Configure(face =>
            {
                face.FindProperty("_mouthOpenShape").stringValue = "MTH_Wide";
                face.FindProperty("_closedMouthLoudness").floatValue = 0.3f;
                face.FindProperty("_openMouthLoudness").floatValue = 0.2f;
                face.FindProperty("_blinks").boolValue = true;
                SetShapes(face.FindProperty("_blinkShapes"), "EYE_Blink_L", "EYE_Wink");
            });
            List<string> problems = new List<string>();

            _face.CollectProblems(problems);

            Assert.That(problems, Has.Count.EqualTo(3));
            Assert.That(problems, Has.Exactly(1).Contains("'MTH_Wide'"));
            Assert.That(problems, Has.Exactly(1).Contains("'EYE_Wink'"));
            Assert.That(problems, Has.Exactly(1).Contains("Open Mouth Loudness"));
        }

        [Test]
        public void CollectProblems_ReportsAFlatMouthShapeTheMeshDoesNotHave()
        {
            UseMouth(smoothingSeconds: 0f);
            UseFlatMouthShape("MTH_Flat", smallestOpenMouthHeight: 0.25f);
            List<string> problems = new List<string>();

            _face.CollectProblems(problems);

            Assert.That(problems, Has.Count.EqualTo(1));
            Assert.That(problems[0], Does.Contain("'MTH_Flat'"));
        }

        [Test]
        public void CollectProblems_ReportsAFlatMouthShapeWithNoMouthOpenShape()
        {
            UseFlatMouthShape("MTH_Open_Flat", smallestOpenMouthHeight: 0.25f);
            List<string> problems = new List<string>();

            _face.CollectProblems(problems);

            Assert.That(problems, Has.Count.EqualTo(1));
            Assert.That(problems[0], Does.Contain("no Mouth Open Shape"));
        }

        [Test]
        public void CollectProblems_ReportsAHalfOpenMouthShapeTheMeshDoesNotHave()
        {
            UseMouth(smoothingSeconds: 0f);
            UseHalfOpenMouthShape("MTH_Half", smallestOpenMouthHeight: 0.25f);
            List<string> problems = new List<string>();

            _face.CollectProblems(problems);

            Assert.That(problems, Has.Count.EqualTo(1));
            Assert.That(problems[0], Does.Contain("'MTH_Half'"));
        }

        private void UseHalfOpenMouthShape(string shape, float smallestOpenMouthHeight) => Configure(face =>
        {
            face.FindProperty("_halfOpenMouthShape").stringValue = shape;
            face.FindProperty("_smallestOpenMouthHeight").floatValue = smallestOpenMouthHeight;
        });

        private void UseFlatMouthShape(string shape, float smallestOpenMouthHeight) => Configure(face =>
        {
            face.FindProperty("_flatMouthShape").stringValue = shape;
            face.FindProperty("_smallestOpenMouthHeight").floatValue = smallestOpenMouthHeight;
        });

        private void UseMouth(float smoothingSeconds) => Configure(face =>
        {
            face.FindProperty("_mouthOpenShape").stringValue = "MTH_Open";
            face.FindProperty("_closedMouthLoudness").floatValue = 0.02f;
            face.FindProperty("_openMouthLoudness").floatValue = 0.2f;
            face.FindProperty("_openMouthWeight").floatValue = 100f;
            face.FindProperty("_mouthSmoothingSeconds").floatValue = smoothingSeconds;
        });

        private void UseBlinking(float doubleBlinkChance) => Configure(face =>
        {
            face.FindProperty("_blinks").boolValue = true;
            SetShapes(face.FindProperty("_blinkShapes"), "EYE_Blink_L", "EYE_Blink_R");
            face.FindProperty("_shortestSecondsBetweenBlinks").floatValue = 1f;
            face.FindProperty("_longestSecondsBetweenBlinks").floatValue = 1f;
            face.FindProperty("_doubleBlinkChance").floatValue = doubleBlinkChance;
            face.FindProperty("_blinkSeconds").floatValue = 0.2f;
        });

        private void Configure(Action<SerializedObject> change)
        {
            using SerializedObject face = new SerializedObject(_face);
            change(face);
            face.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetShapes(SerializedProperty shapes, params string[] names)
        {
            shapes.arraySize = names.Length;
            for (int index = 0; index < names.Length; index++) shapes.GetArrayElementAtIndex(index).stringValue = names[index];
        }

        private float Weight(string shape) => _renderer.GetBlendShapeWeight(_renderer.sharedMesh.GetBlendShapeIndex(shape));

        private void SetWeight(string shape, float weight) =>
            _renderer.SetBlendShapeWeight(_renderer.sharedMesh.GetBlendShapeIndex(shape), weight);

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}