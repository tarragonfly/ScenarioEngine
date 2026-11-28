using System.Collections.Generic;
using System.Linq;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEngine;

using Is = NUnit.Framework.Is;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class CharacterValidationTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (Object created in _created)
            {
                if (created != null) Object.DestroyImmediate(created);
            }

            _created.Clear();
        }

        [TestCase(float.PositiveInfinity, true)]
        [TestCase(float.NaN, true)]
        [TestCase(-1f, true)]
        [TestCase(0f, false)]
        public void Collect_ReportsADefaultTransitionTimeThatIsNotZeroOrMore(float seconds, bool reported)
        {
            CharacterCast cast = Track(TestCharacterCasts.With(new CharacterRecord("NAR", "Narrator")));
            cast.SetStageSlots("Center");
            cast.SetDefaults(new CharacterDefaults(SpeakerStyle.Plain, Color.red, "Center", seconds));
            List<ScenarioDiagnostic> diagnostics = new List<ScenarioDiagnostic>();

            ScenarioCastFacts.Collect(cast, "Characters.asset", diagnostics);

            Assert.That(diagnostics.Exists(item => item.Code == "SCN-STAGE-DEFAULT-TIME"), Is.EqualTo(reported));
        }

        [Test]
        public void Collect_ReportsBadIdsDuplicatesLooksAndSlots()
        {
            GameObject noLook = Track(new GameObject("No Look"));
            CharacterCast cast = Track(TestCharacterCasts.With(
                new CharacterRecord("2X", "Bad"),
                new CharacterRecord("NAR", "Narrator"),
                new CharacterRecord("nar", "Again"),
                new CharacterRecord("MIA", "Mia").WithLookPrefab(noLook)));
            cast.SetStageSlots("Left", "Left");
            cast.SetDefaults(new CharacterDefaults(SpeakerStyle.Plain, Color.red, "Middle", 0.3f));
            List<ScenarioDiagnostic> diagnostics = new List<ScenarioDiagnostic>();

            ScenarioCastFacts facts = ScenarioCastFacts.Collect(cast, "Characters.asset", diagnostics);

            string[] codes = diagnostics.Select(item => item.Code).ToArray();
            Assert.That(codes, Does.Contain("SCN-CHARACTER-ID"));
            Assert.That(codes, Does.Contain("SCN-CHARACTER-DUPLICATE"));
            Assert.That(codes, Does.Contain("SCN-CHARACTER-LOOK"));
            Assert.That(codes.Count(code => code == "SCN-STAGE-SLOT-NAME"), Is.EqualTo(2));
            Assert.That(facts.CharacterIds, Is.EquivalentTo(new[] { "NAR", "MIA" }));
            Assert.That(facts.CharactersWithLook, Is.EquivalentTo(new[] { "MIA" }));
        }

        [Test]
        public void Collect_ListsDisplayNamePlaceholdersAndReportsOnesThatDoNotParse()
        {
            CharacterCast cast = Track(TestCharacterCasts.With(
                new CharacterRecord("MC", "{MCName}"),
                new CharacterRecord("NAR", "Narrator"),
                new CharacterRecord("BAD", "{MCName")));
            List<ScenarioDiagnostic> diagnostics = new List<ScenarioDiagnostic>();

            ScenarioCastFacts facts = ScenarioCastFacts.Collect(cast, "Characters.asset", diagnostics);

            Assert.That(diagnostics.Select(item => item.Code + ":" + item.CommandIndex), Is.EqualTo(new[] { "SCN-CHARACTER-NAME:2" }));
            Assert.That(diagnostics[0].Message, Does.StartWith("Character 'BAD' display name: '{' has no closing '}'"));
            Assert.That(facts.DisplayNamePlaceholders.Select(item => item.Expression), Is.EqualTo(new[] { "MCName" }));
            Assert.That(facts.DisplayNamePlaceholders[0].Range.CommandIndex, Is.Zero);
        }

        [Test]
        public void Collect_ReportsAMissingCharactersAsset()
        {
            List<ScenarioDiagnostic> diagnostics = new List<ScenarioDiagnostic>();

            ScenarioCastFacts.Collect(null, "Characters.asset", diagnostics);

            Assert.That(diagnostics.Select(item => item.Code), Is.EqualTo(new[] { "SCN-CHARACTERS-ASSET" }));
        }

        [TestCase("@char MIA pose:Happy at:Left time:0.5\n@hidechar MIA", null)]
        [TestCase("@char XYZ", "SCN-CHARACTER-UNKNOWN")]
        [TestCase("@hidechar XYZ", "SCN-CHARACTER-UNKNOWN")]
        [TestCase("@char NAR", "SCN-CHARACTER-NO-PREFAB")]
        [TestCase("@char MIA at:Balcony", "SCN-STAGE-SLOT")]
        [TestCase("@char MIA pose:Sad", "SCN-STAGE-POSE")]
        [TestCase("@char MIA time:-2", "SCN-STAGE-TIME")]
        public void StageCommands_ReportUnknownCharactersMissingLooksSlotsPosesAndTimes(string source, string expectedCode)
        {
            GameObject lookPrefab = Track(new GameObject("Mia Look"));
            lookPrefab.AddComponent<RecordingCharacterLook>();
            CharacterCast cast = Track(TestCharacterCasts.With(
                new CharacterRecord("NAR", "Narrator"),
                new CharacterRecord("MIA", "Mia").WithLookPrefab(lookPrefab)));
            ScenarioCastFacts facts = ScenarioCastFacts.Collect(cast, "Characters.asset", new List<ScenarioDiagnostic>());
            Assert.That(ScenarioTextParser.TryParse(source, "test", out List<CommandBase> commands, out List<string> errors),
                Is.True, string.Join("\n", errors));
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass("test", "test.scn", result, result.References,
                new Dictionary<string, VariableType>(), facts);

            ScenarioProjectValidator.ValidateCommands(pass, commands, null, validateProjectResources: false);

            string[] codes = result.Diagnostics.Select(item => item.Code).ToArray();
            if (expectedCode == null) Assert.That(codes, Is.Empty);
            else Assert.That(codes, Is.EqualTo(new[] { expectedCode }));
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}