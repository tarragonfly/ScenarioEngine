using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

using NUnit.Framework;

using ScenarioEngine.Testing;

using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

using Object = UnityEngine.Object;

namespace ScenarioEngine.Editor.Tests
{
    public sealed class ScenarioProductionTests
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

        [UnityTest]
        public IEnumerator AutomaticLookup_TracksScenarioLifecycleWithoutCertifyingDrafts()
        {
            const string root = "Assets/__AutomaticScenarioLookupTests";
            Assert.That(Directory.Exists(root), Is.False);
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            string originalSettings = EditorJsonUtility.ToJson(settings);
            string productionCatalogPath = settings.ScenarioDatabasePath;
            byte[] productionCatalog = File.ReadAllBytes(productionCatalogPath);
            ScenarioEditorWindow window = null;
            try
            {
                AssetDatabase.CreateFolder("Assets", "__AutomaticScenarioLookupTests");
                ScenarioDatabase database = ScriptableObject.CreateInstance<ScenarioDatabase>();
                AssetDatabase.CreateAsset(database, root + "/Lookup.asset");
                settings.TextScenariosRootPath = root;
                settings.SoScenariosRootPath = root;
                settings.ScenarioDatabasePath = root + "/Lookup.asset";
                string path = root + "/Draft.scn";
                const string source = "NAR: New draft";
                File.WriteAllText(path, source);
                AssetDatabase.ImportAsset(path);
                ScenarioValidationResult beforeLookupRefresh = ScenarioBuildValidator.ValidateProject(updateDatabase: false);
                Assert.That(beforeLookupRefresh.Diagnostics.Exists(item => item.Code == "SCN-DATABASE-STALE"), Is.True);
                ScenarioProjectIndex previousCheck = ScenarioProjectIndex.RefreshFromValidation(beforeLookupRefresh);
                window = ScriptableObject.CreateInstance<ScenarioEditorWindow>();
                window.Index = previousCheck;
                window.TreePane.Build();
                ScenarioProjectIndex.Invalidate();

                yield return WaitForLookupRefresh(() => database.TextScenarios.ContainsKey("Draft"));

                List<ScenarioDiagnosticRow> displayed = ScenarioDiagnosticRows.Build(window.Index, null, null, false);
                Assert.That(displayed.Exists(item => item.Diagnostic.Code == "SCN-DATABASE-STALE"), Is.False,
                    "A repaired lookup must clear its old error from the open window, not just update database bytes.");
                Assert.That(displayed.Exists(item => item.Diagnostic.Code.StartsWith("SCN-IDENTITY-")), Is.False);
                Assert.That(ScenarioProjectIndex.Current.IsQuickRefresh, Is.True);
                Assert.That(ScenarioProjectIndex.Current.HasCurrentFullValidation, Is.False);
                string guid = AssetDatabase.AssetPathToGUID(path);
                Assert.That(File.ReadAllText(path), Is.EqualTo(source));
                string lineId = ((CommandTextDialogue)database.GetTextScenario("Draft").Commands[0]).LineId;
                File.WriteAllText(path, "NAR: Changed outside Unity");
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

                yield return WaitForLookupRefresh(() => ((CommandTextDialogue)database.GetTextScenario("Draft").Commands[0]).DialogueLine == "Changed outside Unity");

                Assert.That(database.TextScenarios.ContainsKey("Draft"), Is.True);
                File.WriteAllText(path, source);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

                yield return WaitForLookupRefresh(() => ((CommandTextDialogue)database.GetTextScenario("Draft").Commands[0]).DialogueLine == "New draft");

                Assert.That(((CommandTextDialogue)database.GetTextScenario("Draft").Commands[0]).LineId, Is.EqualTo(lineId));
                byte[] coherentLookup = File.ReadAllBytes(settings.ScenarioDatabasePath);
                SoScenario duplicate = ScriptableObject.CreateInstance<SoScenario>();
                duplicate.ScenarioId = "DRAFT";
                string duplicatePath = root + "/Duplicate.asset";
                AssetDatabase.CreateAsset(duplicate, duplicatePath);
                ScenarioProjectIndex.Invalidate();
                Assert.That(ScenarioDatabaseUpdater.RefreshLookupCatalog(), Is.False);
                Assert.That(File.ReadAllBytes(settings.ScenarioDatabasePath), Is.EqualTo(coherentLookup));
                Assert.That(ScenarioProjectIndex.Current.Diagnostics.Exists(item => item.Code == "SCN-ID-DUPLICATE"), Is.True);
                AssetDatabase.DeleteAsset(duplicatePath);
                string renamedPath = root + "/Renamed.scn";
                Assert.That(AssetDatabase.MoveAsset(path, renamedPath), Is.Empty);

                yield return WaitForLookupRefresh(() => database.TextScenarios.ContainsKey("Renamed") &&
                    !database.TextScenarios.ContainsKey("Draft"));

                Assert.That(AssetDatabase.AssetPathToGUID(renamedPath), Is.EqualTo(guid));
                SoScenario assetDraft = ScriptableObject.CreateInstance<SoScenario>();
                assetDraft.ScenarioId = "AssetDraft";
                CommandTextDialogue unprepared = new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Draft" };
                assetDraft.Commands.Add(unprepared);
                string assetPath = root + "/AssetDraft.asset";
                AssetDatabase.CreateAsset(assetDraft, assetPath);

                yield return WaitForLookupRefresh(() => database.SoScenarios.ContainsKey("AssetDraft"));

                Assert.That(unprepared.LineId, Does.StartWith(ScenarioTextIds.DialogueContentIdPrefix));
                Assert.That(ScenarioProjectIndex.Current.Diagnostics.Exists(item => item.Code == "SCN-LINE-ID-MISSING"), Is.False);
                ScenarioValidationResult fullCheck = ScenarioBuildValidator.ValidateProject(updateDatabase: false);
                Assert.That(unprepared.StableLineId, Is.Null.Or.Empty, "Import must not opt content into permanent IDs.");
                Assert.That(fullCheck.Diagnostics.Exists(item => item.Code == "SCN-LINE-ID-MISSING"), Is.False);
                coherentLookup = File.ReadAllBytes(settings.ScenarioDatabasePath);
                settings.TextScenariosRootPath = root + "/MissingRoot";
                ScenarioProjectIndex.Invalidate();
                Assert.That(ScenarioDatabaseUpdater.RefreshLookupCatalog(), Is.False);
                Assert.That(File.ReadAllBytes(settings.ScenarioDatabasePath), Is.EqualTo(coherentLookup));
                settings.TextScenariosRootPath = root;
                AssetDatabase.DeleteAsset(renamedPath);
                AssetDatabase.DeleteAsset(assetPath);

                yield return WaitForLookupRefresh(() => database.TextScenarios.Count == 0 && database.SoScenarios.Count == 0);
            }
            finally
            {
                if (window != null) UnityEngine.Object.DestroyImmediate(window);
                EditorJsonUtility.FromJsonOverwrite(originalSettings, settings);
                AssetDatabase.DeleteAsset(root);
                ScenarioProjectIndex.Invalidate();
                Assert.That(File.ReadAllBytes(productionCatalogPath), Is.EqualTo(productionCatalog));
            }
        }

