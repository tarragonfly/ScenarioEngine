using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;

namespace ScenarioEngine.Tests
{
    public sealed class AnimatorLookOpacityTests
    {
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            for (int index = _created.Count - 1; index >= 0; index--)
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            _created.Clear();
        }

        [Test]
        public void SetOpacity_GivesEachMaterialSlotItsOwnColorWithTheAlphaScaled()
        {
            GameObject lookObject = Track(new GameObject("Look"));
            MeshRenderer meshRenderer = lookObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterials = new[] { NewMaterial(Color.red), NewMaterial(new Color(0f, 0f, 0f, 0.8f)) };
            AnimatorCharacterLook look = lookObject.AddComponent<AnimatorCharacterLook>();

            look.SetOpacity(1f);
            Color bodyAtFullOpacity = PropertyBlockColor(meshRenderer, 0);
            Color outlineAtFullOpacity = PropertyBlockColor(meshRenderer, 1);
            look.SetOpacity(0.5f);

            Assert.That(bodyAtFullOpacity, Is.EqualTo(Color.red));
            Assert.That(outlineAtFullOpacity, Is.EqualTo(new Color(0f, 0f, 0f, 0.8f)));
            Assert.That(PropertyBlockColor(meshRenderer, 0), Is.EqualTo(new Color(1f, 0f, 0f, 0.5f)));
            Assert.That(PropertyBlockColor(meshRenderer, 1), Is.EqualTo(new Color(0f, 0f, 0f, 0.4f)));
        }

        private Material NewMaterial(Color color) => Track(new Material(Shader.Find("Unlit/Color")) { color = color });

        private static Color PropertyBlockColor(MeshRenderer meshRenderer, int materialIndex)
        {
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            meshRenderer.GetPropertyBlock(block, materialIndex);
            return block.GetColor(ColorId);
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}
