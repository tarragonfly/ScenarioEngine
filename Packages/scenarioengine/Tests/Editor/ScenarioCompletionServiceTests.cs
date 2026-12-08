using System;
using System.Collections.Generic;

using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioCompletionServiceTests
    {
        private TemporaryBlackboardPreset _preset;

        [SetUp]
        public void UseTestPreset() => _preset = TemporaryBlackboardPreset.WithGoldAndDoorOpen();

        [TearDown]
        public void RestoreSettings() => _preset.Dispose();

        [Test]
        public void GetCompletions_CommandPrefix_ReplacesActiveKeyword()
        {
            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions("@hi", 3);
            ScenarioCompletionItem hideCharacter = completions.Find(item => item.InsertText == "hidechar");

            Assert.That(hideCharacter, Is.Not.Null);
            Assert.That(hideCharacter.ReplacementStart, Is.EqualTo(1));
            Assert.That(hideCharacter.ReplacementLength, Is.EqualTo(2));
        }

        [Test]
        public void GetCompletions_ArgumentPrefix_ReplacesActiveArgument()
        {
            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions("@hidechar ti", 12);
            ScenarioCompletionItem time = completions.Find(item => item.InsertText == "time:");

            Assert.That(time, Is.Not.Null);
            Assert.That(time.ReplacementStart, Is.EqualTo(10));
            Assert.That(time.ReplacementLength, Is.EqualTo(2));
        }

        [TestCase("@char SUSIE pose:w", "wave")]
        [TestCase("@char character:susie pose:", "sit,wave")]
        [TestCase("@char pose:s SUSIE", "sit")]
        public void GetCompletions_PoseValue_ListsThePoseIdsOfTheCharacterOnTheLine(string source, string expectedPoses)
        {
            using TemporaryCharacterCast characters = new TemporaryCharacterCast();
            characters.Cast.Add(new CharacterRecord("SUSIE", "Susie").WithPoseIds("sit", "wave"));
            characters.Cast.Add(new CharacterRecord("NAR", "Narrator").WithPoseIds("nod"));
            int cursor = source.IndexOf("pose:", StringComparison.Ordinal) + "pose:".Length;
            while (cursor < source.Length && source[cursor] != ' ') cursor++;

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, cursor);

            Assert.That(completions.ConvertAll(item => item.Label), Is.EqualTo(expectedPoses.Split(',')));
            Assert.That(completions.TrueForAll(item => item.InsertText == $"\"{item.Label}\""), Is.True);
            int valueStart = source.IndexOf("pose:", StringComparison.Ordinal) + "pose:".Length;
            Assert.That(completions.TrueForAll(item => item.ReplacementStart == valueStart && item.ReplacementLength == cursor - valueStart),
                Is.True);
        }

        [Test]
        public void GetCompletions_AllCommands_AgreeWithParserKeywordsAndArguments()
        {
            IReadOnlyList<ScenarioTextCommandDescriptor> parserDescriptors = ScenarioTextParser.CommandDescriptors;
            List<ScenarioCompletionItem> keywords = ScenarioCompletionService.GetCompletions("@", 1);
            for (int descriptorIndex = 0; descriptorIndex < parserDescriptors.Count; descriptorIndex++)
            {
                ScenarioTextCommandDescriptor descriptor = parserDescriptors[descriptorIndex];
                Assert.That(keywords.Exists(item => item.InsertText == descriptor.Keyword), Is.True, descriptor.Keyword);
                string source = $"@{descriptor.Keyword} ";
                List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, source.Length);
                for (int argumentIndex = 0; argumentIndex < descriptor.Arguments.Count; argumentIndex++)
                {
                    ScenarioEngine.ScenarioTextArgumentDescriptor argument =
                        descriptor.Arguments[argumentIndex];
                    Assert.That(completions.Exists(item => item.InsertText == argument.Name + ":"), Is.True,
                        $"@{descriptor.Keyword} did not complete parser argument '{argument.Name}'.");
                }
                foreach (ScenarioCompletionItem completion in completions)
                {
                    if (!completion.InsertText.EndsWith("=")) continue;
                    string argument = completion.InsertText.TrimEnd('=');
                    Assert.That(System.Linq.Enumerable.Any(descriptor.Arguments, item => item.Name == argument),
                        Is.True, $"@{descriptor.Keyword} suggests unsupported argument '{argument}'.");
                }
            }
        }

        [Test]
        public void GetCompletions_DoesNotRepeatExistingArgument()
        {
            const string source = "@setgo name:Door ";

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, source.Length);

            Assert.That(completions.Exists(item => item.InsertText == "name:"), Is.False);
            Assert.That(completions.Exists(item => item.InsertText == "active:"), Is.True);
        }

        [TestCase("@set DoorOpen=true; Go", "@set DoorOpen=true; Gold")]
        [TestCase("@choice label:Go target:A set:\"DoorOpen=true;Go", "@choice label:Go target:A set:\"DoorOpen=true;Gold")]
        [TestCase("@branch condition:\"DoorOpen:IsTrue; Go", "@branch condition:\"DoorOpen:IsTrue; Gold")]
        public void GetCompletions_VariableList_CompletesTheNameAfterTheLastSemicolon(string source, string expected)
        {
            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, source.Length);
            ScenarioCompletionItem completion = completions.Find(item => item.InsertText == "Gold");

            Assert.That(completion, Is.Not.Null, "The test preset declares Gold.");
            string result = source.Remove(completion.ReplacementStart, completion.ReplacementLength)
                .Insert(completion.ReplacementStart, completion.InsertText);
            Assert.That(result, Is.EqualTo(expected));
        }

        [TestCase("@branch if:\"DoorOpen && Go", "@branch if:\"DoorOpen && Gold")]
        [TestCase("@set Total = 1 + Go", "@set Total = 1 + Gold")]
        [TestCase("@choice Go A set:\"Total = max(Go", "@choice Go A set:\"Total = max(Gold")]
        public void GetCompletions_InsideExpressions_CompletesTheNameBeingTyped(string source, string expected)
        {
            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, source.Length);
            ScenarioCompletionItem completion = completions.Find(item => item.InsertText == "Gold");

            Assert.That(completion, Is.Not.Null, string.Join(", ", completions.ConvertAll(item => item.InsertText)));
            string result = source.Remove(completion.ReplacementStart, completion.ReplacementLength)
                .Insert(completion.ReplacementStart, completion.InsertText);
            Assert.That(result, Is.EqualTo(expected));
            Assert.That(completions.Exists(item => item.InsertText == "Gold-="), Is.False, "Operators belong after a name being set.");
        }

        [Test]
        public void GetCompletions_Functions_OfferRandomOnlyInAssignments()
        {
            List<ScenarioCompletionItem> inCondition = ScenarioCompletionService.GetCompletions("@branch if:\"ra", 14);
            List<ScenarioCompletionItem> inSet = ScenarioCompletionService.GetCompletions("@set Roll = ra", 14);
            List<ScenarioCompletionItem> inText = ScenarioCompletionService.GetCompletions("@set Name = 'ra", 15);

            Assert.That(inCondition.Exists(item => item.InsertText == "random("), Is.False);
            Assert.That(inSet.Exists(item => item.InsertText == "random("), Is.True);
            Assert.That(inText, Is.Empty, "Nothing is suggested inside quoted text.");
        }

        [Test]
        public void GetCompletions_FullVariableNameInSet_OffersOperators()
        {
            const string source = "@set Gold";

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, source.Length);

            Assert.That(completions.Exists(item => item.InsertText == "Gold-="), Is.True);
            Assert.That(completions.Exists(item => item.InsertText == "Gold++"), Is.True);
        }

        [Test]
        public void GetCompletions_QuotedScenarioValue_ReplacesClosingQuoteAndPreservesFollowingText()
        {
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            Assert.That(index.Entries, Is.Not.Empty);
            string id = index.Entries[0].ScenarioId;
            string prefix = id.Substring(0, 1);
            string source = $"@goto scenario:\"{prefix}\" tail:keep";
            int cursor = source.IndexOf('"', source.IndexOf('"') + 1);

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, cursor);
            ScenarioCompletionItem completion = completions.Find(item => item.Label == id);

            Assert.That(completion, Is.Not.Null);
            string result = source.Remove(completion.ReplacementStart, completion.ReplacementLength)
                .Insert(completion.ReplacementStart, completion.InsertText);
            Assert.That(result, Is.EqualTo($"@goto scenario:\"{id}\" tail:keep"));
        }

        [Test]
        public void GetCompletions_InsideArgumentName_ReplacesExistingEqualsOnce()
        {
            const string source = "@setgo name:Door active:true";
            int cursor = source.IndexOf("active", StringComparison.Ordinal) + 3;

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, cursor);
            ScenarioCompletionItem completion = completions.Find(item => item.InsertText == "active:");

            Assert.That(completion, Is.Not.Null);
            string result = source.Remove(completion.ReplacementStart, completion.ReplacementLength)
                .Insert(completion.ReplacementStart, completion.InsertText);
            Assert.That(result, Is.EqualTo(source));
        }

    }
}