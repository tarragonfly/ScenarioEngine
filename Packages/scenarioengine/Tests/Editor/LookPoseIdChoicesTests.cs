using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using ScenarioEngine.Inspector;

using UnityEditor;

using UnityEngine;

using Is = NUnit.Framework.Is;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class LookPoseIdChoicesTests
    {
        [Test]
        public void PoseNameDropdown_ListsThePoseIdsOfTheCharacterWhoseLookPrefabItIs()
        {
            using TemporaryCharacterCast characters = new TemporaryCharacterCast();
            GameObject susieLook = characters.SaveLookPrefab<AnimatorCharacterLook>("Susie Look");
            GameObject anaLook = characters.SaveLookPrefab<AnimatorCharacterLook>("Ana Look");
            characters.Cast.Add(new CharacterRecord("SUSIE", "Susie").WithLookPrefab(susieLook).WithPoseIds("sit", "wave"));
            characters.Cast.Add(new CharacterRecord("ANA", "Ana").WithLookPrefab(anaLook).WithPoseIds("nod"));
            using SerializedObject look = new SerializedObject(susieLook.GetComponent<AnimatorCharacterLook>());
            look.FindProperty("_poses").arraySize = 1;

            bool found = FieldOwner.TryReadMemberOfNearestOwner(look, "_poses.Array.data[0]", "PoseIdChoices", out object choices);

            Assert.That(found, Is.True);
            Assert.That(((IEnumerable<DropdownChoice>)choices).Select(choice => choice.Value), Is.EqualTo(new[] { "sit", "wave" }));
        }
    }
}