        private static IEnumerator WaitForLookupRefresh(Func<bool> matchesExpectedLookup)
        {
            double refreshDeadline = EditorApplication.timeSinceStartup + 5d;
            while (!matchesExpectedLookup() && EditorApplication.timeSinceStartup < refreshDeadline)
                yield return null;
            Assert.That(matchesExpectedLookup(), Is.True, "Automatic scenario lookup refresh did not finish.");
        }

        [UnityTest]
        public IEnumerator NonNarrativeProjectChange_MarksTheFullCheckOutOfDate()
        {
            const string root = "Assets/__FullCheckFreshnessTests";
            Assert.That(Directory.Exists(root), Is.False);
            AssetDatabase.CreateFolder("Assets", "__FullCheckFreshnessTests");
            string path = root + "/UnrelatedResource.txt";
            try
            {
                File.WriteAllText(path, "First imported resource");
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                yield return null;
                ScenarioProjectIndex validated = ScenarioProjectIndex.Refresh();
                Assert.That(validated.HasCurrentFullValidation, Is.True);
                File.WriteAllText(path, "Changed imported resource outside narrative roots");
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                yield return null;
                Assert.That(validated.HasCurrentFullValidation, Is.False);
                Assert.That(ScenarioProjectIndex.QuickRefresh().HasCurrentFullValidation, Is.False);
            }
            finally
            {
                AssetDatabase.DeleteAsset(root);
                ScenarioProjectIndex.Invalidate();
            }
        }

