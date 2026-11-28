using System.Collections.Generic;

using NUnit.Framework;

using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioSearchTests
    {
        private static readonly Dictionary<string, string> DisplayNames =
            new Dictionary<string, string> { { "NAR", "Narrator" } };

        private ScenarioProjectIndex _index;
        private readonly List<Object> _created = new List<Object>();
        private ScenarioTextEditBuffer _buffer;

        [SetUp]
        public void SetUp()
        {
            _index = new ScenarioProjectIndex();
            _buffer = null;
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _created.Count - 1; i >= 0; i--)
            {
                if (_created[i] != null)
                {
                    Object.DestroyImmediate(_created[i]);
                }
            }

            _created.Clear();
        }

        [Test]
        public void Search_FindsScenarioIdAndAssetPath()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn", "NAR: nothing here");

            List<ScenarioSearchResult> byId = ScenarioSearch.Search("Intro", _index, null, DisplayNames);
            List<ScenarioSearchResult> byPath = ScenarioSearch.Search("Scenarios/Intro", _index, null, DisplayNames);

            Assert.That(byId, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.ScenarioId && r.ScenarioId == "Intro"));
            Assert.That(byPath, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.AssetPath));
        }

        [Test]
        public void Search_FindsDialogueProse()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn",
                "NAR: The dragon wakes at midnight\nNAR: Another line");

            List<ScenarioSearchResult> results = ScenarioSearch.Search("dragon wakes", _index, null, DisplayNames);

            Assert.That(results, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.Dialogue && r.Line == 1));
        }

        [Test]
        public void Search_FindsCommandKeywordAndValue()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn",
                "@set hero_mad='yes'");

            List<ScenarioSearchResult> byKeyword = ScenarioSearch.Search("set", _index, null, DisplayNames);
            List<ScenarioSearchResult> byValue = ScenarioSearch.Search("yes", _index, null, DisplayNames);

            Assert.That(byKeyword, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.CommandKeyword && r.Excerpt == "set"),
                "The command keyword is a distinct hit from its type name and asset path.");
            Assert.That(byValue, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.CommandValue));
        }

        [Test]
        public void Search_FindsReferencedTargetIds()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn",
                "@goto scenario:\"Harbor\"\n@choice id:c1 label:\"Wait\" target:Inn");

            List<ScenarioSearchResult> gotoTarget = ScenarioSearch.Search("Harbor", _index, null, DisplayNames);
            List<ScenarioSearchResult> choiceTarget = ScenarioSearch.Search("Inn", _index, null, DisplayNames);

            Assert.That(gotoTarget, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.TargetId));
            Assert.That(choiceTarget, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.TargetId));
        }

        [Test]
        public void Search_FindsConditionKeysAsTheParserReadsThem()
        {
            const string source = "@branch condition:\"Gold:GreaterThan:10; Odd\\Key:IsTrue\" true:Rich";
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn", source);
            List<string> parsedKeys = ((CommandBranchBase)ScenarioTextParser.ParseDocument(source, "Intro").Commands[0])
                .Condition.Conditions.ConvertAll(condition => condition.VariableKey);

            foreach (string key in parsedKeys)
                Assert.That(ScenarioSearch.Search(key, _index, null, DisplayNames),
                    Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                        r.MatchKind == ScenarioSearchMatchKind.ConditionKey && r.Excerpt == key), key);
            Assert.That(parsedKeys, Is.EqualTo(new[] { "Gold", "Odd\\Key" }));
        }

        [Test]
        public void Search_FindsAssetCommandFields()
        {
            SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
            _created.Add(scenario);
            scenario.ScenarioId = "Camp";
            scenario.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "We rest here." });
            scenario.Commands.Add(new CommandSetVariable
            {
                Assignments = { new VariableAssignment { VariableKey = "rested", ValueKind = VariableValueKind.Int, Value = "1" } },
            });
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
            {
                ScenarioId = "Camp",
                AssetPath = "Assets/SoScenarios/Camp.asset",
                SourceKind = ScenarioSourceKind.SoScenario,
                Asset = scenario,
            };
            entry.Commands.AddRange(scenario.Commands);
            _index.Entries.Add(entry);

            List<ScenarioSearchResult> prose = ScenarioSearch.Search("We rest here", _index, null, DisplayNames);
            List<ScenarioSearchResult> key = ScenarioSearch.Search("rested", _index, null, DisplayNames);

            Assert.That(prose, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.Dialogue && r.CommandIndex == 0));
            Assert.That(key, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.VariableKey && r.CommandIndex == 1));
        }

        [Test]
        public void Search_OpenUnsavedBuffer_UsesWorkingTextAndLabelsIt()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn", "NAR: Saved line only");
            _buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            _created.Add(_buffer);
            _buffer.hideFlags = HideFlags.HideAndDontSave;
            _buffer.Load("guid-1", "Assets/Scenarios/Intro.scn", "Intro", "NAR: Saved line only");
            _buffer.ApplyText("NAR: Unsaved dragon line");

            List<ScenarioSearchResult> unsaved = ScenarioSearch.Search("Unsaved dragon", _index, _buffer, DisplayNames);
            List<ScenarioSearchResult> stale = ScenarioSearch.Search("Saved line only", _index, _buffer, DisplayNames);

            Assert.That(unsaved, Has.Exactly(1).Matches<ScenarioSearchResult>(r =>
                r.MatchKind == ScenarioSearchMatchKind.Dialogue && r.FromWorkingBuffer));
            Assert.That(stale, Is.Empty, "The working buffer replaces saved text for its scenario.");
        }

        [Test]
        public void Search_IndicatesTruncationWhenTheResultLimitIsReached()
        {
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn", "NAR: needle one\nNAR: needle two\nNAR: needle three");

            List<ScenarioSearchResult> results = ScenarioSearch.Search("needle", _index, null, out bool truncated,
                DisplayNames, maxResults: 2);

            Assert.That(results, Has.Count.EqualTo(2));
            Assert.That(truncated, Is.True);
        }

        [Test]
        public void Search_ReportIdsLocateBothKindsAndDistinguishScenarioScope()
        {
            const string source = "# comment\nNAR: Greeting\n@choice label:Leave target:End";
            foreach (ScenarioSourceKind kind in new[] { ScenarioSourceKind.TextScenario, ScenarioSourceKind.SoScenario })
            {
                string id = kind.ToString();
                ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, id);
                ((CommandTextDialogue)document.Commands[0]).StableLineId = "line_shared";
                ((CommandChoice)document.Commands[1]).Choices[0].ChoiceId = "SharedChoice";
                ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
                {
                    ScenarioId = id, AssetPath = "Assets/" + id, SourceKind = kind,
                    SourceText = kind == ScenarioSourceKind.TextScenario ? source : null
                };
                entry.Commands.AddRange(document.Commands);
                _index.Entries.Add(entry);
            }
            List<ScenarioSearchResult> lines = ScenarioSearch.Search("line_shared", _index, null, DisplayNames);
            List<ScenarioSearchResult> choices = ScenarioSearch.Search("SharedChoice", _index, null, DisplayNames);
            Assert.That(lines, Has.Count.EqualTo(2));
            Assert.That(choices, Has.Count.EqualTo(2));
            Assert.That(lines.TrueForAll(hit => hit.MatchKind == ScenarioSearchMatchKind.LineId && hit.CommandIndex == 0), Is.True);
            Assert.That(choices.TrueForAll(hit => hit.MatchKind == ScenarioSearchMatchKind.ChoiceId && hit.CommandIndex == 1), Is.True);
            Assert.That(lines[0].Excerpt, Is.Not.EqualTo(lines[1].Excerpt));
            Assert.That(choices.Find(hit => hit.SourceKind == ScenarioSourceKind.TextScenario).Line, Is.EqualTo(3));
        }

        [Test]
        public void Search_WorkingContentIdsReplaceSavedIdsAfterRewrites()
        {
            const string source = "NAR: Greeting";
            AddTextEntry("Intro", "Assets/Scenarios/Intro.scn", source);
            _index.Entries[0].Commands.Add(new CommandTextDialogue { StableLineId = "saved_only" });
            _buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            _created.Add(_buffer);
            _buffer.Load("search-guid", "Assets/Scenarios/Intro.scn", "Intro", source);
            _buffer.Reparse();
            string workingId = ((CommandTextDialogue)_buffer.Commands[0]).LineId;
            Assert.That(ScenarioSearch.Search("saved_only", _index, _buffer, DisplayNames), Is.Empty);
            List<ScenarioSearchResult> matches = ScenarioSearch.Search(workingId, _index, _buffer, DisplayNames);
            Assert.That(matches, Has.Count.EqualTo(1));
            Assert.That(matches[0].FromWorkingBuffer, Is.True);
            _buffer.ApplyText("NAR: An ambiguous rewrite");
            Assert.That(ScenarioSearch.Search(workingId, _index, _buffer, DisplayNames), Is.Empty);
            _buffer.Reparse();
            Assert.That(_buffer.HasResolvedIds, Is.True);
            Assert.That(ScenarioSearch.Search(workingId, _index, _buffer, DisplayNames), Is.Empty);
            _buffer.Reparse();
            Assert.That(ScenarioSearch.Search(workingId, _index, _buffer, DisplayNames), Is.Empty);
        }

        private void AddTextEntry(string scenarioId, string assetPath, string sourceText)
        {
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
            {
                ScenarioId = scenarioId,
                AssetPath = assetPath,
                SourceKind = ScenarioSourceKind.TextScenario,
                SourceText = sourceText,
            };
            _index.Entries.Add(entry);
        }
    }
}