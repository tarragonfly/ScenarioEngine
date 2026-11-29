using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;

using UnityEngine;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class VoiceOverScanTests
    {
        private readonly List<Object> _created = new List<Object>();
        private TemporaryVoiceFolder _folder;
        private VoiceLibrary _library;
        private CharacterCast _cast;
        private List<VoiceOverScenarioSource> _scenarios;
        private readonly List<string> _scenarioAssetPaths = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _folder = new TemporaryVoiceFolder();
            _scenarioAssetPaths.Clear();
            _scenarioAssetPaths.Add("Assets/Intro.asset");
            _library = Track(ScriptableObject.CreateInstance<VoiceLibrary>());
            _library.VoiceFolder = _folder.FolderPath;
            _library.AutoVoicing = true;
            _cast = Track(TestCharacterCasts.With(new CharacterRecord("GUIDE", "Guide"), new CharacterRecord("NAR", "Narrator")));
            Link("Intro.2", _folder.AddClip("Linked/Intro.2.wav"), "GUIDE", "Hello there.");
            Link("Intro.4", _folder.AddClip("Linked/Intro.4.wav"), null, null);
            Link("Unused", _folder.AddClip("Linked/Unused.wav"), null, null);
            _folder.AddClip("Chapter/Guide/Intro.3.wav");
            _folder.AddClip("Bad name.wav");
            _scenarios = new List<VoiceOverScenarioSource>
            {
                new VoiceOverScenarioSource
                {
                    ScenarioId = "Intro",
                    AssetPath = "Assets/Intro.asset",
                    Commands = new List<CommandBase>
                    {
                        Line("Start."), Line("Hello, friend."), Line("Third."), new CommandDelay(), Line("Narration.", "NAR"),
                        new CommandVoice { Key = "Twice" }, Line("Twice."),
                    },
                },
            };
        }

        [TearDown]
        public void TearDown()
        {
            _folder.Dispose();
            for (int index = _created.Count - 1; index >= 0; index--)
                if (_created[index] != null) Object.DestroyImmediate(_created[index]);
            _created.Clear();
        }

        [Test]
        public void Scan_ListsMissingLinesAndTheLineWhoseTextChanged()
        {
            VoiceOverScan scan = CompletedScan();

            List<VoiceOverRow> missing = scan.Rows.Where(row => row.Tab == VoiceOverTab.MissingClips).ToList();
            Assert.That(missing.Select(row => $"{row.Kind} {row.Key}"), Is.EquivalentTo(new[]
            {
                "LineWithoutClip Intro.1", "TextChanged Intro.2", "LineWithoutClip Intro.3", "LineWithoutClip Intro.5", "LineWithoutClip Twice",
            }));
            VoiceOverRow changed = missing.Single(row => row.Kind == VoiceOverRowKind.TextChanged);
            Assert.That(changed.Title, Is.EqualTo("Recorded for different text"));
            Assert.That(changed.LinkedText, Is.EqualTo("Hello there."));
            Assert.That(missing.Single(row => row.Key == "Intro.1").NextStep, Is.EqualTo("Deliver Intro.1.wav or link a clip"));
        }

        [Test]
        public void Scan_ListsNewClipsWithTheirMatchingLineAndInvalidNames()
        {
            VoiceOverScan scan = CompletedScan();

            List<VoiceOverRow> newClips = scan.Rows.Where(row => row.Tab == VoiceOverTab.NewClips).ToList();
            VoiceOverRow matching = newClips.Single(row => row.Key == "Intro.3");
            Assert.That(matching.ClipPath, Does.EndWith("Chapter/Guide/Intro.3.wav"));
            Assert.That(matching.MatchingLine.Text, Is.EqualTo("Third."));
            Assert.That(matching.Step, Is.EqualTo(2));
            VoiceOverRow invalid = newClips.Single(row => row.Key == "Bad name");
            Assert.That(invalid.HasInvalidFileName, Is.True);
            Assert.That(invalid.NextStep, Is.EqualTo("Rename to a valid key"));
        }

        [Test]
        public void Scan_ListsUnusedEntriesIncludingAnAutovoiceKeyOnANonDialogueLine()
        {
            VoiceOverScan scan = CompletedScan();

            List<VoiceOverRow> unused = scan.Rows.Where(row => row.Tab == VoiceOverTab.UnusedClips).ToList();
            Assert.That(unused.Select(row => row.Key), Is.EquivalentTo(new[] { "Intro.4", "Unused" }));
            Assert.That(unused.Single(row => row.Key == "Intro.4").NextStep, Does.StartWith("Line 4 of Intro isn't a dialogue line"));
        }

        [Test]
        public void Scan_CountsCoveragePerScenarioAndSpeaker()
        {
            Link("Intro.1", _folder.AddClip("Linked/Intro.1.wav"), "GUIDE", "Start.");
            VoiceOverScan scan = CompletedScan();

            List<VoiceOverRow> coverage = scan.Rows.Where(row => row.Kind is VoiceOverRowKind.ScenarioCoverage or VoiceOverRowKind.SpeakerCoverage).ToList();
            Assert.That(coverage.Select(row => $"{row.Speaker ?? "all"} {row.LinesWithClip}/{row.LinesNeedingVoice}"),
                Is.EqualTo(new[] { "all 1/5", "GUIDE 1/4", "NAR 0/1" }));
            Assert.That(scan.TotalLinesWithClip, Is.EqualTo(1));
            Assert.That(scan.TotalLinesNeedingVoice, Is.EqualTo(5));
        }

        [Test]
        public void LinkClip_FillsTheLinkedSpeakerAndText()
        {
            AudioClip clip = _folder.AddClip("Delivered/Start.wav");

            VoiceLibraryEdits.LinkClip(_library, "Intro.1", clip, "GUIDE", "Start.");

            Assert.That(_library.TryFind("Intro.1", out VoiceClipEntry entry), Is.True);
            Assert.That(entry.Clip, Is.SameAs(clip));
            Assert.That(entry.LinkedSpeakerId, Is.EqualTo("GUIDE"));
            Assert.That(entry.LinkedText, Is.EqualTo("Start."));
        }

        [Test]
        public void LinkAllExactMatches_LinksOnlyUniqueNameMatchesInOneUndoStep()
        {
            _folder.AddClip("A/Twice.wav");
            _folder.AddClip("B/Twice.wav");
            int entriesBefore = _library.Entries.Count;
            VoiceOverScan scan = CompletedScan();

            int linked = VoiceLibraryEdits.LinkAllExactMatches(_library, scan);

            Assert.That(linked, Is.EqualTo(1));
            Assert.That(_library.TryFind("Intro.3", out VoiceClipEntry entry), Is.True);
            Assert.That(entry.LinkedText, Is.EqualTo("Third."));
            Assert.That(_library.TryFind("Twice", out _), Is.False);
            Undo.PerformUndo();
            Assert.That(_library.Entries.Count, Is.EqualTo(entriesBefore));
            Assert.That(_library.TryFind("Intro.3", out _), Is.False);
        }

        [Test]
        public void RemoveEntry_IsRefusedWhileTheScanIsStale()
        {
            VoiceOverScan scan = CompletedScan();
            _folder.AddClip("Late/Delivered.wav");

            Assert.That(VoiceLibraryEdits.TryRemoveEntry(_library, scan, "Unused", out string problem), Is.False);
            Assert.That(problem, Does.Contain("Rescan"));
            Assert.That(_library.TryFind("Unused", out _), Is.True);
            VoiceOverScan fresh = CompletedScan();
            Assert.That(VoiceLibraryEdits.TryRemoveEntry(_library, fresh, "Unused", out _), Is.True);
            Assert.That(_library.TryFind("Unused", out _), Is.False);
        }

        [Test]
        public void RemoveEntry_IsRefusedAfterAScenarioIsAdded()
        {
            VoiceOverScan scan = CompletedScan();
            _scenarioAssetPaths.Add(_folder.FolderPath + "/Added.scn");

            Assert.That(scan.IsStale(), Is.True);
            Assert.That(VoiceLibraryEdits.TryRemoveEntry(_library, scan, "Unused", out _), Is.False);
        }

        [Test]
        public void Scan_IsStaleWhenTheDatabaseGetsAnotherLibraryOrTheLibraryChanges()
        {
            VoiceLibrary current = _library;
            VoiceOverScan scan = new VoiceOverScan(_scenarios, _library, _cast, () => _scenarioAssetPaths, () => current);
            scan.RunToCompletion();
            Assert.That(scan.IsStale(), Is.False);

            _library.Entries.Add(new VoiceClipEntry { Key = "AddedElsewhere" });
            Assert.That(scan.IsStale(), Is.True);
            scan.RefreshRows();
            Assert.That(scan.IsStale(), Is.False);

            current = Track(ScriptableObject.CreateInstance<VoiceLibrary>());
            Assert.That(scan.IsStale(), Is.True);
        }

        [Test]
        public void PreviewWithoutAnEnabledListener_GetsOne()
        {
            List<AudioListener> enabled = Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude)
                .Where(listener => listener.enabled).ToList();
            GameObject previewObject = Track(new GameObject("Preview"));
            ScenarioRunner runner = previewObject.AddComponent<ScenarioRunner>();
            ScenarioVoicePlayer player = previewObject.AddComponent<ScenarioVoicePlayer>();
            using (SerializedObject serialized = new SerializedObject(player))
            {
                serialized.FindProperty("_runner").objectReferenceValue = runner;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }

            try
            {
                foreach (AudioListener listener in enabled) listener.enabled = false;

                ScenarioPreviewSceneGenerator.AddAudioListenerIfNoneIsEnabled(previewObject, runner);
                ScenarioPreviewSceneGenerator.AddAudioListenerIfNoneIsEnabled(previewObject, runner);
            }
            finally
            {
                foreach (AudioListener listener in enabled) listener.enabled = true;
            }

            Assert.That(previewObject.GetComponents<AudioListener>().Length, Is.EqualTo(1));
        }

        [Test]
        public void RemoveEntry_IsRefusedWhenTheScenarioListIsIncomplete()
        {
            VoiceOverScan scan = new VoiceOverScan(_scenarios, _library, _cast, () => _scenarioAssetPaths, null, false);
            scan.RunToCompletion();

            Assert.That(VoiceLibraryEdits.TryRemoveEntry(_library, scan, "Unused", out string problem), Is.False);
            Assert.That(problem, Does.Contain("scenario list is incomplete"));
        }

        [Test]
        public void ScenarioThatFailsToParse_MakesTheScenarioListIncomplete()
        {
            ScenarioProjectIndexEntry parsed = new ScenarioProjectIndexEntry { ScenarioId = "Good", SourceKind = ScenarioSourceKind.TextScenario };
            ScenarioProjectIndexEntry broken = new ScenarioProjectIndexEntry { ScenarioId = "Broken", SourceKind = ScenarioSourceKind.TextScenario };
            broken.AnalysisDiagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, "SCN-PARSE", "Unknown command."));

            Assert.That(VoiceOverScan.HasEveryScenarioParsed(true, new[] { parsed }), Is.True);
            Assert.That(VoiceOverScan.HasEveryScenarioParsed(true, new[] { parsed, broken }), Is.False);
            Assert.That(VoiceOverScan.HasEveryScenarioParsed(false, new[] { parsed }), Is.False);
        }

        private VoiceOverScan CompletedScan()
        {
            VoiceOverScan scan = new VoiceOverScan(_scenarios, _library, _cast, () => _scenarioAssetPaths);
            scan.RunToCompletion();
            return scan;
        }

        private void Link(string key, AudioClip clip, string speaker, string text)
        {
            _library.Entries.Add(new VoiceClipEntry { Key = key, Clip = clip, LinkedSpeakerId = speaker, LinkedText = text });
        }

        private static CommandTextDialogue Line(string text, string speaker = "GUIDE") =>
            new CommandTextDialogue { SpeakerId = speaker, DialogueLine = text };

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}
