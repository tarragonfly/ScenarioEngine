using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class VoiceCommandTextTests
    {
        [TestCase("@voice IntroGUIDE3", "IntroGUIDE3", false, false, 1f)]
        [TestCase("@voice BasicDialogue.12", "BasicDialogue.12", false, false, 1f)]
        [TestCase("@voice none", "none", false, false, 1f)]
        [TestCase("@voice Rain keep:true loop:true", "Rain", true, true, 1f)]
        [TestCase("@voice stop", "stop", false, false, 1f)]
        [TestCase("@voice Rain keep:TRUE volume:0.6", "Rain", true, false, 0.6f)]
        [TestCase("@voice Rain keep:yes", "Rain", true, false, 1f)]
        public void EveryForm_Parses(string source, string key, bool keep, bool loop, float volume)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "Voice");

            Assert.That(document.Diagnostics, Is.Empty);
            CommandVoice voice = (CommandVoice)document.Commands[0];
            Assert.That(voice.Key, Is.EqualTo(key));
            Assert.That(voice.Keep, Is.EqualTo(keep));
            Assert.That(voice.Loop, Is.EqualTo(loop));
            Assert.That(voice.Volume, Is.EqualTo(volume).Within(0.0001f));
        }

        [Test]
        public void KeepWithAValueThatIsNotABool_IsAParseError()
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument("@voice Rain keep:maybe", "Voice");

            Assert.That(document.Diagnostics, Is.Not.Empty);
        }

        [TestCase("@voice IntroGUIDE3")]
        [TestCase("@voice none")]
        [TestCase("@voice stop")]
        [TestCase("@voice Rain keep:true loop:true")]
        [TestCase("@voice Rain keep:true volume:0.6")]
        public void Formatter_WritesTheShortFormAndRoundTrips(string source)
        {
            CommandVoice voice = (CommandVoice)ScenarioTextParser.ParseDocument(source, "Voice").Commands[0];

            Assert.That(ScenarioCommandTextFormatter.TryFormat(voice, out string text), Is.True);
            Assert.That(text, Is.EqualTo(source));
            Assert.That(ScenarioCommandTextFormatter.CanRoundTrip(voice), Is.True);
        }
    }
}
