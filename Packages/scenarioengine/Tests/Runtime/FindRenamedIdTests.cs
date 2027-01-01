using System;
using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using UnityEngine;

using Is = NUnit.Framework.Is;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace ScenarioEngine.Tests
{
    public sealed class FindRenamedIdTests
    {
        private ScenarioDatabase _database;

        [SetUp]
        public void SetUp() => _database = ScriptableObject.CreateInstance<ScenarioDatabase>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_database);

        [Test]
        public void LogThatOnlyGrew_FollowsOnlyTheRenamesAfterTheSave()
        {
            WriteLog(Rename("First", "Second"), Rename("Second", "Third"), Rename("Back", "Away"), Rename("Away", "Back"));

            Assert.That(Find("First", FirstEntries(0)), Is.EqualTo(("Third", false)));
            Assert.That(Find("Back", FirstEntries(0)), Is.EqualTo(("Back", false)));
            Assert.That(Find("Away", FirstEntries(0)), Is.EqualTo(("Away", true)),
                "Away didn't exist before Back was renamed to it, so an older save's Away was another scenario.");
            Assert.That(Find("Second", FirstEntries(1)), Is.EqualTo(("Third", false)));
            Assert.That(Find("First", FirstEntries(2)), Is.EqualTo(("First", false)));
            Assert.That(Find("Unknown", FirstEntries(0)), Is.EqualTo(("Unknown", false)));
        }

        [Test]
        public void LogThatOnlyGrew_GivesTheResultOfRelease050()
        {
            string[] ids = { "A", "B", "C", "D", "" };
            Random random = new Random(33);
            for (int round = 0; round < 5000; round++)
            {
                RenamedScenario[] log = RandomRenames(random, ids, random.Next(9));
                if (log.Length > 0 && random.Next(10) == 0) log[random.Next(log.Length)] = null;
                WriteLog(log);
                for (int seenCount = 0; seenCount <= log.Length; seenCount++)
                    AssertSameResults(ids, FirstEntries(seenCount), log, seenCount);
            }
        }

        [Test]
        public void UnrelatedBranchRenames_GiveTheSameResultInEveryMergeOrder()
        {
            string[] idsOfA = { "A1", "A2", "A3" };
            string[] idsOfB = { "B1", "B2", "B3" };
            string[] ids = idsOfA.Concat(idsOfB).ToArray();
            Random random = new Random(33);
            for (int round = 0; round < 2000; round++)
            {
                RenamedScenario[] common = RandomRenames(random, ids, random.Next(4));
                RenamedScenario[] branchA = RandomRenames(random, idsOfA, random.Next(1, 4));
                RenamedScenario[] branchB = RandomRenames(random, idsOfB, random.Next(1, 4));
                RenamedScenario[] seenInA = common.Concat(branchA).ToArray();
                RenamedScenario[] seenInB = common.Concat(branchB).ToArray();
                foreach (RenamedScenario[] merged in EveryMergeOrder(branchA, branchB))
                {
                    WriteLog(common.Concat(merged).ToArray());
                    AssertSameResults(ids, seenInA, seenInA.Concat(branchB).ToArray(), seenInA.Length);
                    AssertSameResults(ids, seenInB, seenInB.Concat(branchA).ToArray(), seenInB.Length);
                }
            }
        }

        [Test]
        public void UnseenRenameBeforeTheSeenRenameThatGaveTheId_IsNotFollowed()
        {
            WriteLog(Rename("B", "C"), Rename("A", "B"));

            Assert.That(Find("B", Rename("A", "B")), Is.EqualTo(("B", false)));
        }

        [Test]
        public void UnseenRenameAfterTheSeenRenameThatGaveTheId_IsFollowed()
        {
            WriteLog(Rename("A", "B"), Rename("B", "C"));

            Assert.That(Find("B", Rename("A", "B")), Is.EqualTo(("C", false)));
        }

        [Test]
        public void IdFreedByOneBranchAndTakenByTheOther_KeepsBothScenariosApartWithTheLogFromTheReadme()
        {
            RenamedScenario freed = Rename("Harbor", "OldHarbor");
            RenamedScenario taken = Rename("Port", "Harbor");
            WriteLog(freed, taken);

            Assert.That(Find("Harbor", freed), Is.EqualTo(("Harbor", true)),
                "Harbor was free in this save's database, so a Harbor added there later isn't the scenario that was called Port.");
            Assert.That(Find("OldHarbor", freed), Is.EqualTo(("OldHarbor", false)));
            Assert.That(Find("Port", freed), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Harbor", taken), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Harbor"), Is.EqualTo(("OldHarbor", false)));
            Assert.That(Find("Port"), Is.EqualTo(("Harbor", false)));
        }

        [Test]
        public void SameIdGivenToTwoScenarios_KeepsThemApartWithTheLogFromTheReadme()
        {
            RenamedScenario given = Rename("Pier", "Harbor");
            RenamedScenario kept = Rename("Port", "Harbor");
            WriteLog(given, Rename("Harbor", "Dock"), kept);

            Assert.That(Find("Harbor", given), Is.EqualTo(("Dock", false)));
            Assert.That(Find("Port", given), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Harbor", kept), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Pier", kept), Is.EqualTo(("Dock", false)));
            Assert.That(Find("Pier"), Is.EqualTo(("Dock", false)));
            Assert.That(Find("Port"), Is.EqualTo(("Harbor", false)));
        }

        [Test]
        public void IdGivenAndFreedInOneBranchAndGivenInTheOther_KeepsBothScenariosApartWithTheLogFromTheReadme()
        {
            RenamedScenario given = Rename("Pier", "Harbor");
            RenamedScenario freed = Rename("Harbor", "Dock");
            RenamedScenario kept = Rename("Port", "Harbor");
            WriteLog(given, freed, kept);

            Assert.That(Find("Harbor", given), Is.EqualTo(("Dock", false)));
            Assert.That(Find("Dock", given, freed), Is.EqualTo(("Dock", false)));
            Assert.That(Find("Port", given, freed), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Harbor", kept), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Pier", kept), Is.EqualTo(("Dock", false)));
        }

        [Test]
        public void IdOfACreatedScenarioGivenInTheOtherBranch_KeepsBothScenariosApartWithTheLogFromTheReadme()
        {
            RenamedScenario kept = Rename("Port", "Harbor");
            WriteLog(Rename("Harbor", "Dock"), kept);

            Assert.That(Find("Harbor"), Is.EqualTo(("Dock", false)));
            Assert.That(Find("Harbor", kept), Is.EqualTo(("Harbor", false)));
            Assert.That(Find("Port"), Is.EqualTo(("Harbor", false)));
        }

        [Test]
        public void ScenarioRenamedTwiceInTheOtherBranch_ReachesTheKeptIdWithTheLogFromTheReadme()
        {
            RenamedScenario first = Rename("Intro", "Prologue");
            RenamedScenario second = Rename("Prologue", "Start");
            RenamedScenario kept = Rename("Intro", "Opening");
            WriteLog(first, second, Rename("Start", "Intro"), kept);

            Assert.That(Find("Prologue", first), Is.EqualTo(("Opening", false)));
            Assert.That(Find("Start", first, second), Is.EqualTo(("Opening", false)));
            Assert.That(Find("Opening", kept), Is.EqualTo(("Opening", false)));
            Assert.That(Find("Intro"), Is.EqualTo(("Opening", false)));
        }

        [Test]
        public void MissingListOfSeenRenames_IsRefused()
        {
            Assert.Throws<ArgumentNullException>(() =>
                _database.FindRenamedId("A", (IReadOnlyList<RenamedScenario>)null, out _));
        }

        private void AssertSameResults(string[] ids, RenamedScenario[] seen, RenamedScenario[] logOfRelease050, int seenCount)
        {
            foreach (string id in ids)
            {
                string expected = FindRenamedIdInRelease050(logOfRelease050, id, seenCount, out bool expectedTaken);
                (string Id, bool Taken) found = Find(id, seen);
                if (found != (expected, expectedTaken))
                    Assert.Fail($"'{id}' gives {found} instead of {(expected, expectedTaken)}. Log: {Describe(_database.RenamedScenarios)}. Seen: {Describe(seen)}.");
            }
        }

        private (string Id, bool Taken) Find(string savedId, params RenamedScenario[] seen)
        {
            string id = _database.FindRenamedId(savedId, seen, out bool taken);
            return (id, taken);
        }

        private RenamedScenario[] FirstEntries(int count) => _database.RenamedScenarios.Take(count).ToArray();

        private void WriteLog(params RenamedScenario[] renames)
        {
            List<RenamedScenario> log = (List<RenamedScenario>)_database.RenamedScenarios;
            log.Clear();
            log.AddRange(renames);
        }

        private static RenamedScenario Rename(string oldId, string newId) => new RenamedScenario { OldId = oldId, NewId = newId };

        private static RenamedScenario[] RandomRenames(Random random, string[] ids, int count) =>
            Enumerable.Range(0, count).Select(_ => Rename(ids[random.Next(ids.Length)], ids[random.Next(ids.Length)])).ToArray();

        private static IEnumerable<RenamedScenario[]> EveryMergeOrder(RenamedScenario[] branchA, RenamedScenario[] branchB)
        {
            int length = branchA.Length + branchB.Length;
            for (int positionsOfA = 0; positionsOfA < 1 << length; positionsOfA++)
            {
                Queue<RenamedScenario> nextOfA = new Queue<RenamedScenario>(branchA);
                Queue<RenamedScenario> nextOfB = new Queue<RenamedScenario>(branchB);
                List<RenamedScenario> merged = new List<RenamedScenario>();
                for (int position = 0; position < length; position++)
                {
                    Queue<RenamedScenario> next = (positionsOfA & 1 << position) != 0 ? nextOfA : nextOfB;
                    if (next.Count > 0) merged.Add(next.Dequeue());
                }

                if (merged.Count == length) yield return merged.ToArray();
            }
        }

        private static string Describe(IEnumerable<RenamedScenario> renames) =>
            string.Join(", ", renames.Select(rename => rename == null ? "null" : $"{rename.OldId}>{rename.NewId}"));

        private static string FindRenamedIdInRelease050(IReadOnlyList<RenamedScenario> log, string savedId, int renamesSeenBySave,
            out bool idTakenByLaterRename)
        {
            idTakenByLaterRename = false;
            string id = savedId;
            if (string.IsNullOrEmpty(id)) return id;
            for (int index = Math.Max(0, renamesSeenBySave); index < log.Count; index++)
            {
                RenamedScenario rename = log[index];
                if (rename == null) continue;
                if (string.Equals(rename.NewId, id, StringComparison.Ordinal))
                {
                    idTakenByLaterRename = true;
                    return savedId;
                }

                if (string.Equals(rename.OldId, id, StringComparison.Ordinal)) id = rename.NewId;
            }

            return id;
        }
    }
}
