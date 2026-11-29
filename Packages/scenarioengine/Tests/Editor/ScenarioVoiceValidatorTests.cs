using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioVoiceValidatorTests
    {
        private readonly List<Object> _created = new List<Object>();
        private VoiceLibrary _library;
        private CharacterCast _cast;
        private TemporaryVoiceFolder _folder;

        [SetUp]
        public void SetUp()
        {
            _library = Track(ScriptableObject.CreateInstance<VoiceLibrary>());
            _library.VoiceFolder = "Assets/NoVoiceFolderHere";
            _cast = Track(TestCharacterCasts.With(new CharacterRecord("GUIDE", "Guide"), new CharacterRecord("NAR", "Narrator")));
        }

        [TearDown]
        public void TearDown()
        {
            _folder?.Dispose();
            _folder = null;
            for (int index = _created.Count - 1; index >= 0; index--)
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            _created.Clear();
        }

        [Test]
        public void KeyUnknown_FiresForAKeyWithNoEntryAndNotOnceTheEntryExists()
        {
            CommandBase[] commands = { Voice("IntroGUIDE3"), Line("Hello.") };

            Assert.That(Codes("Intro", commands), Is.EqualTo(new[] { "SCN-VOICE-KEY-UNKNOWN" }));
            AddEntry("IntroGUIDE3");
            Assert.That(Codes("Intro", commands), Is.Empty);
        }

        [Test]
        public void KeyInvalid_FiresForAVoiceKeyWithASpace()
        {
            Assert.That(Codes("Intro", Voice("Has space"), Line("Hello.")), Is.EqualTo(new[] { "SCN-VOICE-KEY-INVALID" }));
            AddEntry("HasSpace");
            Assert.That(Codes("Intro", Voice("HasSpace"), Line("Hello.")), Is.Empty);
        }

        [Test]
        public void NoLine_FiresWhenAGoToComesBeforeTheNextLine()
        {
            AddEntry("IntroGUIDE3");

            Assert.That(Codes("Intro", Voice("IntroGUIDE3"), new CommandGoToScenario { TargetScenarioId = "Next" }, Line("Hello.")),
                Is.EqualTo(new[] { "SCN-VOICE-NO-LINE" }));
            Assert.That(Codes("Intro", Voice("IntroGUIDE3"), Line("Hello.")), Is.Empty);
        }

        [Test]
        public void Stacked_FiresOnTheSecondVoiceForOneLine()
        {
            AddEntry("First");
            AddEntry("Second");

            List<ScenarioDiagnostic> diagnostics = VoiceDiagnostics("Intro", Voice("First"), Voice("Second"), Line("Hello."));

            Assert.That(diagnostics.Select(diagnostic => diagnostic.Code), Is.EqualTo(new[] { "SCN-VOICE-STACKED" }));
            Assert.That(diagnostics[0].CommandIndex, Is.EqualTo(1));
        }

        [Test]
        public void Form_FiresForKeepOnNoneAndForLoopWithoutKeep()
        {
            AddEntry("Rain");
            CommandVoice keptNone = Voice("none");
            keptNone.Keep = true;
            CommandVoice loopWithoutKeep = Voice("Rain");
            loopWithoutKeep.Loop = true;
            CommandVoice keptLoop = Voice("Rain");
            keptLoop.Keep = true;
            keptLoop.Loop = true;

            Assert.That(Codes("Intro", keptNone, Line("Hello.")), Is.EqualTo(new[] { "SCN-VOICE-FORM" }));
            Assert.That(Codes("Intro", loopWithoutKeep, Line("Hello.")), Is.EqualTo(new[] { "SCN-VOICE-FORM" }));
            Assert.That(Codes("Intro", keptLoop, Line("Hello.")), Is.Empty);
        }

        [Test]
        public void Volume_FiresOutsideZeroToOne()
        {
            AddEntry("IntroGUIDE3");
            CommandVoice loud = Voice("IntroGUIDE3");
            loud.Volume = 1.5f;
            CommandVoice quiet = Voice("IntroGUIDE3");
            quiet.Volume = 0.4f;

            Assert.That(Codes("Intro", loud, Line("Hello.")), Is.EqualTo(new[] { "SCN-VOICE-VOLUME" }));
            Assert.That(Codes("Intro", quiet, Line("Hello.")), Is.Empty);
        }

        [Test]
        public void ScenarioName_FiresWhenAutovoicingNeedsAKeyFromAnIdWithASpace()
        {
            _library.AutoVoicing = true;

            Assert.That(Codes("Basic Dialogue", Line("Hello.")), Is.EqualTo(new[] { "SCN-VOICE-SCENARIO-NAME" }));
            Assert.That(Codes("BasicDialogue", Line("Hello.")), Is.Empty);
            _library.AutoVoicing = false;
            Assert.That(Codes("Basic Dialogue", Line("Hello.")), Is.Empty);
        }

        [Test]
        public void ScenarioName_IsQuietWhenEveryLineHasAVoiceCommand()
        {
            _library.AutoVoicing = true;
            AddEntry("IntroGUIDE3");

            Assert.That(Codes("Basic Dialogue", Voice("IntroGUIDE3"), Line("Hello."), Voice("none"), Line("Quiet.")), Is.Empty);
        }

        [Test]
        public void LineNumber_FiresForAZeroPaddedAutovoiceKeyThatNeverPlays()
        {
            _library.AutoVoicing = true;
            AddEntry("Root.01");

            List<ScenarioDiagnostic> diagnostics = ProjectDiagnostics(AssetScenario("Root", Line("One.")));

            Assert.That(diagnostics.Select(diagnostic => diagnostic.Code), Is.EqualTo(new[] { "SCN-VOICE-LINE-NUMBER" }));
            Assert.That(diagnostics[0].Message, Does.Contain("'Root.1'"));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void LineNumber_FiresForAKeyTwoLinesOffAndNotForAnExactMatch(bool isText)
        {
            _library.AutoVoicing = true;
            ScenarioVoiceProjectScenario scenario = isText
                ? TextScenario("Root", "GUIDE: One.\n@char GUIDE\n@char GUIDE pose:Happy\nGUIDE: Four.\n")
                : AssetScenario("Root", Line("One."), new CommandDelay(), new CommandDelay(), Line("Four."));
            AddEntry("Root.4");
            AddEntry("Root.2");

            List<ScenarioDiagnostic> diagnostics = ProjectDiagnostics(scenario);

            Assert.That(diagnostics.Select(diagnostic => diagnostic.Code), Is.EqualTo(new[] { "SCN-VOICE-LINE-NUMBER" }));
            Assert.That(diagnostics[0].Message, Does.Contain("'Root.2'"));
        }

        [Test]
        public void LineNumber_IsQuietWhenAVoiceCommandUsesTheKey()
        {
            _library.AutoVoicing = true;
            AddEntry("Root.2");

            Assert.That(ProjectDiagnostics(AssetScenario("Root", Voice("Root.2"), Line("One."))), Is.Empty);
        }

        [Test]
        public void ScenarioUnknown_FiresForAnAutovoiceKeyOfAMissingScenario()
        {
            _library.AutoVoicing = true;
            AddEntry("Gone.3");

            Assert.That(ProjectDiagnostics(AssetScenario("Root", Line("One."))).Select(diagnostic => diagnostic.Code),
                Is.EqualTo(new[] { "SCN-VOICE-SCENARIO-UNKNOWN" }));
        }

        [Test]
        public void LibraryKeys_ReportInvalidReservedAndDuplicateKeys()
        {
            AddEntry("Bad key");
            AddEntry("none");
            AddEntry("Twice");
            AddEntry("twice");

            Assert.That(ProjectDiagnostics().Select(diagnostic => diagnostic.Code),
                Is.EquivalentTo(new[] { "SCN-VOICE-KEY-INVALID", "SCN-VOICE-RESERVED-KEY", "SCN-VOICE-DUPLICATE-KEY" }));
        }

        [Test]
        public void DuplicateKey_FiresForClipsWithTheSameFileNameAndNamesBothPaths()
        {
            _folder = new TemporaryVoiceFolder();
            _library.VoiceFolder = _folder.FolderPath;
            _folder.AddClip("A/Line.wav");
            _folder.AddClip("B/line.wav");

            List<ScenarioDiagnostic> diagnostics = ProjectDiagnostics().Where(diagnostic => diagnostic.Code == "SCN-VOICE-DUPLICATE-KEY").ToList();

            Assert.That(diagnostics.Count, Is.EqualTo(1));
            Assert.That(diagnostics[0].Message, Does.Contain("A/Line.wav").And.Contain("B/line.wav"));
        }

        [Test]
        public void LoadType_FiresForALinkedClipThatDoesNotStreamAndNotOnceItDoes()
        {
            _folder = new TemporaryVoiceFolder();
            AudioClip clip = _folder.AddClip("IntroGUIDE3.wav");
            _library.Entries.Add(new VoiceClipEntry { Key = "IntroGUIDE3", Clip = clip });

            Assert.That(ProjectDiagnostics().Select(diagnostic => diagnostic.Code), Is.EqualTo(new[] { "SCN-VOICE-LOAD-TYPE" }));
            string path = AssetDatabase.GetAssetPath(clip);
            AudioImporter importer = (AudioImporter)AssetImporter.GetAtPath(path);
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.Streaming;
            importer.defaultSampleSettings = settings;
            importer.SaveAndReimport();
            Assert.That(ProjectDiagnostics(), Is.Empty);
        }

        [Test]
        public void ClipsLoadedByGame_SkipsTheLookups()
        {
            _library.ClipsLoadedByGame = true;
            _library.AutoVoicing = true;
            AddEntry("Root.2");

            Assert.That(Codes("Root", Voice("IntroGUIDE3"), Line("One.")), Is.Empty);
            Assert.That(ProjectDiagnostics(AssetScenario("Root", Line("One."), new CommandDelay())), Is.Empty);
        }

        [Test]
        public void NoLibrary_ReportsNoVoiceDiagnostics()
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass("Basic Dialogue", "test.asset", result, result.References,
                new Dictionary<string, VariableType>(), new ScenarioCastFacts(), ScenarioVoiceFacts.Collect(null, _cast));

            ScenarioProjectValidator.ValidateCommands(pass, new CommandBase[] { Voice("Has space"), Line("Hello.") }, null);
            ScenarioVoiceValidator.ValidateProject(result, ScenarioVoiceFacts.Collect(null, _cast), new List<ScenarioVoiceProjectScenario>());

            Assert.That(result.Diagnostics.Where(diagnostic => diagnostic.Code.StartsWith("SCN-VOICE")), Is.Empty);
        }

        [TestCase("Hello  there.\n", false)]
        [TestCase("hello there.", true)]
        public void TextChanged_IgnoresWhitespaceAndCountsACaseChange(string text, bool changed)
        {
            _library.AutoVoicing = true;
            AddEntry("Root.1", "GUIDE", "Hello there.");

            List<ScenarioDiagnostic> diagnostics = VoiceDiagnostics("Root", Line(text));

            Assert.That(diagnostics.Select(diagnostic => diagnostic.Code), changed ? Is.EqualTo(new[] { "SCN-VOICE-TEXT-CHANGED" }) : Is.Empty);
        }

        [Test]
        public void TextChanged_ComparesTheSpeakerAndSkipsAnEntryWithoutLinkedText()
        {
            _library.AutoVoicing = true;
            AddEntry("Root.1", "NAR", "Hello.");
            AddEntry("Root.2");

            Assert.That(Codes("Root", Line("Hello."), Line("Anything.")), Is.EqualTo(new[] { "SCN-VOICE-TEXT-CHANGED" }));
        }

        [Test]
        public void TextChanged_IsQuietForAKeyReusedByTwoLinesWhenOneMatches()
        {
            AddEntry("Greeting", "GUIDE", "Hello.");

            Assert.That(Codes("Root", Voice("Greeting"), Line("Hello."), Voice("Greeting"), Line("Hello again.")), Is.Empty);
        }

        [Test]
        public void Resolve_AgreesWithTheRuntimeForAVoiceFollowedByAChoice()
        {
            _library.AutoVoicing = true;
            AddEntry("IntroGUIDE3");
            CommandBase[] commands = { Voice("IntroGUIDE3"), new CommandChoice(), Line("After the choice.") };

            ScenarioVoiceLine line = ScenarioVoiceLines.Resolve("Root", commands, Facts()).Lines.Single();

            Assert.That(CommandVoice.FindTargetLineIndex(commands, 0), Is.EqualTo(-1));
            Assert.That(line.Voicing, Is.EqualTo(ScenarioVoicing.Auto));
            Assert.That(line.Key, Is.EqualTo("Root.3"));
        }

        [Test]
        public void Resolve_UsesTheCastIdForASpeakerTypedInAnotherCaseAndSkipsNeverVoicedSpeakers()
        {
            _library.AutoVoicing = true;
            _library.NeverVoicedSpeakers.Add("nar");

            List<ScenarioVoiceLine> lines = ScenarioVoiceLines.Resolve("Root", new CommandBase[] { Line("Hi.", "guide"), Line("Narration.", "NAR"), Line("...") }, Facts()).Lines;

            Assert.That(lines[0].SpeakerId, Is.EqualTo("GUIDE"));
            Assert.That(lines.Select(line => line.NeedsVoice), Is.EqualTo(new[] { true, false, false }));
        }

        private ScenarioVoiceFacts Facts() => ScenarioVoiceFacts.Collect(_library, _cast);

        private List<ScenarioDiagnostic> VoiceDiagnostics(string scenarioId, params CommandBase[] commands)
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass(scenarioId, "test.asset", result, result.References,
                new Dictionary<string, VariableType>(), new ScenarioCastFacts(), Facts());
            ScenarioProjectValidator.ValidateCommands(pass, commands, null);
            return result.Diagnostics.Where(diagnostic => diagnostic.Code.StartsWith("SCN-VOICE")).ToList();
        }

        private string[] Codes(string scenarioId, params CommandBase[] commands) =>
            VoiceDiagnostics(scenarioId, commands).Select(diagnostic => diagnostic.Code).ToArray();

        private List<ScenarioDiagnostic> ProjectDiagnostics(params ScenarioVoiceProjectScenario[] scenarios)
        {
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioVoiceValidator.ValidateProject(result, Facts(), scenarios);
            return result.Diagnostics;
        }

        private static ScenarioVoiceProjectScenario TextScenario(string id, string source) => new ScenarioVoiceProjectScenario
        {
            ScenarioId = id,
            AssetPath = id + ".scn",
            Commands = ScenarioTextParser.ParseDocument(source, id).Commands,
            IsText = true,
        };

        private static ScenarioVoiceProjectScenario AssetScenario(string id, params CommandBase[] commands) =>
            new ScenarioVoiceProjectScenario { ScenarioId = id, AssetPath = id + ".asset", Commands = commands };

        private void AddEntry(string key, string linkedSpeaker = null, string linkedText = null)
        {
            AudioClip clip = Track(AudioClip.Create(key, 400, 1, 8000, false));
            _library.Entries.Add(new VoiceClipEntry { Key = key, Clip = clip, LinkedSpeakerId = linkedSpeaker, LinkedText = linkedText });
        }

        private static CommandVoice Voice(string key) => new CommandVoice { Key = key };

        private static CommandTextDialogue Line(string text, string speaker = "GUIDE") =>
            new CommandTextDialogue { SpeakerId = speaker, DialogueLine = text };

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}
