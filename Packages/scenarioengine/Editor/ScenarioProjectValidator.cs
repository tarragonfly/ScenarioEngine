using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using UnityEditor;
using UnityEngine;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Project-wide rule inputs cached between project refreshes so editor keystrokes
    /// never rescan every asset. Built once per <see cref="ScenarioProjectValidator.Validate"/> run.
    /// </summary>
    public sealed class ScenarioProjectInputs
    {
        /// <summary>Variables declared by the blackboard preset.</summary>
        public readonly Dictionary<string, VariableType> Variables =
            new Dictionary<string, VariableType>(StringComparer.Ordinal);
        /// <summary>Variables introduced by scenario assignments, with their inferred type. Conflicting keys are left out.</summary>
        public readonly SortedDictionary<string, VariableType> InferredVariables =
            new SortedDictionary<string, VariableType>(StringComparer.Ordinal);

        /// <summary>Preset type, then inferred type; null when the project never declares or sets the key.</summary>
        public VariableType? GetVariableType(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (Variables.TryGetValue(key, out VariableType presetType)) return presetType;
            return InferredVariables.TryGetValue(key, out VariableType inferredType) ? inferredType : null;
        }
        public readonly ScenarioCastFacts Cast = new ScenarioCastFacts();
        internal ScenarioVoiceFacts Voice = ScenarioVoiceFacts.Empty;
        // Exact case on purpose. The runtime ScenarioDatabase lookup is case-sensitive, so @goto market fails when only Market exists.
        public readonly Dictionary<string, ScenarioSourceKind> KnownIds =
            new Dictionary<string, ScenarioSourceKind>(StringComparer.Ordinal);

        public bool ContainsTarget(string targetId, string requiredKind)
        {
            return ContainsTarget(targetId, requiredKind, null, ScenarioSourceKind.TextScenario);
        }

        public bool ContainsTarget(string targetId, string requiredKind, string selfId, ScenarioSourceKind selfKind)
        {
            if (string.IsNullOrWhiteSpace(targetId)) return false;
            ScenarioSourceKind kind;
            if (string.Equals(targetId, selfId, StringComparison.Ordinal)) kind = selfKind;
            else if (!KnownIds.TryGetValue(targetId, out kind)) return false;
            if (string.Equals(requiredKind, "any", StringComparison.Ordinal)) return true;
            return string.Equals(requiredKind, "so", StringComparison.Ordinal)
                ? kind == ScenarioSourceKind.SoScenario
                : kind == ScenarioSourceKind.TextScenario;
        }
    }

    /// <summary>
    /// Editor-only semantic results for one working buffer revision. Separate from
    /// generated database updates; content diagnostics describe the open text while
    /// graph diagnostics describe the reference overlay over saved project edges.
    /// </summary>
    public sealed class ScenarioWorkingBufferValidation
    {
        /// <summary>Parser and command/schema/speaker rules for the open buffer revision.</summary>
        public readonly List<ScenarioDiagnostic> ContentDiagnostics = new List<ScenarioDiagnostic>();
        /// <summary>Target resolution for edges originating from the open buffer.</summary>
        public readonly List<ScenarioDiagnostic> BufferReferenceDiagnostics = new List<ScenarioDiagnostic>();
        /// <summary>Cycles and nesting depth recomputed over the working-buffer overlay.</summary>
        public readonly List<ScenarioDiagnostic> OverlayGraphDiagnostics = new List<ScenarioDiagnostic>();
        /// <summary>Edges originating from the open buffer, replacing its saved edges.</summary>
        public readonly List<ScenarioReference> References = new List<ScenarioReference>();
        public bool HasErrors;
    }

    public sealed class ScenarioValidationResult
    {
        internal bool IsQuickCheck;
        internal bool HasCompleteScenarioList;
        public readonly List<ScenarioDiagnostic> Diagnostics = new List<ScenarioDiagnostic>();
        public readonly List<ScenarioReference> References = new List<ScenarioReference>();
        public readonly SortedDictionary<string, SoScenario> SoScenarios =
            new SortedDictionary<string, SoScenario>(StringComparer.Ordinal);
        public readonly SortedDictionary<string, TextAsset> TextScenarios =
            new SortedDictionary<string, TextAsset>(StringComparer.Ordinal);
        public readonly ScenarioProjectInputs Inputs = new ScenarioProjectInputs();
        public readonly Dictionary<string, ScenarioTextAnalysis> TextAnalyses = new Dictionary<string, ScenarioTextAnalysis>();
        public readonly Dictionary<string, ScenarioTextAnalysis> SoAnalyses = new Dictionary<string, ScenarioTextAnalysis>();

        public bool HasErrors => ScenarioDiagnostic.AnyErrors(Diagnostics);

        public void SortDiagnostics()
        {
            Diagnostics.Sort(static (left, right) =>
            {
                int comparison = string.Compare(left.AssetPath, right.AssetPath, StringComparison.Ordinal);
                if (comparison != 0) return comparison;
                comparison = left.Line.CompareTo(right.Line);
                if (comparison != 0) return comparison;
                comparison = left.CommandIndex.CompareTo(right.CommandIndex);
                if (comparison != 0) return comparison;
                return string.Compare(left.Code, right.Code, StringComparison.Ordinal);
            });
        }
    }

    public sealed class ScenarioReference
    {
        public string SourceId;
        public string TargetId;
        public string RequiredKind;
        public string EdgeKind;
        public string Label;
        public ScenarioDiagnostic Location;
    }

    internal sealed class ScenarioValidationPass
    {
        public readonly string ScenarioId;
        public readonly string AssetPath;
        public readonly ScenarioValidationResult Result;
        public readonly List<ScenarioReference> References;
        public readonly Dictionary<string, VariableType> Variables;
        public readonly ScenarioCastFacts Cast;
        public readonly ScenarioVoiceFacts Voice;
        public int Line;
        public int Index = -1;

        /// <summary>Reports an error on the command being checked.</summary>
        public void Report(string code, string message)
        {
            Result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, code, message, AssetPath, Line, Index));
        }

        public ScenarioValidationPass(string scenarioId, string assetPath, ScenarioValidationResult result,
            List<ScenarioReference> references, Dictionary<string, VariableType> variables, ScenarioCastFacts cast,
            ScenarioVoiceFacts voice = null)
        {
            ScenarioId = scenarioId;
            AssetPath = assetPath;
            Result = result;
            References = references;
            Variables = variables;
            Cast = cast;
            Voice = voice;
        }
    }

    public static class ScenarioProjectValidator
    {
        internal sealed class CachedScenarioCheck
        {
            public string Fingerprint;
            public ScenarioTextAnalysis Analysis;
            public ScenarioValidationResult Content;
        }

        /// <summary>
        /// One sweep over every saved scenario asset: the result and claimed ids being
        /// collected, the project rules commands are checked against, and the optional
        /// quick-check cache with the rules hash its fingerprints depend on.
        /// </summary>
        private sealed class ScenarioProjectScan
        {
            public readonly ScenarioValidationResult Result;
            public readonly Dictionary<string, string> KnownIds;
            public readonly Dictionary<string, VariableType> Variables;
            public readonly ScenarioCastFacts Cast;
            public readonly ScenarioVoiceFacts Voice;
            public readonly Dictionary<string, CachedScenarioCheck> CachedChecks;
            public readonly string RulesHash;

            public ScenarioProjectScan(ScenarioValidationResult result, Dictionary<string, string> knownIds,
                Dictionary<string, VariableType> variables, ScenarioCastFacts cast, ScenarioVoiceFacts voice,
                Dictionary<string, CachedScenarioCheck> cachedChecks, string rulesHash)
            {
                Result = result;
                KnownIds = knownIds;
                Variables = variables;
                Cast = cast;
                Voice = voice;
                CachedChecks = cachedChecks;
                RulesHash = rulesHash;
            }
        }

        public static ScenarioValidationResult Validate()
        {
            return Validate(null);
        }

        internal static ScenarioValidationResult RunQuickCheck(Dictionary<string, CachedScenarioCheck> cache)
        {
            return Validate(cache);
        }

        private static ScenarioValidationResult Validate(Dictionary<string, CachedScenarioCheck> cache)
        {
            if (cache == null) ScenarioBuildValidator.BeginProjectValidation();
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            ScenarioValidationResult result = new ScenarioValidationResult();
            result.IsQuickCheck = cache != null;
            if (File.Exists(ScenarioRename.RecoveryPath))
                AddDiagnostic(result.Diagnostics, "SCN-RENAME-RECOVERY",
                    "An interrupted scenario rename blocks publication. Use Tools > Scenario Engine > Recover Interrupted Rename. Backup and affected files: " + ScenarioRename.RecoveryPath,
                    ScenarioRename.RecoveryPath, 0, -1);
            ValidateRoots(settings, result);
            bool rootsFailed = result.HasErrors;

            Dictionary<string, VariableType> variables = LoadVariableSchema(settings, result);
            ScenarioCastFacts cast = ScenarioCastFacts.Collect(ScenarioCharacterCatalog.LoadCast(), settings.CharactersAssetPath,
                result.Diagnostics);
            ScenarioVoiceFacts voice = ScenarioVoiceFacts.CollectForProject();
            CopyProjectInputs(result, variables, cast);
            result.Inputs.Voice = voice;
            if (rootsFailed)
            {
                result.SortDiagnostics();
                return result;
            }

            result.HasCompleteScenarioList = true;
            Dictionary<string, string> knownIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string rulesHash = null;
            if (cache != null)
            {
                System.Text.StringBuilder rules = new System.Text.StringBuilder();
                foreach (KeyValuePair<string, VariableType> variable in variables.OrderBy(item => item.Key, StringComparer.Ordinal))
                    rules.Append(variable.Key).Append(':').Append((int)variable.Value).Append('\n');
                cast.AppendRulesText(rules);
                voice.AppendRulesText(rules);
                rulesHash = ScenarioContentHash.Calculate(rules.ToString());
            }
            ScenarioProjectScan scan = new ScenarioProjectScan(result, knownIds, variables, cast, voice, cache, rulesHash);
            CollectSoScenarios(settings, scan);
            CollectTextScenarios(settings, scan);
            ScenarioVoiceValidator.ValidateProject(result, voice, VoiceProjectScenarios(result));

            CopyKnownIds(result);
            ReportMissingTargets(result.References, result.Diagnostics, result.Inputs.ContainsTarget);
            ValidateCycles(result, result.References);
            ScenarioVariableCatalog.Validate(result, variables, settings.CharactersAssetPath, cast.DisplayNamePlaceholders);
            if (cache == null) ScenarioBuildValidator.ValidateProjectBindings(result);
            result.SortDiagnostics();
            return result;
        }

        /// <summary>
        /// Validates one working buffer revision using cached project inputs. Reuses the same
        /// command, schema, speaker, and reference rules as project validation, and never
        /// touches the generated database.
        /// </summary>
        public static ScenarioWorkingBufferValidation ValidateWorkingBuffer(string scenarioId, string assetPath,
            IReadOnlyList<CommandBase> commands, IReadOnlyList<ScenarioDiagnostic> parseDiagnostics,
            ScenarioProjectInputs inputs, IReadOnlyList<ScenarioReference> otherReferences)
        {
            ScenarioWorkingBufferValidation validation = new ScenarioWorkingBufferValidation();
            ScenarioProjectInputs projectInputs = inputs ?? new ScenarioProjectInputs();
            if (parseDiagnostics != null)
            {
                for (int diagnosticIndex = 0; diagnosticIndex < parseDiagnostics.Count; diagnosticIndex++)
                    validation.ContentDiagnostics.Add(parseDiagnostics[diagnosticIndex]);
            }

            ScenarioValidationResult commandValidation = new ScenarioValidationResult();
            List<ScenarioReference> bufferReferences = new List<ScenarioReference>();
            if (commands != null)
            {
                ScenarioValidationPass pass = new ScenarioValidationPass(scenarioId, assetPath, commandValidation,
                    bufferReferences, projectInputs.Variables, projectInputs.Cast, projectInputs.Voice);
                ValidateCommands(pass, commands, null);
            }
            validation.ContentDiagnostics.AddRange(commandValidation.Diagnostics);
            validation.References.AddRange(bufferReferences);

            ReportMissingTargets(bufferReferences, validation.BufferReferenceDiagnostics,
                (targetId, kind) => projectInputs.ContainsTarget(targetId, kind, scenarioId, ScenarioSourceKind.TextScenario));
            ValidateOverlayGraph(validation, scenarioId, otherReferences, bufferReferences);

            validation.HasErrors = ScenarioDiagnostic.AnyErrors(validation.ContentDiagnostics) ||
                                   ScenarioDiagnostic.AnyErrors(validation.BufferReferenceDiagnostics) ||
                                   ScenarioDiagnostic.AnyErrors(validation.OverlayGraphDiagnostics);
            return validation;
        }

        /// <summary>Reports every reference with an empty target or one that <paramref name="targetExists"/> does not know, at the referencing command.</summary>
        private static void ReportMissingTargets(List<ScenarioReference> references, List<ScenarioDiagnostic> diagnostics,
            Func<string, string, bool> targetExists)
        {
            for (int i = 0; i < references.Count; i++)
            {
                ScenarioReference reference = references[i];
                ScenarioDiagnostic at = reference.Location;
                if (string.IsNullOrWhiteSpace(reference.TargetId))
                    AddDiagnostic(diagnostics, "SCN-TARGET-EMPTY", "Scenario target is required.", at.AssetPath, at.Line, at.CommandIndex);
                else if (!targetExists(reference.TargetId, reference.RequiredKind))
                    AddDiagnostic(diagnostics, "SCN-TARGET", $"{reference.RequiredKind} scenario target '{reference.TargetId}' does not exist.",
                        at.AssetPath, at.Line, at.CommandIndex);
            }
        }

        private static void ValidateOverlayGraph(ScenarioWorkingBufferValidation validation, string scenarioId,
            IReadOnlyList<ScenarioReference> otherReferences, List<ScenarioReference> bufferReferences)
        {
            List<ScenarioReference> overlay = new List<ScenarioReference>();
            if (otherReferences != null) overlay.AddRange(otherReferences);
            overlay.AddRange(bufferReferences);
            ILookup<string, ScenarioReference> outgoing = overlay.ToLookup(reference => reference.SourceId, StringComparer.Ordinal);
            HashSet<string> reachableIds = new HashSet<string>(StringComparer.Ordinal) { scenarioId };
            Queue<string> pendingScenarioIds = new Queue<string>();
            pendingScenarioIds.Enqueue(scenarioId);
            while (pendingScenarioIds.Count > 0)
            {
                string sourceId = pendingScenarioIds.Dequeue();
                foreach (ScenarioReference reference in outgoing[sourceId])
                    if (!string.IsNullOrEmpty(reference.TargetId) && reachableIds.Add(reference.TargetId))
                        pendingScenarioIds.Enqueue(reference.TargetId);
            }
            overlay.RemoveAll(reference => !reachableIds.Contains(reference.SourceId));
            ScenarioValidationResult graphValidation = new ScenarioValidationResult();
            ValidateCycles(graphValidation, overlay);
            validation.OverlayGraphDiagnostics.AddRange(graphValidation.Diagnostics);
        }

        internal static void CopyProjectInputs(ScenarioValidationResult result,
            Dictionary<string, VariableType> variables, ScenarioCastFacts cast)
        {
            result.Inputs.Variables.Clear();
            if (variables != null)
            {
                foreach (KeyValuePair<string, VariableType> pair in variables)
                    result.Inputs.Variables[pair.Key] = pair.Value;
            }

            result.Inputs.Cast.CopyFrom(cast);
        }

        internal static void CopyKnownIds(ScenarioValidationResult result)
        {
            result.Inputs.KnownIds.Clear();
            foreach (string id in result.SoScenarios.Keys) result.Inputs.KnownIds[id] = ScenarioSourceKind.SoScenario;
            foreach (string id in result.TextScenarios.Keys)
                result.Inputs.KnownIds[id] = ScenarioSourceKind.TextScenario;
        }

        private static void AddDiagnostic(List<ScenarioDiagnostic> target, string code, string message,
            string assetPath = null, int line = 0, int commandIndex = -1)
        {
            target.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, code, message, assetPath, line, commandIndex));
        }

        private static void Add(ScenarioValidationResult result, string code, string message, string assetPath = null,
            int line = 0, int commandIndex = -1)
        {
            AddDiagnostic(result.Diagnostics, code, message, assetPath, line, commandIndex);
        }

        private static void ValidateRoots(ScenarioEngineSettings settings, ScenarioValidationResult result)
        {
            ValidateFolder(settings.SoScenariosRootPath, "SCN-ROOT-SO", "SoScenario root", result);
            ValidateFolder(settings.TextScenariosRootPath, "SCN-ROOT-TEXT", "text scenario root", result);
            if (AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(settings.ScenarioDatabasePath) == null)
            {
                Add(result, "SCN-DATABASE", "Configured scenario database asset was not found.",
                    settings.ScenarioDatabasePath);
            }

            if (AssetDatabase.LoadAssetAtPath<ScenarioBlackboardPreset>(settings.BlackboardPresetPath) == null)
            {
                Add(result, "SCN-PRESET", "Configured blackboard preset asset was not found.",
                    settings.BlackboardPresetPath);
            }

        }

        private static void ValidateFolder(string path, string code, string label, ScenarioValidationResult result)
        {
            if (!AssetDatabase.IsValidFolder(path)) Add(result, code, $"Configured {label} does not exist.", path);
        }
        internal static Dictionary<string, VariableType> LoadVariableSchema(ScenarioEngineSettings settings,
            ScenarioValidationResult result)
        {
            Dictionary<string, VariableType> variables = new Dictionary<string, VariableType>(StringComparer.Ordinal);
            HashSet<string> declaredKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ScenarioBlackboardPreset preset = AssetDatabase.LoadAssetAtPath<ScenarioBlackboardPreset>(settings.BlackboardPresetPath);
            if (preset == null || preset.Entries == null) return variables;
            for (int i = 0; i < preset.Entries.Count; i++)
            {
                BlackboardPresetEntry entry = preset.Entries[i];
                if (entry == null || string.IsNullOrWhiteSpace(entry.Key))
                {
                    Add(result, "SCN-VAR-DECL", "Blackboard schema contains an empty variable key.", settings.BlackboardPresetPath, 0, i);
                    continue;
                }

                if (!IsValidVariableKey(entry.Key, out string keyProblem))
                {
                    Add(result, "SCN-VAR-KEY", $"Blackboard key '{entry.Key}' {keyProblem}", settings.BlackboardPresetPath, 0, i);
                }

                if (!declaredKeys.Add(entry.Key) || !variables.TryAdd(entry.Key, entry.Type))
                {
                    Add(result, "SCN-VAR-DUPLICATE", $"Blackboard key '{entry.Key}' is declared more than once.", settings.BlackboardPresetPath, 0, i);
                }
            }

            return variables;
        }

        private static void CollectSoScenarios(ScenarioEngineSettings settings, ScenarioProjectScan scan)
        {
            string[] guids = AssetDatabase.FindAssets("t:SoScenario", new[] { settings.SoScenariosRootPath });
            Array.Sort(guids, StringComparer.Ordinal);
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                SoScenario scenario = AssetDatabase.LoadAssetAtPath<SoScenario>(path);
                if (scenario == null) continue;
                if (!RegisterId(scenario.ScenarioId, path, "so", scan.KnownIds, scan.Result)) continue;
                scan.Result.SoScenarios.Add(scenario.ScenarioId, scenario);
                scan.Result.SoAnalyses.Add(scenario.ScenarioId, ScenarioSemanticAnalyzer.AnalyzeCommands(scenario.Commands));
                ValidateSoScenario(scan, guids[i], path, scenario);
            }
        }

        private static void ValidateSoScenario(ScenarioProjectScan scan, string guid, string path, SoScenario scenario)
        {
            if (scan.CachedChecks == null)
            {
                int[] lines = ReadSerializedCommandLines(path, scenario.Commands?.Count ?? 0);
                ScenarioValidationPass pass = new ScenarioValidationPass(scenario.ScenarioId, path, scan.Result,
                    scan.Result.References, scan.Variables, scan.Cast, scan.Voice);
                ValidateCommands(pass, scenario.Commands, lines);
                return;
            }

            string fingerprint = CacheFingerprint(path, scenario, scan.RulesHash);
            if (!scan.CachedChecks.TryGetValue(guid, out CachedScenarioCheck check) || check.Fingerprint != fingerprint)
            {
                check = new CachedScenarioCheck
                {
                    Fingerprint = fingerprint,
                    Content = new ScenarioValidationResult(),
                };
                int[] commandLines = ReadSerializedCommandLines(path, scenario.Commands?.Count ?? 0);
                ScenarioValidationPass cachedPass = new ScenarioValidationPass(scenario.ScenarioId, path, check.Content,
                    check.Content.References, scan.Variables, scan.Cast, scan.Voice);
                ValidateCommands(cachedPass, scenario.Commands, commandLines, validateProjectResources: false);
                scan.CachedChecks[guid] = check;
            }
            scan.Result.Diagnostics.AddRange(check.Content.Diagnostics);
            scan.Result.References.AddRange(check.Content.References);
        }

        private static void CollectTextScenarios(ScenarioEngineSettings settings, ScenarioProjectScan scan)
        {
            string[] guids = AssetDatabase.FindAssets("t:TextAsset", new[] { settings.TextScenariosRootPath });
            Array.Sort(guids, StringComparer.Ordinal);
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!ScenarioImporter.IsTextScenarioPath(path)) continue;
                TextAsset asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
                string scenarioId = Path.GetFileNameWithoutExtension(path);
                if (!RegisterId(scenarioId, path, "text", scan.KnownIds, scan.Result)) continue;
                scan.Result.TextScenarios.Add(scenarioId, asset);
                ValidateTextScenario(scan, guids[i], path, scenarioId, asset);
            }

            ReportOldExtensionFiles(settings.TextScenariosRootPath, scan.Result);
        }

        // Old .scenario files import as plain assets, so the FindAssets scan above never sees them and they would
        // just vanish from the project. Warning, not error, so a stray copy doesn't block Play.
        private static void ReportOldExtensionFiles(string textRoot, ScenarioValidationResult result)
        {
            if (!Directory.Exists(textRoot)) return;
            List<string> paths = Directory.GetFiles(textRoot, "*" + ScenarioImporter.OldDottedExtension, SearchOption.AllDirectories)
                .Select(path => path.Replace('\\', '/')).ToList();
            paths.Sort(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Warning, "SCN-OLD-EXTENSION",
                    $"'{Path.GetFileName(path)}' has the old {ScenarioImporter.OldDottedExtension} extension, so it isn't imported " +
                    $"as a scenario. Rename it and its .meta file to {ScenarioImporter.DottedExtension} outside Unity.", path));
            }
        }

        private static void ValidateTextScenario(ScenarioProjectScan scan, string guid, string path, string scenarioId,
            TextAsset asset)
        {
            string fingerprint = scan.CachedChecks == null ? null : CacheFingerprint(path, asset, scan.RulesHash);
            if (scan.CachedChecks != null && scan.CachedChecks.TryGetValue(guid, out CachedScenarioCheck cached) &&
                cached.Fingerprint == fingerprint)
            {
                scan.Result.TextAnalyses.Add(scenarioId, cached.Analysis);
                scan.Result.Diagnostics.AddRange(cached.Content.Diagnostics);
                scan.Result.References.AddRange(cached.Content.References);

                return;
            }
            ScenarioValidationResult content = scan.CachedChecks == null ? scan.Result : new ScenarioValidationResult();
            ScenarioTextAnalysis analysis = ScenarioTextParser.Analyze(asset.text, scenarioId, asset);
            scan.Result.TextAnalyses.Add(scenarioId, analysis);
            IReadOnlyList<ScenarioDiagnostic> diagnostics = analysis.Diagnostics;
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = diagnostics[diagnosticIndex];
                diagnostic.Severity = ScenarioDiagnosticSeverity.Error;
                diagnostic.AssetPath = path;
                content.Diagnostics.Add(diagnostic);
            }

            ScenarioValidationPass pass = new ScenarioValidationPass(scenarioId, path, content,
                scan.CachedChecks == null ? scan.Result.References : content.References, scan.Variables, scan.Cast, scan.Voice);
            ValidateCommands(pass, analysis.Commands, null, validateProjectResources: scan.CachedChecks == null);
            if (scan.CachedChecks != null)
            {
                scan.CachedChecks[guid] = new CachedScenarioCheck { Fingerprint = fingerprint, Analysis = analysis, Content = content };
                scan.Result.Diagnostics.AddRange(content.Diagnostics);
                scan.Result.References.AddRange(content.References);

            }
        }

        private static string CacheFingerprint(string path, UnityEngine.Object asset, string rulesHash)
        {
            // This cache describes imported editor assets only. Preview/publication always reread and validate without it.
            return path + "|" + asset.GetEntityId() + "|" + AssetDatabase.GetAssetDependencyHash(path) + "|" +
                   EditorUtility.GetDirtyCount(asset) + "|" + rulesHash;
        }

        private static bool RegisterId(string id, string path, string kind, Dictionary<string, string> knownIds,
            ScenarioValidationResult result)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                result.HasCompleteScenarioList = false;
                Add(result, "SCN-ID-EMPTY", "Scenario ID is required.", path);
                return false;
            }

            if (knownIds.TryGetValue(id, out string existingPath))
            {
                result.HasCompleteScenarioList = false;
                Add(result, "SCN-ID-DUPLICATE", $"Scenario ID '{id}' duplicates '{existingPath}'.", path);
                return false;
            }

            knownIds.Add(id, path);
            return true;
        }

        internal static void ValidateCommands(ScenarioValidationPass pass, IReadOnlyList<CommandBase> commands,
            int[] serializedLines, bool validateProjectResources = true)
        {
            if (commands == null)
            {
                pass.Report("SCN-COMMAND-LIST", "Scenario command list is null.");
                return;
            }

            ScenarioTextIds.Apply(commands);
            HashSet<string> lineIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> choiceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < commands.Count; index++)
            {
                CommandBase command = commands[index];
                pass.Line = CommandSourceLine(serializedLines, command, index);
                pass.Index = index;
                if (command == null)
                {
                    pass.Report("SCN-COMMAND-NULL", "Scenario command is null.");
                    continue;
                }

                ValidateCommand(pass, command);
                ScenarioBuildValidator.ValidateProjectCommandValues(command, pass.AssetPath, pass.Line, pass.Index, pass.Result);
                if (validateProjectResources) ScenarioBuildValidator.ValidateProjectCommandResources(command, pass.AssetPath, pass.Line, pass.Index, pass.Result);
                if (command is CommandTextDialogue dialogue) ValidateLineId(pass, dialogue, lineIds);
                if (command is CommandChoice choice) ValidateChoiceIds(pass, choice, choiceIds);
            }

            ScenarioVoiceValidator.ValidateScenario(pass, commands, index => CommandSourceLine(serializedLines, commands[index], index));
        }

        private static List<ScenarioVoiceProjectScenario> VoiceProjectScenarios(ScenarioValidationResult result)
        {
            List<ScenarioVoiceProjectScenario> scenarios = new List<ScenarioVoiceProjectScenario>();
            foreach (KeyValuePair<string, SoScenario> asset in result.SoScenarios)
                scenarios.Add(new ScenarioVoiceProjectScenario
                {
                    ScenarioId = asset.Key,
                    AssetPath = AssetDatabase.GetAssetPath(asset.Value),
                    Commands = asset.Value.Commands,
                });
            foreach (KeyValuePair<string, ScenarioTextAnalysis> text in result.TextAnalyses)
                scenarios.Add(new ScenarioVoiceProjectScenario
                {
                    ScenarioId = text.Key,
                    AssetPath = result.TextScenarios.TryGetValue(text.Key, out TextAsset asset) ? AssetDatabase.GetAssetPath(asset) : null,
                    Commands = text.Value?.Commands,
                    IsText = true,
                });
            return scenarios;
        }

        private static int CommandSourceLine(int[] serializedLines, CommandBase command, int index)
        {
            return serializedLines == null ? command?.SourceLine ?? 0 : serializedLines[index];
        }

        private static void ValidateLineId(ScenarioValidationPass pass, CommandTextDialogue dialogue,
            HashSet<string> lineIds)
        {
            if (string.IsNullOrWhiteSpace(dialogue.LineId))
                pass.Report("SCN-LINE-ID-MISSING", "The automatic line ID could not be calculated.");
            else if (!string.IsNullOrWhiteSpace(dialogue.StableLineId) && !lineIds.Add(dialogue.LineId))
                pass.Report("SCN-LINE-ID-DUPLICATE", $"Line ID '{dialogue.LineId}' is duplicated in scenario '{pass.ScenarioId}'.");
        }

        private static void ValidateChoiceIds(ScenarioValidationPass pass, CommandChoice choice,
            HashSet<string> choiceIds)
        {
            if (choice.Choices == null) return;
            foreach (ChoiceEntry entry in choice.Choices)
            {
                // Choice IDs are optional gameplay names; only authored ones must be unique.
                if (entry == null || string.IsNullOrWhiteSpace(entry.ChoiceId)) continue;
                if (!ChoiceEntry.IsValidChoiceId(entry.ChoiceId))
                    pass.Report("SCN-CHOICE-ID-FORMAT", $"Choice ID '{entry.ChoiceId}' must start with a letter and use only letters, digits or '_'.");
                else if (!choiceIds.Add(entry.ChoiceId))
                    pass.Report("SCN-CHOICE-ID-SCOPE", $"Choice ID '{entry.ChoiceId}' is duplicated in scenario '{pass.ScenarioId}'.");
            }
        }

        private static void ValidateCommand(ScenarioValidationPass pass, CommandBase command)
        {
            switch (command)
            {
                case CommandTextDialogue dialogue:
                    if (string.IsNullOrWhiteSpace(dialogue.DialogueLine)) pass.Report("SCN-DIALOGUE-TEXT", "Dialogue text is empty.");
                    ValidatePlaceholders(pass, "Dialogue text", dialogue.DialogueLine);
                    if (string.IsNullOrWhiteSpace(dialogue.SpeakerId) || !pass.Cast.CharacterIds.Contains(dialogue.SpeakerId))
                        pass.Report("SCN-SPEAKER", $"Speaker '{dialogue.SpeakerId}' is not a character in the characters asset.");
                    break;
                case CommandChoice choice:
                    ValidateChoices(pass, choice);
                    break;
                case CommandSetVariable set:
                    ValidateAssignments(pass, set.Assignments);
                    break;
                case CommandTextInput input:
                    ValidateTextInput(pass, input);
                    break;
                case CommandDelay delay when delay.DelaySeconds < 0f:
                    pass.Report("SCN-DELAY", "Delay seconds must be non-negative.");
                    break;
                case CommandLog log when string.IsNullOrWhiteSpace(log.Message):
                    pass.Report("SCN-LOG", "Log message is empty.");
                    break;
                case CommandSetGameObject setGameObject when setGameObject.Target == null &&
                                                           string.IsNullOrWhiteSpace(setGameObject.TargetName):
                    pass.Report("SCN-GAMEOBJECT", "GameObject command requires a target or target name.");
                    break;
                case CommandNestScenario nest:
                    AddReference(pass, nest.TargetScenarioId, "so", "nest");
                    break;
                case CommandNestTextScenario nest:
                    AddReference(pass, nest.TargetTextScenarioId, "text", "nest");
                    break;
                case CommandNestScenarioBranch branch:
                    ValidateCondition(pass, branch.Condition);
                    AddReference(pass, branch.ScenarioIdIfTrue, "so", "nest", "true");
                    AddReference(pass, branch.ScenarioIdIfFalse, "so", "nest", "false");
                    break;
                case CommandNestTextScenarioBranch branch:
                    ValidateCondition(pass, branch.Condition);
                    AddReference(pass, branch.ScenarioIdIfTrue, "text", "nest", "true");
                    AddReference(pass, branch.ScenarioIdIfFalse, "text", "nest", "false");
                    break;
                case CommandGoToScenario goTo:
                    AddReference(pass, goTo.TargetScenarioId, "any", "goto");
                    break;
                case CommandGoToTextScenario goTo:
                    AddReference(pass, goTo.TargetTextScenarioId, "text", "goto");
                    break;
                case CommandGoToBranch branch:
                    ValidateCondition(pass, branch.Condition);
                    AddReference(pass, branch.ScenarioIdIfTrue, "any", "goto", "true");
                    AddReference(pass, branch.ScenarioIdIfFalse, "any", "goto", "false");
                    break;
                case CommandGoToTextBranch branch:
                    ValidateCondition(pass, branch.Condition);
                    AddReference(pass, branch.ScenarioIdIfTrue, "text", "goto", "true");
                    AddReference(pass, branch.ScenarioIdIfFalse, "text", "goto", "false");
                    break;
                case CommandPlayTextScenario playText:
                    ValidateTextAsset(pass, playText.ScenarioAsset);
                    break;
                case CommandShowCharacter show:
                    ValidateShowCharacter(pass, show);
                    break;
                case CommandHideCharacter hide:
                    ValidateStageCharacter(pass, hide.CharacterId, hide.Seconds);
                    break;
            }
        }

        private static void ValidateShowCharacter(ScenarioValidationPass pass, CommandShowCharacter show)
        {
            if (!ValidateStageCharacter(pass, show.CharacterId, show.Seconds)) return;
            if (!pass.Cast.CharactersWithLook.Contains(show.CharacterId))
                pass.Report("SCN-CHARACTER-NO-PREFAB", $"Character '{show.CharacterId}' has no look prefab, so @char can't put it on stage.");
            if (!string.IsNullOrWhiteSpace(show.Slot) && !pass.Cast.StageSlots.Contains(show.Slot))
                pass.Report("SCN-STAGE-SLOT", $"Stage slot '{show.Slot}' is not one of the stage slots in the characters asset.");
            if (!string.IsNullOrWhiteSpace(show.Pose) && pass.Cast.PoseNames.ContainsKey(show.CharacterId) &&
                !pass.Cast.HasPose(show.CharacterId, show.Pose))
                pass.Report("SCN-STAGE-POSE", $"Character '{show.CharacterId}' has no pose '{show.Pose}'.");
        }

        private static bool ValidateStageCharacter(ScenarioValidationPass pass, string characterId, float seconds)
        {
            if (!StageCommandValidation.IsValidSeconds(seconds))
                pass.Report("SCN-STAGE-TIME", "Stage transition time must be zero or more, or -1 for the default.");
            if (!string.IsNullOrWhiteSpace(characterId) && pass.Cast.CharacterIds.Contains(characterId)) return true;
            pass.Report("SCN-CHARACTER-UNKNOWN", $"Character '{characterId}' is not in the characters asset.");
            return false;
        }

        private static void ValidateChoices(ScenarioValidationPass pass, CommandChoice choice)
        {
            if (choice.Choices == null || choice.Choices.Count == 0)
            {
                pass.Report("SCN-CHOICE-EMPTY", "Choice command has no choices.");
                return;
            }

            string edgeKind = choice.NestsTarget ? "nest" : "goto";
            for (int choiceIndex = 0; choiceIndex < choice.Choices.Count; choiceIndex++)
                ValidateChoice(pass, choice.Choices[choiceIndex], choiceIndex, edgeKind);
        }

        private static void ValidateChoice(ScenarioValidationPass pass, ChoiceEntry entry, int choiceIndex, string edgeKind)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.Label))
            {
                pass.Report("SCN-CHOICE-VALUE", $"Choice {choiceIndex} requires a label.");
                return;
            }

            if (entry.TargetType != ScenarioTargetType.SoScenario && entry.TargetType != ScenarioTargetType.TextScenario)
            {
                pass.Report("SCN-CHOICE-TARGET-KIND", $"Choice {choiceIndex} has an invalid target kind.");
                return;
            }

            ValidatePlaceholders(pass, $"Choice {choiceIndex} label", entry.Label);
            ValidatePlaceholders(pass, $"Choice {choiceIndex} reason", entry.UnavailableReason);
            if (entry.AvailabilityCondition != null && entry.AvailabilityCondition.HasCondition)
                ValidateCondition(pass, entry.AvailabilityCondition);
            if (entry.Assignments != null && entry.Assignments.Count > 0)
                ValidateAssignments(pass, entry.Assignments);
            AddReference(pass, entry.ResolvedTargetId,
                entry.TargetType == ScenarioTargetType.SoScenario ? "so" : "text", edgeKind,
                entry.Label);
        }

        private static void ValidateTextInput(ScenarioValidationPass pass, CommandTextInput input)
        {
            string key = input.VariableKey;
            if (!IsValidVariableKey(key, out string keyProblem))
                pass.Report("SCN-VAR-KEY", $"Variable '{key}' {keyProblem}");
            else if (pass.Variables.TryGetValue(key, out VariableType presetType) && presetType != VariableType.String)
                pass.Report("SCN-VAR-TYPE", $"'{key}' is {presetType} in the blackboard preset, but @input stores text.");
        }

        private static void ValidatePlaceholders(ScenarioValidationPass pass, string textName, string text)
        {
            if (!ScenarioPlaceholderText.ContainsBraces(text)) return;
            if (!ScenarioPlaceholderText.TryParse(text, out ScenarioPlaceholderText parsed, out ScenarioExpressionError error))
            {
                pass.Report("SCN-EXPR-SYNTAX", $"{textName}: {error.Message}");
                return;
            }

            for (int index = 0; index < parsed.Expressions.Count; index++)
                ValidateExpressionKeys(pass, parsed.Expressions[index]);
        }

        /// <summary>
        /// Checks one @set or choice set: list on its own: key names, literal values and agreement with
        /// preset types. Types inferred across scenarios are checked by <see cref="ScenarioVariableCatalog"/>.
        /// </summary>
        private static void ValidateAssignments(ScenarioValidationPass pass, List<VariableAssignment> assignments)
        {
            if (assignments == null || assignments.Count == 0)
            {
                pass.Report("SCN-VAR-SET-EMPTY", "Set Variable has no assignments.");
                return;
            }

            for (int assignmentIndex = 0; assignmentIndex < assignments.Count; assignmentIndex++)
                ValidateAssignment(pass, assignments[assignmentIndex]);
        }

        private static void ValidateAssignment(ScenarioValidationPass pass, VariableAssignment assignment)
        {
            string key = assignment?.VariableKey;
            if (!IsValidVariableKey(key, out string keyProblem))
            {
                pass.Report("SCN-VAR-KEY", $"Variable '{key}' {keyProblem}");
                return;
            }

            // Copies and expressions get their types from other variables, so ScenarioVariableCatalog checks them.
            if (assignment.ValueKind == VariableValueKind.Variable)
            {
                if (!IsValidVariableKey(assignment.Value, out string sourceProblem))
                    pass.Report("SCN-VAR-KEY", $"Variable '{assignment.Value}' {sourceProblem}");
                return;
            }

            if (assignment.ValueKind == VariableValueKind.Expression)
            {
                if (!assignment.TryGetExpression(out ScenarioExpression expression, out string expressionError))
                    pass.Report("SCN-EXPR-SYNTAX", $"'{key}': {expressionError}");
                else ValidateExpressionKeys(pass, expression);
                return;
            }

            ValidateLiteralAssignment(pass, assignment);
        }

        private static void ValidateLiteralAssignment(ScenarioValidationPass pass, VariableAssignment assignment)
        {
            string key = assignment.VariableKey;
            if (!VariableAssignment.TryParseLiteral(assignment.ValueKind, assignment.Value, out _))
            {
                pass.Report("SCN-VAR-VALUE", $"'{assignment.Value}' is not a valid {assignment.ValueKind} value for '{key}'.");
                return;
            }

            bool isArithmetic = assignment.Operation == VariableAssignmentOperation.Add ||
                                assignment.Operation == VariableAssignmentOperation.Subtract;
            if (isArithmetic && assignment.ValueKind != VariableValueKind.Int && assignment.ValueKind != VariableValueKind.Float)
            {
                pass.Report("SCN-VAR-VALUE", $"'{key}' can only add or subtract a number, not {assignment.ValueKind}.");
                return;
            }

            if (!pass.Variables.TryGetValue(key, out VariableType presetType)) return;
            VariableType valueType = VariableAssignment.LiteralType(assignment.ValueKind) ?? presetType;
            if (isArithmetic && presetType != VariableType.Int && presetType != VariableType.Float)
                pass.Report("SCN-VAR-VALUE", $"'{key}' is {presetType} in the blackboard preset, so it cannot be added to or subtracted from.");
            else if (!IsAssignable(valueType, presetType))
                pass.Report("SCN-VAR-TYPE", $"'{key}' is {presetType} in the blackboard preset, not {valueType}.");
        }

        /// <summary>Same type, or a whole number written into a Float variable.</summary>
        internal static bool IsAssignable(VariableType valueType, VariableType variableType)
        {
            return valueType == variableType || valueType == VariableType.Int && variableType == VariableType.Float;
        }

        private static void ValidateCondition(ScenarioValidationPass pass, ConditionGroup group)
        {
            if (group == null || !group.HasCondition)
            {
                pass.Report("SCN-CONDITION-EMPTY", "Branch command requires at least one condition.");
                return;
            }

            if (group.UsesExpression)
            {
                ValidateConditionExpression(pass, group);
                return;
            }

            for (int conditionIndex = 0; conditionIndex < group.Conditions.Count; conditionIndex++)
                ValidateScenarioCondition(pass, group.Conditions[conditionIndex]);
        }

        private static void ValidateScenarioCondition(ScenarioValidationPass pass, ScenarioCondition condition)
        {
            if (condition == null || string.IsNullOrWhiteSpace(condition.VariableKey))
            {
                pass.Report("SCN-CONDITION-KEY", "Branch condition requires a variable key.");
                return;
            }

            bool comparesNumbers = condition.Operator == ConditionOperator.GreaterThan ||
                                   condition.Operator == ConditionOperator.LessThan;
            // Keys that only scenarios set are type-checked by ScenarioVariableCatalog across the project.
            if (!IsValidVariableKey(condition.VariableKey, out string keyProblem))
                pass.Report("SCN-VAR-KEY", $"Condition variable '{condition.VariableKey}' {keyProblem}");
            else if (pass.Variables.TryGetValue(condition.VariableKey, out VariableType type) && comparesNumbers &&
                     type == VariableType.String)
                pass.Report("SCN-CONDITION-TYPE", $"Numeric condition requires a numeric variable, but '{condition.VariableKey}' is {type}.");

            if (comparesNumbers &&
                !float.TryParse(condition.CompareValue, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
                pass.Report("SCN-CONDITION-VALUE", "Numeric condition comparison value is invalid.");
        }

        /// <summary>
        /// Syntax and key rules for an if: expression. Text scenarios already failed to parse when the syntax is wrong;
        /// this catches asset-authored expressions. Types are checked across the project by ScenarioVariableCatalog.
        /// </summary>
        private static void ValidateConditionExpression(ScenarioValidationPass pass, ConditionGroup group)
        {
            if (group.Conditions != null && group.Conditions.Count > 0)
                pass.Report("SCN-EXPR-SYNTAX", "Use the condition expression or the condition list, not both.");
            if (!group.TryGetExpression(out ScenarioExpression expression, out string error))
            {
                pass.Report("SCN-EXPR-SYNTAX", error);
                return;
            }

            if (expression.UsesRandom)
                pass.Report("SCN-EXPR-SYNTAX", $"Condition '{expression.Source}' uses random(). Roll into a variable with @set first, then test that variable.");
            ValidateExpressionKeys(pass, expression);
        }

        private static void ValidateExpressionKeys(ScenarioValidationPass pass, ScenarioExpression expression)
        {
            foreach (string key in expression.VariableKeys)
                if (!IsValidVariableKey(key, out string problem))
                    pass.Report("SCN-VAR-KEY", $"Variable '{key}' {problem}");
        }

        private static void ValidateTextAsset(ScenarioValidationPass pass, TextAsset asset)
        {
            if (asset == null)
            {
                pass.Report("SCN-TEXT-ASSET", "Text scenario asset is required.");
                return;
            }

            string assetPath = AssetDatabase.GetAssetPath(asset);
            if (!ScenarioImporter.IsTextScenarioPath(assetPath))
                pass.Report("SCN-TEXT-ASSET", "Text scenario reference must point to a .scn asset.");
            AddReference(pass, Path.GetFileNameWithoutExtension(assetPath), "text", "nest");
        }

        /// <summary>Variable keys follow the identifier rule; the g_ prefix is reserved for future global variables.</summary>
        internal static bool IsValidVariableKey(string key, out string problem)
        {
            problem = null;
            if (string.IsNullOrWhiteSpace(key))
                problem = "needs a name.";
            else if (!VariableAssignment.IsValidKey(key))
                problem = "must start with a letter and use only letters, digits or '_'.";
            else if (key.StartsWith("g_", StringComparison.OrdinalIgnoreCase))
                problem = "uses the reserved 'g_' prefix, which is kept for future global variables.";
            return problem == null;
        }

        private static void AddReference(ScenarioValidationPass pass, string targetId, string kind, string edgeKind, string label = null)
        {
            pass.References.Add(new ScenarioReference
            {
                SourceId = pass.ScenarioId,
                TargetId = targetId,
                RequiredKind = kind,
                EdgeKind = edgeKind,
                Label = label,
                Location = new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error, "SCN-TARGET", string.Empty, pass.AssetPath, pass.Line, pass.Index),
            });
        }

        /// <summary>
        /// Reports the cycles reachable in the reference graph. The walk colors every node
        /// so each edge is crossed once and every strongly connected component reports at
        /// least one concrete cycle. Enumerating every distinct cycle path instead is
        /// exponential in graph density and froze the editor on a production-sized scenario set.
        /// </summary>
        internal static void ValidateCycles(ScenarioValidationResult result, List<ScenarioReference> references)
        {
            Dictionary<string, List<ScenarioReference>> edges = new Dictionary<string, List<ScenarioReference>>(StringComparer.Ordinal);
            for (int i = 0; i < references.Count; i++)
            {
                ScenarioReference reference = references[i];
                if (string.IsNullOrWhiteSpace(reference.TargetId)) continue;
                if (!edges.TryGetValue(reference.SourceId, out List<ScenarioReference> targets))
                {
                    targets = new List<ScenarioReference>();
                    edges.Add(reference.SourceId, targets);
                }
                targets.Add(reference);
            }

            ScenarioCycleWalk walk = new ScenarioCycleWalk(edges, result);
            foreach (string id in edges.Keys)
            {
                if (walk.Finished.Contains(id)) continue;
                ValidateCycleDepth(walk, id, 0);
            }
        }

        /// <summary>
        /// Shared state of one depth-first walk over the scenario reference graph:
        /// the outgoing edges, the ids on the current path, finished ids, and the
        /// cycles already reported.
        /// </summary>
        private sealed class ScenarioCycleWalk
        {
            public readonly Dictionary<string, List<ScenarioReference>> Edges;
            public readonly List<string> Path = new List<string>();
            public readonly HashSet<string> OnPath = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Finished = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> ReportedCycles = new HashSet<string>(StringComparer.Ordinal);
            public readonly ScenarioValidationResult Result;

            public ScenarioCycleWalk(Dictionary<string, List<ScenarioReference>> edges, ScenarioValidationResult result)
            {
                Edges = edges;
                Result = result;
            }
        }

        private static void ValidateCycleDepth(ScenarioCycleWalk walk, string id, int nestedDepth)
        {
            if (walk.OnPath.Contains(id))
            {
                int cycleStart = walk.Path.IndexOf(id);
                string cycle = string.Join(" -> ", walk.Path.GetRange(cycleStart, walk.Path.Count - cycleStart)) + " -> " + id;
                if (walk.ReportedCycles.Add(cycle)) Add(walk.Result, "SCN-CYCLE", $"Scenario cycle detected: {cycle}.");
                return;
            }

            // A finished node is already part of every cycle report its component can give.
            if (walk.Finished.Contains(id)) return;

            walk.Path.Add(id);
            walk.OnPath.Add(id);
            if (walk.Edges.TryGetValue(id, out List<ScenarioReference> targets))
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    ScenarioReference target = targets[i];
                    int depth = target.EdgeKind == "nest" ? nestedDepth + 1 : nestedDepth;
                    if (depth > ScenarioRunner.MaxNestingDepth)
                        Add(walk.Result, "SCN-NESTING-DEPTH", $"Nesting exceeds {ScenarioRunner.MaxNestingDepth} levels.",
                            target.Location.AssetPath, target.Location.Line, target.Location.CommandIndex);
                    else
                        ValidateCycleDepth(walk, target.TargetId, depth);
                }
            }

            walk.Path.RemoveAt(walk.Path.Count - 1);
            walk.OnPath.Remove(id);
            walk.Finished.Add(id);
        }

        private static int[] ReadSerializedCommandLines(string path, int commandCount)
        {
            var lines = new int[commandCount];
            if (commandCount == 0 || !File.Exists(path)) return lines;
            string[] content = File.ReadAllLines(path);
            bool inCommands = false;
            int index = 0;
            for (int lineIndex = 0; lineIndex < content.Length && index < commandCount; lineIndex++)
            {
                string line = content[lineIndex];
                if (line.StartsWith("  Commands:", StringComparison.Ordinal)) inCommands = true;
                else if (inCommands && line.StartsWith("  references:", StringComparison.Ordinal)) break;
                else if (inCommands && line.StartsWith("  - rid:", StringComparison.Ordinal)) lines[index++] = lineIndex + 1;
            }

            return lines;
        }
    }
}