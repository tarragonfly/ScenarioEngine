using System.Linq;
using System.Text.RegularExpressions;

using NUnit.Framework;

using UnityEngine;
using UnityEngine.TestTools;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class VoiceLibraryFolderTests
    {
        private TemporaryVoiceFolder _folder;
        private VoiceLibrary _library;

        [SetUp]
        public void SetUp()
        {
            _folder = new TemporaryVoiceFolder();
            _library = ScriptableObject.CreateInstance<VoiceLibrary>();
            _library.VoiceFolder = _folder.FolderPath;
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_library);
            _folder.Dispose();
        }

        [Test]
        public void RebuildFromFolder_KeysNestedClipsByFileName()
        {
            _folder.AddClip("Chapter 1/Guide/BasicDialogue.12.wav");
            _folder.AddClip("IntroGUIDE3.wav");

            VoiceLibraryFolder.RebuildFromFolder(_library);

            Assert.That(_library.Entries.Select(entry => entry.Key), Is.EquivalentTo(new[] { "BasicDialogue.12", "IntroGUIDE3" }));
            Assert.That(_library.TryFind("basicdialogue.12", out VoiceClipEntry found), Is.True);
            Assert.That(found.Clip.name, Is.EqualTo("BasicDialogue.12"));
        }

        [Test]
        public void RebuildFromFolder_LeavesOutAnInvalidFileNameAndWarnsOnce()
        {
            _folder.AddClip("Has space.wav");
            _folder.AddClip("Valid.wav");
            LogAssert.Expect(LogType.Warning, new Regex("1 clips were left out"));

            VoiceLibraryFolder.RebuildFromFolder(_library);

            Assert.That(_library.Entries.Select(entry => entry.Key), Is.EqualTo(new[] { "Valid" }));
        }

        [Test]
        public void RebuildFromFolder_KeepsBothClipsThatShareAFileName()
        {
            _folder.AddClip("A/Line.wav");
            _folder.AddClip("B/line.wav");
            LogAssert.Expect(LogType.Warning, new Regex("2 clips share a file name"));

            VoiceLibraryFolder.RebuildFromFolder(_library);

            Assert.That(_library.Entries.Count, Is.EqualTo(2));
        }

        [Test]
        public void RebuildFromFolder_KeepsTheKeyOfARelinkedClip()
        {
            AudioClip clip = _folder.AddClip("Root.1.wav");
            _library.Entries.Add(new VoiceClipEntry { Key = "Root.2", Clip = clip, LinkedSpeakerId = "GUIDE", LinkedText = "Moved line." });

            VoiceLibraryFolder.RebuildFromFolder(_library);

            VoiceClipEntry entry = _library.Entries.Single();
            Assert.That(entry.Key, Is.EqualTo("Root.2"));
            Assert.That(entry.LinkedText, Is.EqualTo("Moved line."));
        }

        [Test]
        public void RebuildFromFolder_KeepsEveryKeyThatSharesAClip()
        {
            AudioClip clip = _folder.AddClip("Greeting.wav");
            _library.Entries.Add(new VoiceClipEntry { Key = "Greeting", Clip = clip, LinkedText = "Hello." });
            _library.Entries.Add(new VoiceClipEntry { Key = "IntroGUIDE3", Clip = clip, LinkedText = "Hello." });
            _folder.AddClip("New.wav");

            VoiceLibraryFolder.RebuildFromFolder(_library);

            Assert.That(_library.Entries.Select(entry => entry.Key), Is.EquivalentTo(new[] { "Greeting", "IntroGUIDE3", "New" }));
        }

        [Test]
        public void RebuildFromFolder_KeepsTheLinkedTextOfAnUnchangedEntry()
        {
            AudioClip clip = _folder.AddClip("IntroGUIDE3.wav");
            _library.Entries.Add(new VoiceClipEntry { Key = "IntroGUIDE3", Clip = clip, LinkedSpeakerId = "GUIDE", LinkedText = "Hello." });
            _folder.AddClip("IntroGUIDE4.wav");

            VoiceLibraryRebuild rebuild = VoiceLibraryFolder.RebuildFromFolder(_library);

            VoiceClipEntry kept = _library.Entries.Single(entry => entry.Key == "IntroGUIDE3");
            Assert.That(kept.LinkedSpeakerId, Is.EqualTo("GUIDE"));
            Assert.That(kept.LinkedText, Is.EqualTo("Hello."));
            Assert.That(rebuild.AddedCount, Is.EqualTo(1));
            Assert.That(rebuild.RemovedCount, Is.Zero);
        }
    }
}