        [Test]
        public void QuickRefresh_ReusesUnchangedCommandsAndRechecksEditedContentAndTargets()
        {
            const string root = "Assets/__QuickRefreshTests";
            Assert.That(Directory.Exists(root), Is.False);
            using TemporaryBlackboardPreset preset = TemporaryBlackboardPreset.WithGoldAndDoorOpen();
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            string originalSettings = EditorJsonUtility.ToJson(settings);
            string catalogPath = settings.ScenarioDatabasePath;
            byte[] originalCatalog = File.ReadAllBytes(catalogPath);
            try
            {
                AssetDatabase.CreateFolder("Assets", "__QuickRefreshTests");
                settings.TextScenariosRootPath = root;
                settings.SoScenariosRootPath = root;
                string firstPath = root + "/First.scn";
                string secondPath = root + "/Second.scn";
                const string source = "NAR: One\n@nest scenario:Second";
                File.WriteAllText(firstPath, source);
                File.WriteAllText(secondPath, "NAR: Two");
                AssetDatabase.ImportAsset(firstPath);
                AssetDatabase.ImportAsset(secondPath);
                SoScenario assetScenario = ScriptableObject.CreateInstance<SoScenario>();
                assetScenario.ScenarioId = "AssetEdit";
                CommandSetVariable assetWrite = new CommandSetVariable
                {
                    Assignments = { new VariableAssignment { VariableKey = "Gold", ValueKind = VariableValueKind.Int, Value = "1" } },
                };
                assetScenario.Commands.Add(assetWrite);
                AssetDatabase.CreateAsset(assetScenario, root + "/AssetEdit.asset");
                ScenarioProjectIndex first = ScenarioProjectIndex.QuickRefresh();
                Assert.That(first.IsQuickRefresh, Is.True);
                Assert.That(ScenarioProductionExport.TryGenerate(first, out _, out _), Is.False);
                ScenarioValidationResult quickCheck = ScenarioProjectValidator.RunQuickCheck(
                    new Dictionary<string, ScenarioProjectValidator.CachedScenarioCheck>());
                Assert.That(ScenarioDatabaseUpdater.UpdateDatabase(quickCheck), Is.False);
                Assert.That(quickCheck.Diagnostics.Exists(item => item.Code == "SCN-FULL-CHECK-REQUIRED"), Is.True);
                Assert.That(first.TryGetEntry("First", out ScenarioProjectIndexEntry entry), Is.True);
                CommandBase unchanged = entry.Commands[0];
                string lineId = ((CommandTextDialogue)unchanged).LineId;
                ScenarioProjectIndex refreshed = ScenarioProjectIndex.QuickRefresh();
                refreshed.TryGetEntry("First", out entry);
                Assert.That(entry.Commands[0], Is.SameAs(unchanged));
                assetWrite.Assignments[0].ValueKind = VariableValueKind.String;
                assetWrite.Assignments[0].Value = "rich";
                EditorUtility.SetDirty(assetScenario);
                refreshed = ScenarioProjectIndex.QuickRefresh();
                Assert.That(refreshed.Diagnostics.Exists(item => item.Code == "SCN-VAR-TYPE" && item.AssetPath.EndsWith("AssetEdit.asset")), Is.True);
                AssetDatabase.SaveAssetIfDirty(assetScenario);

                ScenarioProjectIndex full = ScenarioProjectIndex.Refresh();
                Assert.That(full.HasCurrentFullValidation, Is.True);
                File.WriteAllText(firstPath, "NAR: Changed externally\n@nest scenario:Second");
                AssetDatabase.ImportAsset(firstPath, ImportAssetOptions.ForceUpdate);
                refreshed = ScenarioProjectIndex.QuickRefresh();
                Assert.That(refreshed.HasCurrentFullValidation, Is.False);
                Assert.That(refreshed.Diagnostics.Exists(item => item.Code.StartsWith("SCN-IDENTITY-") && item.AssetPath == firstPath), Is.False);
                refreshed.TryGetEntry("First", out entry);
                Assert.That(((CommandTextDialogue)entry.Commands[0]).LineId, Is.Not.EqualTo(lineId));

                File.WriteAllText(firstPath, source);
                AssetDatabase.ImportAsset(firstPath, ImportAssetOptions.ForceUpdate);
                refreshed = ScenarioProjectIndex.QuickRefresh();
                refreshed.TryGetEntry("First", out entry);
                Assert.That(((CommandTextDialogue)entry.Commands[0]).LineId, Is.EqualTo(lineId));
                unchanged = entry.Commands[0];
                Assert.That(AssetDatabase.DeleteAsset(secondPath), Is.True);
                refreshed = ScenarioProjectIndex.QuickRefresh();
                refreshed.TryGetEntry("First", out entry);
                Assert.That(entry.Commands[0], Is.SameAs(unchanged));
                Assert.That(refreshed.Diagnostics.Exists(item => item.Code == "SCN-TARGET" && item.AssetPath == firstPath), Is.True,
                    "Targets are checked against current discovery even when the caller's parsed commands are cached.");

                Assert.That(File.ReadAllBytes(catalogPath), Is.EqualTo(originalCatalog), "Quick refresh never publishes a catalog.");
            }
            finally
            {
                EditorJsonUtility.FromJsonOverwrite(originalSettings, settings);
                AssetDatabase.DeleteAsset(root);
                ScenarioProjectIndex.Invalidate();
            }
        }

