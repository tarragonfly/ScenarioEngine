using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

using UnityEditor;

using UnityEngine;
using UnityEngine.UIElements;

using Debug = UnityEngine.Debug;

namespace ScenarioEngine.Editor
{
    public static class ScenarioWorkspaceBench
    {
        public const string StressScenariosRoot = "Assets/GeneratedTestContent/StressScenarios";
        public const string TextRoot = StressScenariosRoot + "/Text";
        public const string AssetRoot = StressScenariosRoot + "/Asset";
        public const string CharactersRoot = StressScenariosRoot + "/Characters";
        public const string InvalidRoot = StressScenariosRoot + "/Invalid";
        public const string PresetPath = StressScenariosRoot + "/FixBlackboard.asset";

        private static bool s_measureOwnerForecast;
        private static int TextScenarioCount => s_measureOwnerForecast ? 1000 : 80;
        private static int AssetScenarioCount => s_measureOwnerForecast ? 500 : 10;
        private static int LongScenarioLines => s_measureOwnerForecast ? 500 : 2000;
        private static int CharacterCount => s_measureOwnerForecast ? 200 : 25;
        private static int VariableCount => s_measureOwnerForecast ? 300 : 40;
        private const string LongScenarioId = "FixLong";
        private static string LongScenarioPath => $"{TextRoot}/{LongScenarioId}{ScenarioImporter.DottedExtension}";

        [MenuItem("Tools/Scenario Engine/Stress Scenarios/Generate")]
        public static void Generate()
        {
            // Stress content made before the .scn rename no longer imports as scenarios, so start over.
            if (HasOldExtensionFiles()) Clear();
            CreateFolderWithParents(StressScenariosRoot);
            CreateFolderWithParents(TextRoot);
            CreateFolderWithParents(AssetRoot);
            // Validation refuses to scan anything unless every configured root exists.
            CreateFolderWithParents(CharactersRoot);
            CreateFolderWithParents(InvalidRoot + "/Text/A");
            CreateFolderWithParents(InvalidRoot + "/Text/B");
            CreateFolderWithParents(InvalidRoot + "/Asset");
            CreateFolderWithParents(InvalidRoot + "/Characters");
            for (int folder = 0; folder < 4; folder++) CreateFolderWithParents(TextRoot + "/Chapter" + folder);
            WriteCharactersAndPreset();
            GetOrCreate<ScenarioDatabase>(StressScenariosRoot + "/FixDatabase.asset");
            for (int index = 0; index < TextScenarioCount; index++)
                WriteTextScenario(index);
            WriteLongScenario();
            for (int index = 0; index < AssetScenarioCount; index++)
                WriteAssetScenario(index);
            WriteInvalidScenarios();
            AssetDatabase.Refresh();
            Debug.Log($"[ScenarioWorkspaceBench] Generated {TextScenarioCount + 1} text and " +
                      $"{AssetScenarioCount} asset scenarios under '{StressScenariosRoot}'.");
        }

        [MenuItem("Tools/Scenario Engine/Stress Scenarios/Clear")]
        public static void Clear()
        {
            ScenarioProjectIndex.Invalidate();
            if (AssetDatabase.IsValidFolder(StressScenariosRoot)) AssetDatabase.DeleteAsset(StressScenariosRoot);
            else if (Directory.Exists(StressScenariosRoot)) Directory.Delete(StressScenariosRoot, true);
            AssetDatabase.Refresh();
            Debug.Log("[ScenarioWorkspaceBench] Stress scenarios cleared.");
        }

        public static void MeasureFromCommandLine()
        {
            bool existed = Directory.Exists(StressScenariosRoot);
            try
            {
                Generate();
                Directory.CreateDirectory("Logs");
                File.WriteAllText("Logs/stress-scenario-measurements.txt", Measure(), new UTF8Encoding(false));
            }
            finally
            {
                if (!existed) Clear();
            }
        }

        /// <summary>Measures the owner's October 17 forecast without replacing existing stress scenarios.</summary>
        public static void MeasureOwnerForecastFromCommandLine()
        {
            if (Directory.Exists(StressScenariosRoot) || File.Exists(StressScenariosRoot) || File.Exists(StressScenariosRoot + ".meta"))
                throw new IOException("Existing stress scenarios must be inspected before forecast measurement.");
            string run = "Logs/NarrativeScale/" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            Directory.CreateDirectory(run);
            s_measureOwnerForecast = true;
            try
            {
                Generate();
                File.WriteAllText(run + "/measurements.txt", Measure(), new UTF8Encoding(false));
            }
            finally
            {
                try { Clear(); }
                finally { s_measureOwnerForecast = false; }
            }
        }

