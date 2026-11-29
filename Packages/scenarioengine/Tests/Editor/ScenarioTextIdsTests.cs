using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace ScenarioEngine.Editor.Tests
{
    [SetUpFixture]
    public sealed class ScenarioTextIdAllocationTestSetup
    {
        private ScenarioTextIdAllocations _previous;
        private string _path;

        [OneTimeSetUp]
        public void SetUp()
        {
            _previous = ScenarioTextIdAllocations.Current;
            _path = "Temp/ScenarioTextIdTests/" + System.Guid.NewGuid().ToString("N") + ".json";
            ScenarioTextIdAllocations.Replace(new ScenarioTextIdAllocations(_path));
        }

        [OneTimeTearDown]
        public void TearDown()
        {
            ScenarioTextIdAllocations.Replace(_previous);
            if (System.IO.File.Exists(_path)) System.IO.File.Delete(_path);
        }
    }

    public sealed class ScenarioTextIdsTests
    {
        private readonly List<Object> _created = new List<Object>();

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
        public void ContentIds_AgreeAcrossParserAssetsAndRuntimeWithoutHistory()
        {
            const string source = "NAR: Same\nNAR: Same\n@choice label:Leave target:End\n@choice label:Leave target:Other";
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");
            List<CommandBase> commands = new List<CommandBase>
            {
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Same" },
                new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Same" },
                new CommandChoice { Choices = new List<ChoiceEntry>
                {
                    new ChoiceEntry { Label = "Leave", TextScenarioId = "End" },
                    new ChoiceEntry { Label = "Leave", TextScenarioId = "Other" }
                } }
            };
            ScenarioTextIds.Apply(commands);
            string[] expected = Ids(document.Commands);
            Assert.That(Ids(commands), Is.EqualTo(expected));
            Assert.That(expected.Distinct().Count(), Is.EqualTo(2));
            Assert.That(expected[1], Is.EqualTo(expected[0]));
            Assert.That(expected[3], Is.EqualTo(expected[2]));
            Assert.That(ScenarioTextIds.Validate(commands, out string error), Is.True, error);
            Assert.That(((CommandTextDialogue)commands[0]).StableLineId, Is.Null);
            ScenarioDatabase database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(database);
            TextAsset asset = new TextAsset(source);
            _created.Add(asset);
            database.TextScenarios.Add("test", asset);
            Assert.That(Ids(database.GetTextScenario(asset).Commands), Is.EqualTo(expected));
        }

        [Test]
        public void ContentEdits_RecomputeWhileFormattingAndUniqueMovesKeepIds()
        {
            string[] initial = Ids(ScenarioTextParser.ParseDocument("NAR: One\nNAR: Two", "test").Commands);
            string[] moved = Ids(ScenarioTextParser.ParseDocument("// note\r\nNAR: Two\r\n@delay 1\r\n@dialogue text:One speaker:NAR", "test").Commands);
            Assert.That(moved, Is.EqualTo(new[] { initial[1], initial[0] }));
            Assert.That(Ids(ScenarioTextParser.ParseDocument("NAR: Rewritten", "test").Commands)[0], Is.Not.EqualTo(initial[0]));
            Assert.That(Ids(ScenarioTextParser.ParseDocument("OTHER: One", "test").Commands)[0], Is.EqualTo(initial[0]));
            Assert.That(Ids(ScenarioTextParser.ParseDocument("NAR: One\nNAR: Two", "test").Commands), Is.EqualTo(initial));
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                Assert.That(Ids(ScenarioTextParser.ParseDocument("NAR: One\nNAR: Two", "test").Commands), Is.EqualTo(initial));
            }
            finally { CultureInfo.CurrentCulture = previous; }
        }

        [Test]
        public void ContentIds_HashTheTextWithEmptyPlaceholdersAsFnv1a64()
        {
            string[] ids = Ids(ScenarioTextParser.ParseDocument(
                "NAR: a\nNAR: Hello {name}!\nNAR: Hello {title}!\nNAR: Hello {{name}}!", "test").Commands);
            Assert.That(ids, Has.Length.EqualTo(4));
            Assert.That(ids[0], Is.EqualTo(ScenarioTextIds.DialogueContentIdPrefix + "af63dc4c8601ec8c"));
            Assert.That(ids[2], Is.EqualTo(ids[1]));
            Assert.That(ids[3], Is.Not.EqualTo(ids[1]));
        }

        [Test]
        public void StableTool_IsRepeatableAndPreservesTriviaAndDecodedText()
        {
            const string source = "// keep\r\n@dialogue speaker:NAR text:\"  A \\\"quote\\\"\\nNext  \"\r\n\r\n@choice id:leave label:Leave target:End reason:\"Not now\"\r\n# tail";
            string stable = ScenarioStableIds.Rewrite(source, "test", ScenarioStableIdAction.Add, out int count, "test");
            Assert.That(count, Is.EqualTo(3), "Dialogue, choice label and choice reason each receive a line ID.");
            Assert.That(stable, Does.StartWith("// keep\r\n").And.EndWith("\r\n# tail"));
            Assert.That(ScenarioStableIds.Rewrite(stable, "test", ScenarioStableIdAction.Add, out count, "test"), Is.EqualTo(stable));
            Assert.That(count, Is.Zero);
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(stable, "test");
            CommandTextDialogue dialogue = (CommandTextDialogue)document.Commands[0];
            Assert.That(dialogue.DialogueLine, Is.EqualTo("  A \"quote\"\nNext  "));
            string id = dialogue.LineId;
            dialogue.DialogueLine = "Completely rewritten";
            Assert.That(ScenarioCommandTextFormatter.TryFormat(dialogue, out string edited), Is.True);
            Assert.That(((CommandTextDialogue)ScenarioTextParser.ParseDocument(edited, "test").Commands[0]).LineId, Is.EqualTo(id));
            string automatic = ScenarioStableIds.Rewrite(stable, "test", ScenarioStableIdAction.Remove, out count, "test");
            Assert.That(count, Is.EqualTo(3));
            Assert.That(automatic, Does.Not.Contain("|#"));
            Assert.That(((CommandChoice)ScenarioTextParser.ParseDocument(automatic, "test").Commands[1]).Choices[0].ChoiceId,
                Is.EqualTo("leave"), "Removing line IDs never removes the gameplay choice ID.");
            Assert.That(((CommandTextDialogue)ScenarioTextParser.ParseDocument(automatic, "test").Commands[0]).DialogueLine,
                Is.EqualTo("  A \"quote\"\nNext  "));
        }

        [Test]
        public void DuplicateStableIds_ReplaceEveryAmbiguousOccurrenceOnce()
        {
            const string source = "@dialogue id:old speaker:NAR text:One\n@dialogue id:OLD speaker:NAR text:Two\n" +
                "@choice id:Twin label:\"Leave|#pick|\" target:End\n@choice id:Twin label:\"Stay|#PICK|\" target:Other";
            ScenarioTextDocument invalid = ScenarioTextParser.ParseDocument(source, "test");
            Assert.That(ScenarioTextIds.Validate(invalid.Commands, out _), Is.False);
            string repaired = ScenarioStableIds.Rewrite(source, "test", ScenarioStableIdAction.RepairDuplicates, out int count, "test");
            Assert.That(count, Is.EqualTo(4));
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(repaired, "test");
            Assert.That(ScenarioTextIds.Validate(document.Commands, out string error), Is.True, error);
            Assert.That(Ids(document.Commands), Has.None.EqualTo("old").And.None.EqualTo("pick"));
            Assert.That(((CommandChoice)document.Commands[2]).Choices.Select(option => option.ChoiceId), Is.EqualTo(new[] { "Twin", "Twin" }),
                "Repair renumbers line IDs only; duplicate gameplay choice IDs are a validation error for the writer.");
            Assert.That(ScenarioStableIds.Rewrite(repaired, "test", ScenarioStableIdAction.RepairDuplicates, out count, "test"), Is.EqualTo(repaired));
            Assert.That(count, Is.Zero);
        }

        [Test]
        public void RuntimeCache_ChangesForTextAndPermanentIdEdits()
        {
            TextAsset second = new TextAsset("@dialogue id:second speaker:NAR text:One");
            _created.Add(second);
            ScenarioDatabase database = ScriptableObject.CreateInstance<ScenarioDatabase>();
            _created.Add(database);
            TextAsset first = new TextAsset("@dialogue id:first speaker:NAR text:One");
            _created.Add(first);
            database.TextScenarios.Add("test", first);
            string before = database.GetContentHash("test");
            database.TextScenarios.Remove("test");
            database.TextScenarios.Add("test", second);
            Assert.That(database.GetContentHash("test"), Is.Not.EqualTo(before));
            Assert.That(((CommandTextDialogue)database.GetTextScenario("test").Commands[0]).LineId, Is.EqualTo("second"));
        }

        [Test]
        public void ChoiceRewording_ChangesOnlyThatTextsLineId()
        {
            ChoiceEntry original = ParseOption("@choice BuyMap \"Buy a map\" Market reason:\"Needs gold\"");
            ChoiceEntry relabelled = ParseOption("@choice BuyMap \"Purchase a map\" Market reason:\"Needs gold\"");
            ChoiceEntry newReason = ParseOption("@choice BuyMap \"Buy a map\" Market reason:\"Come back with gold\"");

            Assert.That(relabelled.ChoiceId, Is.EqualTo("BuyMap"));
            Assert.That(relabelled.LabelLineId, Is.Not.EqualTo(original.LabelLineId));
            Assert.That(relabelled.UnavailableReasonLineId, Is.EqualTo(original.UnavailableReasonLineId));
            Assert.That(newReason.LabelLineId, Is.EqualTo(original.LabelLineId));
            Assert.That(newReason.UnavailableReasonLineId, Is.Not.EqualTo(original.UnavailableReasonLineId));
            Assert.That(original.LabelLineId, Does.StartWith(ScenarioTextIds.ChoiceLabelContentIdPrefix));
            Assert.That(original.UnavailableReasonLineId, Does.StartWith(ScenarioTextIds.ChoiceReasonContentIdPrefix));
        }

        [Test]
        public void ChoiceEntry_LoadsAssetsSavedWithTheOldStableChoiceIdField()
        {
            // Asset YAML honours FormerlySerializedAs; JsonUtility does not, so check the migration attribute itself.
            System.Reflection.FieldInfo field = typeof(ChoiceEntry).GetField(nameof(ChoiceEntry.ChoiceId));
            UnityEngine.Serialization.FormerlySerializedAsAttribute[] formerNames =
                (UnityEngine.Serialization.FormerlySerializedAsAttribute[])field.GetCustomAttributes(
                    typeof(UnityEngine.Serialization.FormerlySerializedAsAttribute), false);
            Assert.That(formerNames.Select(attribute => attribute.oldName), Does.Contain("StableChoiceId"));
        }

        private static ChoiceEntry ParseOption(string source)
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");
            Assert.That(document.Diagnostics, Is.Empty);
            return ((CommandChoice)document.Commands[0]).Choices[0];
        }

        private static string[] Ids(IReadOnlyList<CommandBase> commands) => ScenarioTextIds.GetLocations(commands).Select(item => item.Id).ToArray();
    }
}