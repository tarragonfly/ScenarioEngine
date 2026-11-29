using System.Collections.Generic;
using System.IO;
using System.Linq;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class VoiceKeyToolTests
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
        public void Suggest_NumbersAfterTheNearestSameSpeakerKeyAbove()
        {
            Assert.That(SuggestedKeys("Intro", Voice("IntroGUIDE3"), Line("A"), Line("B"), Line("C", "NAR")),
                Is.EqualTo(new[] { "IntroGUIDE4", "IntroNAR1" }));
        }

        [Test]
        public void Suggest_NumbersBeforeTheNearestKeyBelowWhenThereIsNoneAbove()
        {
            Assert.That(SuggestedKeys("Intro", Line("A"), Voice("IntroGUIDE5"), Line("B")), Is.EqualTo(new[] { "IntroGUIDE4" }));
        }

        [Test]
        public void Suggest_AboveTheSpeakersFirstKey_TakesTheNextNumberAfterTheHighest()
        {
            Assert.That(SuggestedKeys("Intro", Line("A"), Voice("IntroGUIDE1"), Line("B"), Voice("IntroGUIDE2"), Line("C")),
                Is.EqualTo(new[] { "IntroGUIDE3" }));
        }

        [Test]
        public void RelinkMovedLines_LeavesAKeyThatAVoiceCommandPlaysForReview()
        {
            _library.AutoVoicing = true;
            AddEntry("Intro.1", "Hello.");
            VoiceOverScan scan = new VoiceOverScan(new[]
            {
                Source("Intro", Line("New."), Line("Newer."), Line("Hello.")),
                Source("Recap", Voice("Intro.1"), Line("Hello.")),
            }, _library, _cast);
            scan.RunToCompletion();

            VoiceRelinkPlan plan = VoiceLibraryEdits.PlanRelinkMovedLines(scan);

            Assert.That(plan.Moves, Is.Empty);
            Assert.That(plan.EntriesToReview.Select(entry => entry.Key), Is.EqualTo(new[] { "Intro.1" }));
        }

        [Test]
        public void Suggest_AddsALetterBetweenTakenNumbers()
        {
            Assert.That(SuggestedKeys("Intro", Voice("IntroGUIDE11"), Line("A"), Line("B"), Line("C"), Voice("IntroGUIDE12"), Line("D")),
                Is.EqualTo(new[] { "IntroGUIDE11a", "IntroGUIDE11b" }));
        }

        [Test]
        public void Suggest_SkipsKeysTakenByALibraryEntryOrAClipName()
        {
            _folder = new TemporaryVoiceFolder();
            _library.VoiceFolder = _folder.FolderPath;
            _folder.AddClip("Delivered/IntroGUIDE2.wav");
            AddEntry("IntroGUIDE1", null);

            Assert.That(SuggestedKeys("Intro", Line("A")), Is.EqualTo(new[] { "IntroGUIDE3" }));
        }

        [Test]
        public void Suggest_GivesNoKeyForAScenarioIdWithASpace()
        {
            VoiceKeyPlan plan = ScenarioVoiceKeyWriter.Plan(VoiceKeyAction.AddVoiceKeys, "Basic Dialogue", new CommandBase[] { Line("A") }, Facts(),
                new HashSet<string>());

            Assert.That(plan.Insertions, Is.Empty);
            Assert.That(plan.LinesWithoutSuggestion.Count, Is.EqualTo(1));
        }

        [Test]
        public void AddVoiceKeys_OnATextScenario_InsertsLinesAndLeavesEveryOtherLineUnchanged()
        {
            const string Source = "@char GUIDE\r\nGUIDE: One.\r\n    GUIDE: Two.\r\nNAR: ...\r\n";

            string written = WriteKeys(VoiceKeyAction.AddVoiceKeys, "Intro", Source);

            Assert.That(written, Is.EqualTo("@char GUIDE\r\n@voice IntroGUIDE1\r\nGUIDE: One.\r\n    @voice IntroGUIDE2\r\n    GUIDE: Two.\r\nNAR: ...\r\n"));
        }

        [Test]
        public void AddVoiceKeys_WithAutovoicingOn_FreezesAutovoicedLinesWithClipsAndTheyKeepTheirClips()
        {
            _library.AutoVoicing = true;
            AudioClip clip = AddEntry("Intro.2", "One.");
            const string Source = "@char GUIDE\nGUIDE: One.\nGUIDE: Two.\n";

            string written = WriteKeys(VoiceKeyAction.AddVoiceKeys, "Intro", Source);

            Assert.That(written, Is.EqualTo("@char GUIDE\n@voice Intro.2\nGUIDE: One.\n@voice IntroGUIDE1\nGUIDE: Two.\n"));
            ScenarioVoiceLine first = Resolve("Intro", written).Lines[0];
            Assert.That(first.Voicing, Is.EqualTo(ScenarioVoicing.Command));
            Assert.That(first.Entry.Clip, Is.SameAs(clip));
        }

        [Test]
        public void FreezeAutovoiceKeys_WritesTheCurrentKeysAndResolvingAgainGivesTheSameClips()
        {
            _library.AutoVoicing = true;
            AddEntry("Intro.2", "One.");
            AddEntry("Intro.4", "Three.");
            const string Source = "@char GUIDE\nGUIDE: One.\nGUIDE: Two.\nGUIDE: Three.\n";
            List<string> keysBefore = Resolve("Intro", Source).Lines.Where(line => line.HasClip == true).Select(line => line.Key).ToList();

            string written = WriteKeys(VoiceKeyAction.FreezeAutovoiceKeys, "Intro", Source);

            Assert.That(written, Is.EqualTo("@char GUIDE\n@voice Intro.2\nGUIDE: One.\nGUIDE: Two.\n@voice Intro.4\nGUIDE: Three.\n"));
            List<ScenarioVoiceLine> frozen = Resolve("Intro", written).Lines.Where(line => line.Voicing == ScenarioVoicing.Command).ToList();
            Assert.That(frozen.Select(line => line.Key), Is.EqualTo(keysBefore));
            Assert.That(frozen.Select(line => line.Text), Is.EqualTo(new[] { "One.", "Three." }));
            Assert.That(_library.Entries.Select(entry => entry.LinkedText), Is.EqualTo(new[] { "One.", "Three." }));
        }

        [Test]
        public void FreezeAutovoiceKeys_WarnsAboutAnUnfrozenLineThatMovesOntoAnotherClipsKey()
        {
            _library.AutoVoicing = true;
            AddEntry("Intro.2", "One.");
            AddEntry("Intro.4", "Three.");
            IReadOnlyList<CommandBase> commands = ScenarioTextParser.ParseDocument("@char GUIDE\nGUIDE: One.\nGUIDE: Two.\nGUIDE: Three.\n", "Intro").Commands;

            VoiceKeyPlan plan = ScenarioVoiceKeyWriter.Plan(VoiceKeyAction.FreezeAutovoiceKeys, "Intro", commands, Facts(), new HashSet<string>());

            Assert.That(plan.LinesMovedOntoAnotherClip.Select(line => line.Text), Is.EqualTo(new[] { "Two." }));
            Assert.That(plan.Summary(VoiceKeyAction.FreezeAutovoiceKeys), Does.Contain("line 3"));
        }

        [Test]
        public void FreezeAutovoiceKeys_WithAGameLoader_SkipsKeysThatAreNotValid()
        {
            _library.AutoVoicing = true;
            _library.ClipsLoadedByGame = true;

            VoiceKeyPlan plan = ScenarioVoiceKeyWriter.Plan(VoiceKeyAction.FreezeAutovoiceKeys, "Chapter One", new CommandBase[] { Line("A") }, Facts(),
                new HashSet<string>());

            Assert.That(plan.Insertions, Is.Empty);
            Assert.That(plan.LinesWithoutSuggestion.Count, Is.EqualTo(1));
        }

        [Test]
        public void LinkAllExactMatches_DoesNothingOnAStaleScan()
        {
            _library.AutoVoicing = true;
            _folder = new TemporaryVoiceFolder();
            _library.VoiceFolder = _folder.FolderPath;
            _folder.AddClip("Intro.1.wav");
            VoiceOverScan scan = Scan(Line("One."));
            _folder.AddClip("Late.wav");

            Assert.That(VoiceLibraryEdits.LinkAllExactMatches(_library, scan), Is.Zero);
            Assert.That(_library.Entries, Is.Empty);
        }

        [Test]
        public void AddVoiceKeys_RefusesATextScenarioWithUnsavedEditorChanges()
        {
            _folder = new TemporaryVoiceFolder();
            string path = _folder.FolderPath + "/Intro.scn";
            File.WriteAllText(path, "GUIDE: One.\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            ScenarioTextEditBuffer buffer = Track(ScriptableObject.CreateInstance<ScenarioTextEditBuffer>());
            buffer.Load(AssetDatabase.AssetPathToGUID(path), path, "Intro", "GUIDE: One.\n");
            buffer.ApplyText("GUIDE: One, edited.\n");

            bool written = ScenarioVoiceKeyWriter.TryWriteSavedTextScenario(path, VoiceKeyAction.AddVoiceKeys, Facts(), new HashSet<string>(), null,
                out string message);

            Assert.That(written, Is.False);
            Assert.That(message, Does.Contain("unsaved changes"));
            Assert.That(File.ReadAllText(path), Is.EqualTo("GUIDE: One.\n"));
        }

        [Test]
        public void AddVoiceKeys_OnAnAssetScenario_InsertsVoiceCommandsInOneUndoStep()
        {
            SoScenario scenario = Track(ScriptableObject.CreateInstance<SoScenario>());
            scenario.ScenarioId = "Intro";
            scenario.Commands.AddRange(new CommandBase[] { Line("One."), new CommandDelay(), Line("Two.") });

            bool written = ScenarioVoiceKeyWriter.TryWriteAssetScenario(scenario, VoiceKeyAction.AddVoiceKeys, Facts(), new HashSet<string>(), null,
                false, out _);

            Assert.That(written, Is.True);
            Assert.That(scenario.Commands.Select(Describe), Is.EqualTo(new[] { "@voice IntroGUIDE1", "One.", "Delay", "@voice IntroGUIDE2", "Two." }));
            Undo.PerformUndo();
            Assert.That(scenario.Commands.Select(Describe), Is.EqualTo(new[] { "One.", "Delay", "Two." }));
        }

        [Test]
        public void RelinkMovedLines_RelinksALineMovedDownByTwo()
        {
            _library.AutoVoicing = true;
            AudioClip clip = AddEntry("Intro.1", "Hello.");
            VoiceOverScan scan = Scan(Line("New one."), Line("New two."), Line("Hello."));

            VoiceRelinkPlan plan = VoiceLibraryEdits.PlanRelinkMovedLines(scan);
            Assert.That(VoiceLibraryEdits.TryRelinkMovedLines(_library, scan, plan, out string problem), Is.True, problem);

            Assert.That(_library.Entries.Single().Key, Is.EqualTo("Intro.3"));
            Assert.That(_library.Entries.Single().Clip, Is.SameAs(clip));
            Assert.That(scan.Rows.Where(row => row.Kind == VoiceOverRowKind.RelinkReview), Is.Empty);
        }

        [Test]
        public void RelinkMovedLines_LeavesALineWithTwoTextMatchesAndListsItForReview()
        {
            _library.AutoVoicing = true;
            AddEntry("Intro.1", "Hello.");
            VoiceOverScan scan = Scan(Line("New one."), Line("Hello."), Line("Hello."));

            VoiceRelinkPlan plan = VoiceLibraryEdits.PlanRelinkMovedLines(scan);
            VoiceLibraryEdits.TryRelinkMovedLines(_library, scan, plan, out _);

            Assert.That(_library.Entries.Single().Key, Is.EqualTo("Intro.1"));
            VoiceOverRow review = scan.Rows.Single(row => row.Kind == VoiceOverRowKind.RelinkReview);
            Assert.That(review.Tab, Is.EqualTo(VoiceOverTab.MissingClips));
            Assert.That(review.NextStep, Is.EqualTo("Listen and link by hand"));
        }

        [Test]
        public void RelinkMovedLines_IsOneUndoStep()
        {
            _library.AutoVoicing = true;
            AddEntry("Intro.1", "Hello.");
            AddEntry("Intro.2", "Bye.");
            VoiceOverScan scan = Scan(Line("New."), Line("Newer."), Line("Hello."), Line("Bye."));

            VoiceLibraryEdits.TryRelinkMovedLines(_library, scan, VoiceLibraryEdits.PlanRelinkMovedLines(scan), out _);
            Assert.That(_library.Entries.Select(entry => entry.Key), Is.EqualTo(new[] { "Intro.3", "Intro.4" }));
            Undo.PerformUndo();

            Assert.That(_library.Entries.Select(entry => entry.Key), Is.EqualTo(new[] { "Intro.1", "Intro.2" }));
        }

        [Test]
        public void RecordingScript_ListsOnlyLinesThatNeedRecordingSortedWithSuggestedKeys()
        {
            _library.NeverVoicedSpeakers.Add("NAR");
            AddEntry("Recorded", "Recorded.");
            AddEntry("Changed", "Old text.");
            VoiceOverScan scan = new VoiceOverScan(new[]
            {
                Source("Zed", Line("New in Zed.")),
                Source("Intro", Line("Brand new."), Voice("Missing"), Line("No clip yet."), Voice("Changed"), Line("New text."),
                    Voice("Recorded"), Line("Recorded."), Line("Narration.", "NAR"), new CommandVoice { Key = "Rain", Keep = true }),
            }, _library, _cast);
            scan.RunToCompletion();

            string[] rows = VoiceRecordingScript.Build(scan.Rows, false).Split('\n');

            Assert.That(rows, Is.EqualTo(new[]
            {
                "Character,Scenario,Line,Key,Status,Text",
                "\"\",\"Intro\",\"9\",\"Rain\",\"No clip\",\"\"",
                "\"GUIDE\",\"Intro\",\"1\",\"IntroGUIDE1\",\"New line\",\"Brand new.\"",
                "\"GUIDE\",\"Intro\",\"3\",\"Missing\",\"No clip\",\"No clip yet.\"",
                "\"GUIDE\",\"Intro\",\"5\",\"Changed\",\"Text changed\",\"New text.\"",
                "\"GUIDE\",\"Zed\",\"1\",\"ZedGUIDE1\",\"New line\",\"New in Zed.\"",
                string.Empty,
            }));
            Assert.That(VoiceRecordingScript.Build(scan.Rows, true), Does.Not.Contain("No clip"));
        }

        [Test]
        public void RecordingScript_RefusesAPathInsideAssets()
        {
            Assert.That(VoiceRecordingScript.IsInsideAssets("Assets/recording-script.csv"), Is.True);
            Assert.That(VoiceRecordingScript.IsInsideAssets(Path.Combine(Path.GetTempPath(), "recording-script.csv")), Is.False);
        }

        private string[] SuggestedKeys(string scenarioId, params CommandBase[] commands)
        {
            ScenarioVoiceFacts facts = Facts();
            HashSet<string> taken = VoiceKeySuggestions.CollectTakenKeys(new[] { (IReadOnlyList<CommandBase>)commands }, facts);
            VoiceKeyPlan plan = ScenarioVoiceKeyWriter.Plan(VoiceKeyAction.AddVoiceKeys, scenarioId, commands, facts, taken);
            return plan.Insertions.Select(insertion => insertion.Key).ToArray();
        }

        private string WriteKeys(VoiceKeyAction action, string scenarioId, string source)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, scenarioId);
            Assert.That(document.Diagnostics, Is.Empty);
            ScenarioVoiceFacts facts = Facts();
            HashSet<string> taken = VoiceKeySuggestions.CollectTakenKeys(new[] { document.Commands }, facts);
            return ScenarioVoiceKeyWriter.ApplyToText(source, ScenarioVoiceKeyWriter.Plan(action, scenarioId, document.Commands, facts, taken));
        }

        private ScenarioVoiceScenario Resolve(string scenarioId, string source) =>
            ScenarioVoiceLines.Resolve(scenarioId, ScenarioTextParser.ParseDocument(source, scenarioId).Commands, Facts());

        private VoiceOverScan Scan(params CommandBase[] commands)
        {
            VoiceOverScan scan = new VoiceOverScan(new[] { Source("Intro", commands) }, _library, _cast);
            scan.RunToCompletion();
            return scan;
        }

        private static VoiceOverScenarioSource Source(string id, params CommandBase[] commands) =>
            new VoiceOverScenarioSource { ScenarioId = id, AssetPath = "Assets/" + id + ".asset", Commands = commands };

        private ScenarioVoiceFacts Facts() => ScenarioVoiceFacts.Collect(_library, _cast);

        private AudioClip AddEntry(string key, string linkedText)
        {
            AudioClip clip = Track(AudioClip.Create(key, 400, 1, 8000, false));
            _library.Entries.Add(new VoiceClipEntry { Key = key, Clip = clip, LinkedSpeakerId = linkedText == null ? null : "GUIDE", LinkedText = linkedText });
            return clip;
        }

        private static string Describe(CommandBase command) => command switch
        {
            CommandVoice voice => "@voice " + voice.Key,
            CommandTextDialogue dialogue => dialogue.DialogueLine,
            _ => command.ToString(),
        };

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