        [TestCase("@dialogue id:line speaker:NAR text:hi extra:no")]
        [TestCase("@dialogue id:line speaker:NAR")]
        public void IdentifiedDialogue_RejectsMalformedArguments(string source)
        {
            LogAssert.Expect(LogType.Error, new Regex(@"\[ScenarioParser\] Line 1: @dialogue"));
            Assert.That(ScenarioTextParser.TryParse(source, "test", out List<CommandBase> commands,
                out List<string> errors), Is.False);
            Assert.That(commands, Is.Empty);
            Assert.That(errors, Is.Not.Empty);
        }

        [Test]
        public void IdValidation_CatchesUnrepairedDuplicatesButAllowsAutomaticIds()
        {
            ScenarioTextDocument document = ScenarioTextParser.ParseDocument(
                "@dialogue id:hello speaker:NAR text:One\n@dialogue id:HELLO speaker:NAR text:Two\n" +
                "@choice id:agree label:Yes target:End\nNAR: Legacy\n@choice id:AGREE label:Again target:End\nNAR: Repeated\nNAR: Repeated", "test");
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass("test", "test.scn", result,
                result.References, new Dictionary<string, VariableType>(), new ScenarioCastFacts { CharacterIds = { "NAR" } });
            ScenarioProjectValidator.ValidateCommands(pass, document.Commands, null);
            Assert.That(result.Diagnostics.FindAll(item => item.Code == "SCN-LINE-ID-DUPLICATE"), Has.Count.EqualTo(1),
                "Only the repeated permanent ID is reported; identical unmarked lines share a content ID.");
            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-CHOICE-ID-SCOPE"), Is.True);
            Assert.That(result.Diagnostics.Exists(item => item.Code == "SCN-LINE-ID-MISSING"), Is.False);
        }

        [Test]
        public void ChoiceIdValidation_AllowsUnnamedOptionsAndRejectsMalformedIds()
        {
            CommandChoice choice = new CommandChoice { Choices = new List<ChoiceEntry>
            {
                new ChoiceEntry { Label = "Unnamed", TextScenarioId = "End" },
                new ChoiceEntry { Label = "Also unnamed", TextScenarioId = "End" },
                new ChoiceEntry { ChoiceId = "buy-map", Label = "Malformed", TextScenarioId = "End" },
            } };
            ScenarioValidationResult result = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass("test", "test.asset", result,
                result.References, new Dictionary<string, VariableType>(), new ScenarioCastFacts { CharacterIds = { "NAR" } });
            ScenarioProjectValidator.ValidateCommands(pass, new CommandBase[] { choice }, null);
            Assert.That(result.Diagnostics.FindAll(item => item.Code.StartsWith("SCN-CHOICE-ID", StringComparison.Ordinal))
                .ConvertAll(item => item.Code), Is.EqualTo(new[] { "SCN-CHOICE-ID-FORMAT" }));
        }