        [MenuItem("Tools/Scenario Engine/Stress Scenarios/Measure")]
        public static string Measure()
        {
            if (!Directory.Exists(TextRoot) || HasOldExtensionFiles()) Generate();

            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            string savedSettings = EditorJsonUtility.ToJson(settings);
            List<string> report = new List<string>
            {
                $"Machine: {SystemInfo.processorType}, {SystemInfo.processorCount} cores, " +
                $"{SystemInfo.systemMemorySize} MB, {SystemInfo.graphicsDeviceName}, {SystemInfo.operatingSystem}",
                $"Unity: {Application.unityVersion}",
                $"Stress scenarios: {TextScenarioCount} text + {AssetScenarioCount} asset scenarios, " +
                $"one {LongScenarioLines}-line scenario, prose and IDs prefixed 'Fix'",
                $"Profile: {(s_measureOwnerForecast ? "owner forecast, 20-50 commands, choice every 20 scripts, 1-2 exits, synthetic asset density and unique prose" : "historical stress distribution")}; " +
                $"{CharacterCount} characters, {VariableCount} typed variables. Cold/warm labels require separate observation.",
            };

            try
            {
                using (ScenarioBuildValidator.SuppressResourceAndBindingValidationForGeneratedContent())
                {
                    ConfigureStressScenarios(false);
                    ScenarioProjectIndex.Invalidate();

                    ScenarioEditorWindow window = null;
                    try
                    {
                        window = MeasureWindowOpen(report);
                        ScenarioProjectIndex index = ScenarioProjectIndex.Refresh();
                        report.Add($"Index entries scanned: {index.Entries.Count}");
                        if (index.Entries.Count != TextScenarioCount + AssetScenarioCount + 1 ||
                            ScenarioDiagnostic.AnyErrors(index.Diagnostics))
                            throw new InvalidOperationException("The clean stress scenarios are incomplete or invalid: " +
                                string.Join("\n", index.Diagnostics));

                        MeasureSearch(report, index);
                        MeasureLongScenarioRebuild(report, window);
                    }
                    finally
                    {
                        if (window != null) UnityEngine.Object.DestroyImmediate(window);
                    }

                    MeasureIndexRefresh(report);
                    MeasureFullValidation(report);
                    report.Add(Time("Automatic quick refresh, unchanged imported content", 5,
                        () => ScenarioProjectIndex.QuickRefresh()));
                    MeasureAutomaticImportRefresh(report);
                    MeasureSaveAndImport(report);
                    ConfigureStressScenarios(true);
                    report.Add(Time("Invalid stress scenario diagnostic refresh", 5, () => ScenarioProjectIndex.Refresh()));
                    report.Add($"Invalid stress scenario diagnostics: {ScenarioProjectIndex.Current.Diagnostics.Count}");
                }
            }
            finally
            {
                EditorJsonUtility.FromJsonOverwrite(savedSettings, settings);
                ScenarioProjectIndex.Invalidate();
            }

            string result = string.Join("\n", report);
            Debug.Log("[ScenarioWorkspaceBench] Measurements:\n" + result);
            return result;
        }

        private static ScenarioEditorWindow MeasureWindowOpen(List<string> report)
        {
            ScenarioEditorWindow window = null;
            report.Add(Time("Opening the scenario editor window (build + first index + views)", 3, () =>
            {
                if (window != null) UnityEngine.Object.DestroyImmediate(window);
                window = ScriptableObject.CreateInstance<ScenarioEditorWindow>();
                window.CreateGUI();
            }));
            return window;
        }

        private static void MeasureIndexRefresh(List<string> report)
        {
            report.Add(Time("Project index and validation refresh", 5,
                () => ScenarioProjectIndex.Refresh()));
        }

