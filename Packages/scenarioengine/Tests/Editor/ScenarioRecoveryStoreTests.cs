using System;
using System.Collections.Generic;
using System.IO;

using NUnit.Framework;

using UnityEngine.TestTools;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioRecoveryStoreTests
    {
        private string _root;
        private ScenarioRecoveryStore _store;

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ScenarioRecoveryStoreTests", Guid.NewGuid().ToString("N"));
            _store = new ScenarioRecoveryStore(_root);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void LoadAll_ReturnsNewestFirst()
        {
            _store.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "old",
                CurrentText = "old",
                TimestampUtc = "2026-09-22T09:00:00.0000000Z",
            });
            _store.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "new",
                CurrentText = "new",
                TimestampUtc = "2026-09-22T11:00:00.0000000Z",
            });

            List<ScenarioRecoverySnapshot> snapshots = _store.LoadAll();

            Assert.That(snapshots, Has.Count.EqualTo(2));
            Assert.That(snapshots[0].AssetGuid, Is.EqualTo("new"));
            Assert.That(snapshots[1].AssetGuid, Is.EqualTo("old"));
        }

        [Test]
        public void Snapshots_SurviveReloadFromDiskLikeACrashRecovery()
        {
            _store.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-1",
                LastPath = "Assets/a.scn",
                BaselineHash = "baseline-hash",
                CurrentText = "NAR: crash copy",
                ScenarioId = "A",
                TimestampUtc = "2026-09-22T10:00:00.0000000Z",
            });

            var reopened = new ScenarioRecoveryStore(_root);
            ScenarioRecoverySnapshot restored = reopened.Load("guid-1");

            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.LastPath, Is.EqualTo("Assets/a.scn"));
            Assert.That(restored.BaselineHash, Is.EqualTo("baseline-hash"));
            Assert.That(restored.CurrentText, Is.EqualTo("NAR: crash copy"));
            Assert.That(restored.ScenarioId, Is.EqualTo("A"));
            Assert.That(restored.TimestampUtc, Is.EqualTo("2026-09-22T10:00:00.0000000Z"));
        }

        [Test]
        public void Save_OverwritesExistingSnapshotWithoutTruncatingIt()
        {
            _store.Save(new ScenarioRecoverySnapshot { AssetGuid = "guid-1", CurrentText = "NAR: first" });
            _store.Save(new ScenarioRecoverySnapshot { AssetGuid = "guid-1", CurrentText = "NAR: second" });

            ScenarioRecoverySnapshot snapshot = _store.Load("guid-1");
            Assert.That(snapshot.CurrentText, Is.EqualTo("NAR: second"));
            Assert.That(_store.LoadAll(), Has.Count.EqualTo(1));
        }

        [Test]
        public void LoadAll_IgnoresTemporarySnapshotFiles()
        {
            _store.Save(new ScenarioRecoverySnapshot { AssetGuid = "guid-1", CurrentText = "NAR: real" });
            File.WriteAllText(Path.Combine(_root, "guid-2.json" + ScenarioRecoveryStore.TempSuffix),
                "{\"AssetGuid\":\"guid-2\",\"CurrentText\":\"partial\"}");

            List<ScenarioRecoverySnapshot> snapshots = _store.LoadAll();

            Assert.That(snapshots, Has.Count.EqualTo(1));
            Assert.That(snapshots[0].AssetGuid, Is.EqualTo("guid-1"));
        }

        [Test]
        public void LoadAll_SkipsUnreadableSnapshotsAndKeepsValidOnes()
        {
            _store.Save(new ScenarioRecoverySnapshot { AssetGuid = "guid-1", CurrentText = "NAR: real" });
            // Corrupt and empty snapshots log an error while being skipped; ignore those here.
            LogAssert.ignoreFailingMessages = true;
            File.WriteAllText(Path.Combine(_root, "broken.json"), "{ not valid json");
            File.WriteAllText(Path.Combine(_root, "empty.json"), string.Empty);

            List<ScenarioRecoverySnapshot> snapshots = _store.LoadAll();

            Assert.That(snapshots, Has.Count.EqualTo(1));
            Assert.That(snapshots[0].AssetGuid, Is.EqualTo("guid-1"));
        }

        [Test]
        public void Snapshots_WithSameScenarioIdAndDifferentGuids_StayDistinct()
        {
            _store.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-old",
                ScenarioId = "Intro",
                CurrentText = "NAR: original asset",
            });
            _store.Save(new ScenarioRecoverySnapshot
            {
                AssetGuid = "guid-new",
                ScenarioId = "Intro",
                CurrentText = "NAR: replacement asset",
            });

            Assert.That(_store.Load("guid-old").CurrentText, Is.EqualTo("NAR: original asset"));
            Assert.That(_store.Load("guid-new").CurrentText, Is.EqualTo("NAR: replacement asset"));

            _store.Remove("guid-old");
            Assert.That(_store.Load("guid-old"), Is.Null);
            Assert.That(_store.Load("guid-new"), Is.Not.Null,
                "Removing one GUID must never affect a snapshot that only shares its scenario ID.");
        }
    }
}