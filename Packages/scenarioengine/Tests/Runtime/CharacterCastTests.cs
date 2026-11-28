using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEngine;

using Is = NUnit.Framework.Is;

namespace ScenarioEngine.Tests
{
    public sealed class CharacterCastTests
    {
        private CharacterCast _cast;

        [TearDown]
        public void TearDown()
        {
            if (_cast != null) Object.DestroyImmediate(_cast);
        }

        [Test]
        public void TryFind_MatchesIdsIgnoringCase_AndUsesDefaultsUnlessTheCharacterOverridesThem()
        {
            Color defaultColor = new Color(0.2f, 0.4f, 0.6f);
            Color ownColor = new Color(1f, 0f, 0f);
            _cast = TestCharacterCasts.With(
                new CharacterRecord("NAR", "Narrator"),
                new CharacterRecord("MIA", "Mia").WithSpeakerStyle(SpeakerStyle.Colored).WithSpeakerColor(ownColor));
            _cast.SetDefaults(new CharacterDefaults(SpeakerStyle.Hidden, defaultColor, "Center", 0.3f));

            Assert.That(_cast.TryFind("nar", out CharacterProfile narrator), Is.True);
            Assert.That(narrator.Id, Is.EqualTo("NAR"));
            Assert.That(narrator.SpeakerStyle, Is.EqualTo(SpeakerStyle.Hidden));
            Assert.That(narrator.SpeakerColor, Is.EqualTo(defaultColor));

            Assert.That(_cast.TryFind("MIA", out CharacterProfile mia), Is.True);
            Assert.That(mia.SpeakerStyle, Is.EqualTo(SpeakerStyle.Colored));
            Assert.That(mia.SpeakerColor, Is.EqualTo(ownColor));

            Assert.That(_cast.TryFind("XYZ", out _), Is.False);
            Assert.That(_cast.TryFind(" ", out _), Is.False);
        }

        [Test]
        public void TryFind_ShowsTheIdWhenTheDisplayNameIsEmpty()
        {
            _cast = TestCharacterCasts.With(new CharacterRecord("PNG", " "));

            Assert.That(_cast.TryFind("PNG", out CharacterProfile profile), Is.True);
            Assert.That(profile.DisplayName, Is.EqualTo("PNG"));
        }

        [TestCase("NAR", true)]
        [TestCase("Fix_Speaker2", true)]
        [TestCase("2NAR", false)]
        [TestCase("N A", false)]
        [TestCase("NAR:", false)]
        [TestCase("", false)]
        [TestCase(null, false)]
        public void IsValidId_AcceptsALetterThenLettersDigitsOrUnderscores(string id, bool valid)
        {
            Assert.That(CharacterRecord.IsValidId(id), Is.EqualTo(valid));
        }
    }
}