        private static void MeasureFullValidation(List<string> report)
        {
            ScenarioValidationResult validation = null;
            report.Add(Time("Full validation and database update, as Play Mode entry runs it", 3,
                () => validation = ScenarioBuildValidator.ValidateProject(updateDatabase: true)));
            if (validation.HasErrors)
                throw new InvalidOperationException("Full validation of the clean stress scenarios reported errors:\n" +
                    string.Join("\n", validation.Diagnostics));
        }

        private static void MeasureSearch(List<string> report, ScenarioProjectIndex index)
        {
            report.Add(Time("Search broad query 'FixNeedle' (truncates at 250)", 5,
                () => ScenarioSearch.Search("FixNeedle", index, null)));
            report.Add(Time("Search specific query 'FixNeedleFixText042'", 5,
                () => ScenarioSearch.Search("FixNeedleFixText042", index, null)));
        }

        private static void MeasureLongScenarioRebuild(List<string> report, ScenarioEditorWindow window)
        {
            string path = LongScenarioPath;
            string text = File.ReadAllText(path);
            report.Add(Time($"Parse and analyze the {LongScenarioLines}-line scenario", 5, () =>
            {
                ScenarioTextDocument document = ScenarioTextParser.ParseDocument(text, LongScenarioId);
                ScenarioSemanticAnalyzer.AnalyzeCommands(document.Commands);
            }));
            report.Add(Time($"Select and rebuild the {LongScenarioLines}-line scenario (cards + views)", 2,
                () =>
                {
                    window.SelectScenario(LongScenarioId);
                    window.RebuildCommandArea();
                }));
        }

        private static void MeasureSaveAndImport(List<string> report)
        {
            string path = TextPath(0);
            string original = File.ReadAllText(path);
            ScenarioTextFileStore store = ScenarioTextFileStore.Current;
            try
            {
                report.Add(Time("Save and import a text scenario", 3, () =>
                {
                    store.WriteTextAtomic(path, original + "// Fix save timing line\n");
                    store.ImportAsset(path);
                }));
            }
            finally
            {
                store.WriteTextAtomic(path, original);
                store.ImportAsset(path);
            }
        }