        [Test]
        public void Reports_ChoiceRowsCarryChoiceIdAndASeparateReasonLine()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(Entry("Market", ScenarioSourceKind.TextScenario, ScenarioTextParser.ParseDocument(
                "@choice BuyMap \"Buy a map|#4|\" Market condition:Gold:GreaterThan:10 reason:\"Needs gold|#5|\"\n" +
                "@choice \"Leave\" Market", "Market").Commands));
            index.ValidationInputs.Variables.Add("Gold", VariableType.Int);
            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> reports, out string error), Is.True, error);
            string[] rows = reports["lines.csv"].Split('\n');
            Assert.That(rows[0], Is.EqualTo("format_version,scenario,source_kind,path,command_index,kind,line_id,choice_id,speaker,text,target,condition,unavailable,id_mode"));
            Assert.That(Array.Exists(rows, row => row.Contains("\"ChoiceLabel\",\"4\",\"BuyMap\",\"\",\"Buy a map\",\"Market\",") && row.EndsWith("\"Stable\"")), Is.True, reports["lines.csv"]);
            Assert.That(Array.Exists(rows, row => row.Contains("\"ChoiceReason\",\"5\",\"BuyMap\",\"\",\"Needs gold\",\"Market\",") && row.EndsWith("\"Stable\"")), Is.True, reports["lines.csv"]);
            Assert.That(Array.Exists(rows, row => row.Contains("\"ChoiceLabel\",\"" + ScenarioTextIds.ChoiceLabelContentIdPrefix) && row.Contains("\"\",\"\",\"Leave\",") &&
                                                  row.EndsWith("\"Content\"")), Is.True, reports["lines.csv"]);
            Assert.That(Array.FindAll(rows, row => row.Contains("\"ChoiceReason\"")), Has.Length.EqualTo(1));
        }

        [Test]
        public void Reports_ListEveryTextTheLookupGetsWithItsScenarioIdAndSource()
        {
            CharacterCast cast = TestCharacterCasts.With(new CharacterRecord("SMITH", "Smith of {Town}"), new CharacterRecord("NAR", ""));
            _created.Add(cast);
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(Entry("Market", ScenarioSourceKind.TextScenario, ScenarioTextParser.ParseDocument(
                "SMITH: Hello {Town}.|#1|\n@choice \"Buy|#2|\" Market if:\"Gold > 9\" reason:\"Needs gold|#3|\"", "Market").Commands));
            index.ValidationInputs.Cast.CopyFrom(ScenarioCastFacts.Collect(cast, "Assets/Characters.asset", new List<ScenarioDiagnostic>()));

            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> reports, out string error), Is.True, error);

            string[] rows = reports["lines.csv"].TrimEnd('\n').Split('\n');
            Assert.That(rows, Has.Length.EqualTo(6));
            Assert.That(rows[1], Is.EqualTo("\"7\",\"\",\"\",\"\",\"\",\"SpeakerName\",\"~n.NAR\",\"\",\"NAR\",\"NAR\",\"\",\"\",\"\",\"Stable\""));
            Assert.That(rows[2], Is.EqualTo("\"7\",\"\",\"\",\"\",\"\",\"SpeakerName\",\"~n.SMITH\",\"\",\"SMITH\",\"Smith of {Town}\",\"\",\"\",\"\",\"Stable\""));
            Assert.That(rows[3], Does.Contain("\"Market\",").And.Contain("\"Dialogue\",\"1\",").And.Contain("\"Hello {Town}.\""));
            Assert.That(rows[4], Does.Contain("\"ChoiceLabel\",\"2\",").And.Contain("\"Buy\""));
            Assert.That(rows[5], Does.Contain("\"ChoiceReason\",\"3\",").And.Contain("\"Needs gold\""));
        }

        [Test]
        public void Reports_MixedSourcesAreDeterministicAndEscapeProse()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            ScenarioProjectIndexEntry text = Entry("ZText", ScenarioSourceKind.TextScenario,
                ScenarioTextParser.ParseDocument("@dialogue id:hello speaker:NAR text:\"Hello, \\\"friend\\\"\\nNext\"\n" +
                    "@choice id:leave label:\"Go home\" target:Asset", "ZText").Commands);
            ScenarioProjectIndexEntry asset = Entry("Asset", ScenarioSourceKind.SoScenario,
                new List<CommandBase> { new CommandTextDialogue { StableLineId = "reply", SpeakerId = "Alice", DialogueLine = "Welcome home" },
                    new CommandSetVariable { Assignments = { new VariableAssignment { VariableKey = "Flag", ValueKind = VariableValueKind.Bool, Value = "true" } } } });
            index.Entries.Add(text);
            index.Entries.Add(asset);
            index.ValidationInputs.Variables.Add("Flag", VariableType.Bool);
            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> first, out string error), Is.True, error);
            CultureInfo previous = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
                index.Entries.Reverse();
                Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> second, out error), Is.True, error);
                CollectionAssert.AreEqual(first, second);
            }
            finally { CultureInfo.CurrentCulture = previous; }
            Assert.That(first["lines.csv"], Does.Contain("\"Hello, \"\"friend\"\"\nNext\""));
            Assert.That(first["lines.csv"], Does.Contain("Welcome home"));
            Assert.That(first["script.md"], Does.Contain("[hello]"));
        }

        [Test]
        public void AssetDialogueWithoutStableId_UsesContentIdWithoutChangingAuthoredFields()
        {
            CommandTextDialogue dialogue = new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Draft" };
            ScenarioValidationResult validation = new ScenarioValidationResult();
            ScenarioValidationPass pass = new ScenarioValidationPass("AssetDraft", "Assets/AssetDraft.asset",
                validation, validation.References, new Dictionary<string, VariableType>(), new ScenarioCastFacts { CharacterIds = { "NAR" } });
            ScenarioProjectValidator.ValidateCommands(pass, new[] { dialogue }, null);
            Assert.That(validation.HasErrors, Is.False);
            Assert.That(dialogue.LineId, Does.StartWith(ScenarioTextIds.DialogueContentIdPrefix));
            Assert.That(dialogue.StableLineId, Is.Null);
        }

        [Test]
        public void AddStableAssetIds_PreservesGuidAndPublishesTheAssignedIdInReports()
        {
            const string root = "Assets/__AssetDialogueIdsTests";
            Assert.That(Directory.Exists(root), Is.False);
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            string originalSettings = EditorJsonUtility.ToJson(settings);
            string productionCatalog = settings.ScenarioDatabasePath;
            byte[] originalCatalog = File.ReadAllBytes(productionCatalog);
            try
            {
                AssetDatabase.CreateFolder("Assets", "__AssetDialogueIdsTests");
                AssetDatabase.CreateFolder(root, "Ids");
                SoScenario scenario = ScriptableObject.CreateInstance<SoScenario>();
                scenario.ScenarioId = "AssetDraft";
                scenario.Commands.Add(new CommandTextDialogue { SpeakerId = "NAR", DialogueLine = "Prepare this line" });
                scenario.Commands.Add(new CommandTextDialogue { StableLineId = "keep_existing", SpeakerId = "NAR", DialogueLine = "Keep this ID" });
                string path = root + "/AssetDraft.asset";
                AssetDatabase.CreateAsset(scenario, path);
                string guid = AssetDatabase.AssetPathToGUID(path);
                ScenarioDatabase catalog = ScriptableObject.CreateInstance<ScenarioDatabase>();
                AssetDatabase.CreateAsset(catalog, root + "/Catalog.asset");
                settings.SoScenariosRootPath = root;
                settings.TextScenariosRootPath = root;
                settings.ScenarioDatabasePath = root + "/Catalog.asset";
                int count = ScenarioStableIds.ChangeSaved(ScenarioStableIdAction.Add, new[] { path });
                Assert.That(count, Is.EqualTo(1));
                string error;
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                scenario = AssetDatabase.LoadAssetAtPath<SoScenario>(path);
                string assignedId = ((CommandTextDialogue)scenario.Commands[0]).LineId;
                Assert.That(assignedId, Is.Not.Null.And.Not.Empty);
                Assert.That(((CommandTextDialogue)scenario.Commands[1]).LineId, Is.EqualTo("keep_existing"));
                Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(guid));
                ScenarioValidationResult valid = new ScenarioValidationResult();
                ScenarioValidationPass pass = new ScenarioValidationPass(scenario.ScenarioId, path, valid,
                    valid.References, new Dictionary<string, VariableType>(), new ScenarioCastFacts { CharacterIds = { "NAR" } });
                ScenarioProjectValidator.ValidateCommands(pass, scenario.Commands, null);
                Assert.That(valid.HasErrors, Is.False, string.Join("\n", valid.Diagnostics));
                ScenarioProjectIndex index = new ScenarioProjectIndex();
                index.Entries.Add(Entry(scenario.ScenarioId, ScenarioSourceKind.SoScenario, scenario.Commands));
                Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> reports, out error), Is.True, error);
                Assert.That(reports["lines.csv"], Does.Contain(assignedId));
            }
            finally
            {
                EditorJsonUtility.FromJsonOverwrite(originalSettings, settings);
                AssetDatabase.DeleteAsset(root);
                ScenarioProjectIndex.Invalidate();
                Assert.That(File.ReadAllBytes(productionCatalog), Is.EqualTo(originalCatalog));
            }
        }

        [Test]
        public void Reports_AllowAutomaticIdsAndBlockContentErrorsWithoutPartialOutput()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(Entry("Legacy", ScenarioSourceKind.TextScenario,
                ScenarioTextParser.ParseDocument("NAR: No identity yet", "Legacy").Commands));
            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> files, out string error), Is.True, error);
            Assert.That(files["lines.csv"], Does.Contain(ScenarioTextIds.DialogueContentIdPrefix));
            index.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, "SCN-TARGET", "Missing target"));
            Assert.That(ScenarioProductionExport.TryGenerate(index, out files, out error), Is.False);
            Assert.That(files, Is.Null);
            Assert.That(error, Does.Contain("validation"));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProductionActions_RefuseUnsavedOrConflictingBuffers(bool conflict)
        {
            ScenarioTextEditBuffer buffer = ScriptableObject.CreateInstance<ScenarioTextEditBuffer>();
            _created.Add(buffer);
            buffer.Load("test-guid", "Assets/test.scn", "test", "NAR: Saved");
            if (conflict)
            {
                buffer.SetExternalConflict("NAR: External");
            }
            else
            {
                buffer.ApplyText("NAR: Unsaved");
            }

            string before = buffer.Text;
            Assert.That(ScenarioProductionExport.RequireSavedContent(out string error), Is.False);
            Assert.That(error, Does.Contain("unsaved scenario changes"));
            Assert.That(ScenarioProductionExport.TryExport(string.Empty, out error), Is.False);
            Assert.That(error, Does.Contain("unsaved scenario changes"));
            Assert.That(buffer.Text, Is.EqualTo(before));
        }

        [Test]
        public void VoiceReport_HasARowPerLineAndKeptVoiceSortedBySpeakerScenarioAndStep()
        {
            VoiceLibrary library = VoiceLibraryWith(("IntroGUIDE3", null), ("Intro.3", "Auto line."), ("Intro.8", "Old text."), ("Rain", null));
            library.AutoVoicing = true;
            library.NeverVoicedSpeakers.Add("NAR");
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(Entry("Intro", ScenarioSourceKind.SoScenario, new List<CommandBase>
            {
                new CommandVoice { Key = "IntroGUIDE3" }, Line("Command line."), Line("Auto line."), Line("Missing clip."),
                new CommandVoice { Key = "none" }, Line("Quiet."), Line("Narration.", "NAR"), Line("New text."),
                new CommandVoice { Key = "Rain", Keep = true },
            }));
            index.Entries.Add(Entry("Tavern", ScenarioSourceKind.TextScenario, ScenarioTextParser.ParseDocument("GUIDE: Hello there.", "Tavern").Commands));
            index.ValidationInputs.Voice = ScenarioVoiceFacts.Collect(library, VoiceCast());

            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> reports, out string error), Is.True, error);

            Assert.That(reports["voice.csv"].Split('\n'), Is.EqualTo(new[]
            {
                "format_version,scenario,path,step,source_line,speaker,voice_key,voicing,status,text,words",
                "\"7\",\"Intro\",\"Assets/Intro\",\"8\",\"\",\"\",\"Rain\",\"kept\",\"has clip\",\"\",\"0\"",
                "\"7\",\"Intro\",\"Assets/Intro\",\"1\",\"\",\"GUIDE\",\"IntroGUIDE3\",\"command\",\"has clip\",\"Command line.\",\"2\"",
                "\"7\",\"Intro\",\"Assets/Intro\",\"2\",\"\",\"GUIDE\",\"Intro.3\",\"auto\",\"has clip\",\"Auto line.\",\"2\"",
                "\"7\",\"Intro\",\"Assets/Intro\",\"3\",\"\",\"GUIDE\",\"Intro.4\",\"auto\",\"no clip\",\"Missing clip.\",\"2\"",
                "\"7\",\"Intro\",\"Assets/Intro\",\"5\",\"\",\"GUIDE\",\"\",\"silent\",\"not needed\",\"Quiet.\",\"1\"",
                "\"7\",\"Intro\",\"Assets/Intro\",\"7\",\"\",\"GUIDE\",\"Intro.8\",\"auto\",\"text changed\",\"New text.\",\"2\"",
                "\"7\",\"Tavern\",\"Assets/Tavern\",\"0\",\"1\",\"GUIDE\",\"Tavern.1\",\"auto\",\"no clip\",\"Hello there.\",\"2\"",
                "\"7\",\"Intro\",\"Assets/Intro\",\"6\",\"\",\"NAR\",\"Intro.7\",\"auto\",\"not needed\",\"Narration.\",\"1\"",
                string.Empty,
            }));
            Assert.That(reports["README.md"], Does.Contain("Format version: 7").And.Contain("voice.csv"));
        }

        [Test]
        public void VoiceReport_ListsALineWithNoKeyAsANewLineWhileAutovoicingIsOff()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(Entry("Intro", ScenarioSourceKind.SoScenario, new List<CommandBase> { Line("Hello.") }));
            index.ValidationInputs.Voice = ScenarioVoiceFacts.Collect(VoiceLibraryWith(), VoiceCast());

            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> reports, out string error), Is.True, error);

            Assert.That(reports["voice.csv"], Does.Contain("\"GUIDE\",\"\",\"not voiced\",\"new line\",\"Hello.\""));
        }

        [Test]
        public void VoiceReport_WithoutALibrary_HasEveryLineNotVoicedWithNoKey()
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.Entries.Add(Entry("Intro", ScenarioSourceKind.SoScenario, new List<CommandBase> { new CommandVoice { Key = "IntroGUIDE3" }, Line("Hello."), Line("Again.") }));

            Assert.That(ScenarioProductionExport.TryGenerate(index, out SortedDictionary<string, string> reports, out string error), Is.True, error);

            string[] rows = reports["voice.csv"].TrimEnd('\n').Split('\n');
            Assert.That(rows, Has.Length.EqualTo(3));
            Assert.That(rows[1], Does.Contain("\"IntroGUIDE3\",\"command\""));
            Assert.That(rows[2], Does.Contain("\"GUIDE\",\"\",\"not voiced\",\"new line\",\"Again.\""));
        }

        private VoiceLibrary VoiceLibraryWith(params (string Key, string LinkedText)[] entries)
        {
            VoiceLibrary library = ScriptableObject.CreateInstance<VoiceLibrary>();
            _created.Add(library);
            library.VoiceFolder = "Assets/NoVoiceFolderHere";
            foreach ((string key, string linkedText) in entries)
            {
                AudioClip clip = AudioClip.Create(key, 400, 1, 8000, false);
                _created.Add(clip);
                library.Entries.Add(new VoiceClipEntry { Key = key, Clip = clip, LinkedSpeakerId = linkedText == null ? null : "GUIDE", LinkedText = linkedText });
            }

            return library;
        }

        private CharacterCast VoiceCast()
        {
            CharacterCast cast = TestCharacterCasts.With(new CharacterRecord("GUIDE", "Guide"), new CharacterRecord("NAR", "Narrator"));
            _created.Add(cast);
            return cast;
        }

        private static CommandTextDialogue Line(string text, string speaker = "GUIDE") =>
            new CommandTextDialogue { SpeakerId = speaker, DialogueLine = text };

        private static ScenarioProjectIndexEntry Entry(string id, ScenarioSourceKind kind, IReadOnlyList<CommandBase> commands)
        {
            ScenarioTextAnalysis analysis = ScenarioSemanticAnalyzer.AnalyzeCommands(commands);
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry { ScenarioId = id, SourceKind = kind, AssetPath = "Assets/" + id };
            entry.Commands.AddRange(commands);
            entry.VariableUsages.AddRange(analysis.VariableUsages);
            return entry;
        }
    }
}