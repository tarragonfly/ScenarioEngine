using System.Collections.Generic;
using System.Globalization;
using System.Threading;

using Cysharp.Threading.Tasks;

using NUnit.Framework;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioTextMetadataTests
    {
        private const string Keyword = "__test_text_metadata";
        private const string KeywordAlias = "__alternate_text_metadata";
        private List<ScenarioCommandDescriptor> _catalog;
        private List<ScenarioTextCommandDescriptor> _runtimeDescriptors;

        [SetUp]
        public void SetUp()
        {
            _catalog = (List<ScenarioCommandDescriptor>)ScenarioCommandCatalog.Descriptors;
            _runtimeDescriptors = (List<ScenarioTextCommandDescriptor>)ScenarioTextParser.CommandDescriptors;
        }

        [TearDown]
        public void TearDown()
        {
            _catalog.RemoveAll(descriptor => descriptor.Type == typeof(TextCommand));
            _runtimeDescriptors.RemoveAll(descriptor => descriptor.CommandType == typeof(TextCommand));
            ScenarioTextParser.UnregisterKeyword(Keyword);
            ScenarioTextParser.UnregisterKeyword(KeywordAlias);
        }

        [Test]
        public void Completion_Dialogue_OffersIdAfterSpeakerAndText()
        {
            const string commandStart = "@dialogue ";
            List<ScenarioCompletionItem> arguments = ScenarioCompletionService.GetCompletions(commandStart, commandStart.Length);
            Assert.That(arguments.ConvertAll(item => item.InsertText), Is.EqualTo(new[] { "speaker:", "text:", "id:" }));

            const string source = "@dialogue NAR \"Hello there\" ";
            List<ScenarioCompletionItem> remaining = ScenarioCompletionService.GetCompletions(source, source.Length);
            Assert.That(remaining.ConvertAll(item => item.InsertText), Is.EqualTo(new[] { "id:" }));
        }

        [Test]
        public void ReflectedCommand_AllowedExtrasDoNotBypassKnownArgumentValidation()
        {
            RegisterCommand(allowNamed: true, allowPositional: true);

            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(
                $"@{Keyword} text:keep enabled:invalid extra:ignored", "test");

            Assert.That(document.Commands, Is.Empty);
            Assert.That(string.Join("\n", document.Diagnostics), Does.Contain("bool"));
        }

        [Test]
        public void Formatter_QuotedTypedArguments_RoundTripWithInvariantCulture()
        {
            RegisterCommand();
            CultureInfo previousCulture = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
                TextCommand original = new TextCommand { Text = "keep", Enabled = true, Count = -42, Amount = 1.25f };

                Assert.That(ScenarioCommandTextFormatter.TryFormat(original, out string source), Is.True);
                Assert.That(source, Does.Contain("enabled:\"true\""));
                Assert.That(source, Does.Contain("count:\"-42\""));
                Assert.That(source, Does.Contain("amount:\"1.25\""));
                ScenarioTextDocument document = ScenarioTextParser.ParseDocument(source, "test");

                Assert.That(document.Diagnostics, Is.Empty);
                Assert.That(document.Commands, Has.Count.EqualTo(1));
                TextCommand parsed = (TextCommand)document.Commands[0];
                Assert.That(parsed.Text, Is.EqualTo(original.Text));
                Assert.That(parsed.Enabled, Is.EqualTo(original.Enabled));
                Assert.That(parsed.Count, Is.EqualTo(original.Count));
                Assert.That(parsed.Amount, Is.EqualTo(original.Amount));
            }
            finally
            {
                CultureInfo.CurrentCulture = previousCulture;
            }
        }

        [TestCase("@__alternate", " text:keep", KeywordAlias)]
        [TestCase("@" + KeywordAlias + " MES", ":keep", "message:")]
        public void Completion_AliasWithDifferentPrefix_InsertsParserAcceptedSyntax(string prefix, string suffix,
            string insertion)
        {
            RegisterCommand();
            string source = prefix + suffix;

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, prefix.Length);
            ScenarioCompletionItem completion = completions.Find(item => item.InsertText == insertion);

            Assert.That(completion, Is.Not.Null);
            string result = source.Remove(completion.ReplacementStart, completion.ReplacementLength)
                .Insert(completion.ReplacementStart, completion.InsertText);
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(result, "test");
            Assert.That(document.Diagnostics, Is.Empty);
            Assert.That(document.Commands, Has.Count.EqualTo(1));
            Assert.That(((TextCommand)document.Commands[0]).Text, Is.EqualTo("keep"));
        }

        [TestCase("text:keep")]
        public void Completion_UsedArgument_SuppressesCanonicalNameAndAliases(string existing)
        {
            RegisterCommand();
            string source = $"@{Keyword} {existing} ";

            List<ScenarioCompletionItem> completions = ScenarioCompletionService.GetCompletions(source, source.Length);

            Assert.That(completions.Exists(item => item.InsertText == "text:" || item.InsertText == "message:"), Is.False);
        }

        private void RegisterCommand(bool allowNamed = false, bool allowPositional = false)
        {
            ScenarioKeywordAttribute keyword = new ScenarioKeywordAttribute(Keyword)
            {
                Aliases = new[] { KeywordAlias },
                AllowExtraNamedArguments = allowNamed,
                AllowExtraPositionalArguments = allowPositional,
            };
            // Register only for the test so test commands never appear in the editor's command menu.
            ScenarioCommandAutoRegister.RegisterKeywordForType(typeof(TextCommand), keyword);
            ScenarioCommandDescriptor descriptor = new ScenarioCommandDescriptor
            {
                Type = typeof(TextCommand),
                Keyword = Keyword,
            };
            ScenarioCommandCatalog.AddTextArguments(descriptor);
            _catalog.Add(descriptor);
        }

        public sealed class TextCommand : CommandBase
        {
            [ScenarioKeywordAlias("text", Order = 0, Required = true, AcceptedAliases = new[] { "message" })]
            public string Text;
            [ScenarioKeywordAlias("enabled", Order = 1, Quote = true)] public bool Enabled;
            [ScenarioKeywordAlias("count", Order = 2, Quote = true)] public int Count;
            [ScenarioKeywordAlias("amount", Order = 3, Quote = true)] public float Amount;

            public override ScenarioRestorePolicy RestorePolicy => ScenarioRestorePolicy.Skip;
            public override UniTask ExecuteAsync(ScenarioRunner scenarioRunner, CancellationToken ct) => UniTask.CompletedTask;
            public override UniTask ExecuteFastForwardAsync(ScenarioRunner scenarioRunner, CancellationToken ct) => UniTask.CompletedTask;
        }
    }
}