        private static void MeasureAutomaticImportRefresh(List<string> report)
        {
            string path = TextPath(0);
            string original = File.ReadAllText(path);
            int editCount = 0;
            try
            {
                report.Add(Time("External file save/import plus quick refresh, content IDs calculated", 3, () =>
                {
                    File.WriteAllText(path, original + "// Fix refresh timing " + (++editCount), new UTF8Encoding(false));
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                    ScenarioProjectIndex index = ScenarioProjectIndex.QuickRefresh();
                    if (!index.TryGetEntry(Path.GetFileNameWithoutExtension(path), out ScenarioProjectIndexEntry entry) ||
                        entry.SourceText != File.ReadAllText(path) || !ScenarioTextIds.Validate(entry.Commands, out _))
                        throw new InvalidOperationException("The imported source and its calculated IDs must be current.");
                }));
            }
            finally
            {
                File.WriteAllText(path, original, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
        }

        private static string Time(string label, int iterations, Action action)
        {
            List<double> samples = new List<double>();
            for (int iteration = 0; iteration < iterations; iteration++)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                action();
                stopwatch.Stop();
                samples.Add(stopwatch.Elapsed.TotalMilliseconds);
            }

            samples.Sort();
            double median = samples[samples.Count / 2];
            double worst = samples[samples.Count - 1];
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: median {1:F1} ms, worst {2:F1} ms ({3} runs)", label, median, worst, iterations);
        }

        /// <summary>
        /// Opens the scenario editor window at a given size for a rendered layout check. Pair with
        /// ReadLayoutProbe after a repaint: layout resolves on the editor's next update.
        /// </summary>
        public static void OpenLayoutProbe(float width, float height)
        {
            ScenarioEditorWindow window = EditorWindow.GetWindow<ScenarioEditorWindow>();
            window.minSize = new Vector2(960f, 580f);
            window.position = new Rect(80f, 80f, width, height);
        }

        /// <summary>Reads the resolved bounds of the three workspace panes and closes the window.</summary>
        public static string ReadLayoutProbe()
        {
            ScenarioEditorWindow window = EditorWindow.GetWindow<ScenarioEditorWindow>();
            List<string> report = new List<string>
            {
                $"Window: {window.position.width:F0}x{window.position.height:F0}",
            };
            float contentRight = 0f;
            string[] headers = { "Scenarios", "Commands", "Search, References And Diagnostics" };
            float[] minimums = { 180f, 300f, 220f };
            bool fits = true;
            for (int headerIndex = 0; headerIndex < headers.Length; headerIndex++)
            {
                VisualElement pane = FindPane(window.rootVisualElement, headers[headerIndex]);
                if (pane == null)
                {
                    report.Add($"{headers[headerIndex]}: NOT FOUND");
                    fits = false;
                    continue;
                }

                Rect rect = pane.layout;
                float resolvedWidth = rect.width > 0f ? rect.width : pane.resolvedStyle.width;
                float resolvedHeight = rect.height > 0f ? rect.height : pane.resolvedStyle.height;
                float resolvedX = rect.x > 0f ? rect.x : pane.resolvedStyle.left;
                contentRight = Mathf.Max(contentRight, resolvedX + resolvedWidth);
                bool ok = resolvedWidth >= minimums[headerIndex] - 1f && resolvedHeight > 0f &&
                          !float.IsNaN(resolvedWidth) && !float.IsNaN(resolvedHeight);
                fits &= ok;
                report.Add($"{headers[headerIndex]}: x={resolvedX:F0} w={resolvedWidth:F0} h={resolvedHeight:F0} " +
                           $"(min {minimums[headerIndex]:F0}) {(ok ? "OK" : "FAIL")}");
            }

            fits &= contentRight <= window.position.width + 1f;
            report.Add($"Panes end at x={contentRight:F0} of {window.position.width:F0}: " +
                       $"{(fits ? "layout fits" : "LAYOUT DOES NOT FIT")}");
            window.Close();
            return string.Join("\n", report);
        }

        private static VisualElement FindPane(VisualElement root, string headerText)
        {
            List<Label> labels = root.Query<Label>().ToList();
            for (int labelIndex = 0; labelIndex < labels.Count; labelIndex++)
            {
                if (string.Equals(labels[labelIndex].text, headerText, StringComparison.Ordinal))
                    return labels[labelIndex].parent;
            }

            return null;
        }

        private static void WriteTextScenario(int index)
        {
            File.WriteAllText(TextPath(index), BuildTextScenarioBody(index), new UTF8Encoding(false));
        }

        // Only the clean set counts: the invalid set keeps one .scenario file on purpose for SCN-OLD-EXTENSION.
        private static bool HasOldExtensionFiles()
        {
            return Directory.Exists(TextRoot) &&
                   Directory.GetFiles(TextRoot, "*" + ScenarioImporter.OldDottedExtension, SearchOption.AllDirectories).Length > 0;
        }

        private static string TextPath(int index) => $"{TextRoot}/Chapter{index % 4}/FixText{index:D3}{ScenarioImporter.DottedExtension}";

        private static void WriteLongScenario()
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("// Fix deliberately long stress scenario.");
            for (int lineIndex = 0; lineIndex < LongScenarioLines - 2; lineIndex++)
            {
                builder.AppendLine(lineIndex % 5 == 0 ? $"// Fix comment {lineIndex}." :
                    $"FixSpeaker{lineIndex % (CharacterCount - 1):D2}: Fix prose FixNeedle long line {lineIndex}.");
            }

            builder.AppendLine("@log msg:\"Fix long scenario end\"");
            File.WriteAllText(LongScenarioPath, builder.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// Builds synthetic source for the selected stress or owner-forecast profile.
        /// Terminal leaves keep it acyclic; the two cycles live in the invalid set.
        /// </summary>
        private static string BuildTextScenarioBody(int index)
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine($"// Fix stress scenario {index}.");
            foreach (CommandBase command in BuildCommands(index, index >= TextScenarioCount - (s_measureOwnerForecast ? 2 : 4)))
            {
                if (!ScenarioCommandTextFormatter.TryFormat(command, out string text))
                    throw new InvalidOperationException("Cannot format stress scenario command " + command.GetType().Name);
                builder.AppendLine(text);
            }
            return builder.ToString();
        }

        private static List<CommandBase> BuildCommands(int index, bool terminal)
        {
            if (s_measureOwnerForecast) return BuildForecastCommands(index, terminal);
            List<CommandBase> commands = new List<CommandBase>();
            for (int line = 0; line < 28; line++)
            {
                commands.Add(new CommandTextDialogue
                {
                    StableLineId = $"FixLine{line:D2}",
                    SpeakerId = $"FixSpeaker{(index + line) % 24:D2}",
                    DialogueLine = $"Fix prose FixNeedle FixNeedleFixText{index:D3} line {line}.",
                });
                if (line < 4)
                {
                    commands.Add(new CommandSetVariable
                    {
                        Assignments = { FixAssignment($"FixVariable{index % 10 * 4 + line:D2}", (VariableType)line) },
                    });
                }
                if (!terminal && line % 5 == 0 && line < 25)
                {
                    CommandChoice choice = new CommandChoice();
                    for (int option = 0; option < 2 + index % 3; option++)
                        choice.Choices.Add(new ChoiceEntry
                        {
                            ChoiceId = $"FixChoice{line}_{option}",
                            Label = $"Fix option {line}.{option}",
                            TargetType = ScenarioTargetType.TextScenario,
                            TextScenarioId = $"FixText{76 + option:D3}",
                        });
                    commands.Add(choice);
                }
            }
            if (!terminal)
            {
                commands.Insert(0, new CommandNestTextScenario { TargetTextScenarioId = "FixText076" });
                commands.Insert(1, new CommandNestTextScenario { TargetTextScenarioId = "FixText077" });
                commands.Add(new CommandGoToTextScenario { TargetTextScenarioId = "FixText078" });
            }
            return commands;
        }

        /// <summary>One fixed value per type, so each FixVariable key always gets the same type.</summary>
        private static VariableAssignment FixAssignment(string key, VariableType type)
        {
            switch (type)
            {
                case VariableType.Bool:
                    return new VariableAssignment { VariableKey = key, ValueKind = VariableValueKind.Bool, Value = "true" };
                case VariableType.String:
                    return new VariableAssignment { VariableKey = key, ValueKind = VariableValueKind.String, Value = "Fix value" };
                case VariableType.Float:
                    return new VariableAssignment { VariableKey = key, ValueKind = VariableValueKind.Float, Value = "2.5" };
                default:
                    return new VariableAssignment { VariableKey = key, ValueKind = VariableValueKind.Int, Value = "2" };
            }
        }

        private static List<CommandBase> BuildForecastCommands(int index, bool terminal)
        {
            int count = 20 + index % 31;
            List<CommandBase> commands = new List<CommandBase>();
            for (int variable = 0; variable < 4; variable++)
                commands.Add(new CommandSetVariable
                {
                    Assignments = { FixAssignment($"FixVariable{(index % (VariableCount / 4)) * 4 + variable:D2}", (VariableType)variable) },
                });
            while (commands.Count < count - (terminal ? 0 : 1))
                commands.Add(new CommandTextDialogue
                {
                    StableLineId = $"FixLine{commands.Count:D2}",
                    SpeakerId = $"FixSpeaker{(index + commands.Count) % (CharacterCount - 1):D2}",
                    DialogueLine = $"Fix prose FixNeedle FixNeedleFixText{index:D3} line {commands.Count}.",
                });
            if (!terminal && index % 20 == 0)
            {
                CommandChoice choice = new CommandChoice();
                for (int option = 0; option < 2; option++)
                    choice.Choices.Add(new ChoiceEntry
                    {
                        ChoiceId = $"FixChoice{option}", Label = $"Fix option {option}",
                        TargetType = ScenarioTargetType.TextScenario,
                        TextScenarioId = $"FixText{TextScenarioCount - 2 + option:D3}",
                    });
                commands.Add(choice);
            }
            else if (!terminal)
                commands.Add(new CommandGoToTextScenario { TargetTextScenarioId = $"FixText{TextScenarioCount - 2 + index % 2:D3}" });
            return commands;
        }

        private static void WriteAssetScenario(int index)
        {
            string path = $"{AssetRoot}/FixAsset{index:D3}.asset";
            SoScenario scenario = GetOrCreate<SoScenario>(path);
            scenario.ScenarioId = $"FixAsset{index:D3}";
            scenario.Commands.Clear();
            scenario.Commands.AddRange(BuildCommands(index, false));
            EditorUtility.SetDirty(scenario);
            AssetDatabase.SaveAssetIfDirty(scenario);
        }

        private static T GetOrCreate<T>(string path) where T : ScriptableObject
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static void WriteCharactersAndPreset()
        {
            WriteCharacters($"{CharactersRoot}/FixCharacters.asset", withDuplicate: false);
            WriteCharacters($"{InvalidRoot}/Characters/FixCharacters.asset", withDuplicate: true);
            ScenarioBlackboardPreset preset = GetOrCreate<ScenarioBlackboardPreset>(PresetPath);
            preset.Entries.Clear();
            for (int index = 0; index < VariableCount; index++)
                preset.Entries.Add(new BlackboardPresetEntry
                {
                    Key = $"FixVariable{index:D2}",
                    Type = (VariableType)(index % 4),
                    StringValue = "Fix default",
                });
            EditorUtility.SetDirty(preset);
            AssetDatabase.SaveAssetIfDirty(preset);
        }

        private static void WriteCharacters(string path, bool withDuplicate)
        {
            AssetDatabase.DeleteAsset(path);
            CharacterCast cast = ScriptableObject.CreateInstance<CharacterCast>();
            for (int index = 0; index < CharacterCount; index++)
                cast.Add(new CharacterRecord($"FIXSPEAKER{index:D2}", $"Fix Speaker {index}"));
            if (withDuplicate) cast.Add(new CharacterRecord("FIXSPEAKER00", "Fix Duplicate"));
            AssetDatabase.CreateAsset(cast, path);
            AssetDatabase.SaveAssetIfDirty(cast);
        }

        private static void WriteInvalidScenarios()
        {
            string root = InvalidRoot + "/Text/";
            File.WriteAllText(root + "FixMissing" + ScenarioImporter.DottedExtension,
                "FixUnknown: Fix unknown speaker\n@set FixMixed=true; FixMixed=5\n@goto FixAbsent\n", new UTF8Encoding(false));
            File.WriteAllText(root + "A/FixDuplicate" + ScenarioImporter.DottedExtension, "@log msg:Fix\n", new UTF8Encoding(false));
            File.WriteAllText(root + "B/FixDuplicate" + ScenarioImporter.DottedExtension, "@log msg:Fix\n", new UTF8Encoding(false));
            File.WriteAllText(root + "FixCycleA" + ScenarioImporter.DottedExtension, "@nest FixCycleB\n", new UTF8Encoding(false));
            File.WriteAllText(root + "FixCycleB" + ScenarioImporter.DottedExtension, "@goto FixCycleA\n", new UTF8Encoding(false));
            File.WriteAllText(root + "FixSelf" + ScenarioImporter.DottedExtension, "@nest FixSelf\n", new UTF8Encoding(false));
            File.WriteAllText(root + "FixHub" + ScenarioImporter.DottedExtension, "@goto FixTopic\n", new UTF8Encoding(false));
            File.WriteAllText(root + "FixTopic" + ScenarioImporter.DottedExtension, "@goto FixHub\n", new UTF8Encoding(false));
            File.WriteAllText(root + "FixOldExtension" + ScenarioImporter.OldDottedExtension, "@log msg:Fix\n", new UTF8Encoding(false));
        }

        internal static T WithStressScenarios<T>(bool invalid, Func<T> action)
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            string saved = EditorJsonUtility.ToJson(settings);
            try
            {
                ConfigureStressScenarios(invalid);
                using (ScenarioBuildValidator.SuppressResourceAndBindingValidationForGeneratedContent())
                {
                    return action();
                }
            }
            finally
            {
                EditorJsonUtility.FromJsonOverwrite(saved, settings);
                ScenarioProjectIndex.Invalidate();
            }
        }

        private static void ConfigureStressScenarios(bool invalid)
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            string root = invalid ? InvalidRoot : StressScenariosRoot;
            settings.SoScenariosRootPath = root + "/Asset";
            settings.TextScenariosRootPath = root + "/Text";
            settings.CharactersAssetPath = root + "/Characters/FixCharacters.asset";
            settings.ScenarioDatabasePath = StressScenariosRoot + "/FixDatabase.asset";
            settings.BlackboardPresetPath = PresetPath;
            ScenarioProjectIndex.Invalidate();
        }

        private static void CreateFolderWithParents(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "Assets";
            string folderName = Path.GetFileName(path);
            if (!AssetDatabase.IsValidFolder(parent)) CreateFolderWithParents(parent);
            AssetDatabase.CreateFolder(parent, folderName);
        }
    }
}