using System;
using System.Collections.Generic;
using System.IO;

using UnityEditor;
using UnityEngine;

namespace ScenarioEngine.Editor
{
    public enum ScenarioSourceKind
    {
        SoScenario,
        TextScenario,
    }

    public sealed class ScenarioProjectIndexEntry
    {
        public string ScenarioId;
        public string AssetPath;
        public string AssetGuid;
        public ScenarioSourceKind SourceKind;
        public UnityEngine.Object Asset;
        public string SourceText;
        public readonly List<CommandBase> Commands = new List<CommandBase>();
        public readonly List<ScenarioDiagnostic> Diagnostics = new List<ScenarioDiagnostic>();
        public readonly List<ScenarioDiagnostic> AnalysisDiagnostics = new List<ScenarioDiagnostic>();
        public readonly List<ScenarioVariableUsage> VariableUsages = new List<ScenarioVariableUsage>();
        public readonly List<ScenarioConditionExpressionUsage> ConditionExpressions = new List<ScenarioConditionExpressionUsage>();
        public readonly List<ScenarioTextPlaceholderUsage> TextPlaceholders = new List<ScenarioTextPlaceholderUsage>();
        public readonly List<ScenarioReferenceUsage> ReferenceUsages = new List<ScenarioReferenceUsage>();
    }

    /// <summary>
    /// Shared semantic catalog for all designer-facing scenario tooling.
    /// It replaces independent AssetDatabase scans and regex-based text metadata.
    /// </summary>
    public sealed class ScenarioProjectIndex
    {
        private static ScenarioProjectIndex s_current;
        private static readonly Dictionary<string, ScenarioProjectValidator.CachedScenarioCheck> s_cachedChecks =
            new Dictionary<string, ScenarioProjectValidator.CachedScenarioCheck>(StringComparer.Ordinal);
        private static readonly List<ScenarioDiagnostic> s_lastFullDiagnostics = new List<ScenarioDiagnostic>();
        private static string s_settingsJson;
        private static bool s_fullValidationIsCurrent;

        static ScenarioProjectIndex()
        {
            // Audio, UI and scene changes outside the narrative roots also stale the full check.
            EditorApplication.projectChanged += Invalidate;
        }

        private readonly Dictionary<string, ScenarioProjectIndexEntry> _byId =
            new Dictionary<string, ScenarioProjectIndexEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ScenarioReference>> _incoming =
            new Dictionary<string, List<ScenarioReference>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<ScenarioReference>> _outgoing =
            new Dictionary<string, List<ScenarioReference>>(StringComparer.Ordinal);

        public readonly List<ScenarioProjectIndexEntry> Entries = new List<ScenarioProjectIndexEntry>();
        public readonly List<ScenarioReference> References = new List<ScenarioReference>();
        public readonly List<ScenarioDiagnostic> Diagnostics = new List<ScenarioDiagnostic>();
        public readonly List<ScenarioDiagnostic> LastFullDiagnostics = new List<ScenarioDiagnostic>();
        public bool IsQuickRefresh { get; private set; }
        public bool HasCurrentFullValidation { get; private set; }
        internal ScenarioValidationResult SavedScenarioChecks { get; private set; }
        public readonly Dictionary<string, BlackboardPresetEntry> VariableSchema =
            new Dictionary<string, BlackboardPresetEntry>(StringComparer.Ordinal);

        /// <summary>Rule inputs cached from the last project refresh for working-buffer validation.</summary>
        public ScenarioProjectInputs ValidationInputs = new ScenarioProjectInputs();

        public static ScenarioProjectIndex Current
        {
            get
            {
                if (s_current == null) return QuickRefresh();
                return s_current;
            }
        }

        public static void Invalidate()
        {
            s_fullValidationIsCurrent = false;
            if (s_current != null) s_current.HasCurrentFullValidation = false;
            s_current = null;
        }

        internal static void ClearResolvedLookupDiagnostic()
        {
            s_lastFullDiagnostics.RemoveAll(item => item.Code == "SCN-DATABASE-STALE");
            if (s_current == null) return;
            s_current.Diagnostics.RemoveAll(item => item.Code == "SCN-DATABASE-STALE");
            s_current.LastFullDiagnostics.RemoveAll(item => item.Code == "SCN-DATABASE-STALE");
            s_current.SavedScenarioChecks.Diagnostics.RemoveAll(item => item.Code == "SCN-DATABASE-STALE");
        }

        public static ScenarioProjectIndex Refresh()
        {
            string repairError = ScenarioStableIds.RepairSaved();
            ScenarioValidationResult result = ScenarioProjectValidator.Validate();
            if (repairError != null) result.Diagnostics.Add(new ScenarioDiagnostic(ScenarioDiagnosticSeverity.Error,
                "SCN-STABLE-ID-WRITE", repairError));
            return RefreshFromValidation(result);
        }

        internal static ScenarioProjectIndex RefreshFromValidation(ScenarioValidationResult validation)
        {
            ClearChecksForChangedSettings();
            s_lastFullDiagnostics.Clear();
            s_lastFullDiagnostics.AddRange(validation.Diagnostics);
            s_fullValidationIsCurrent = true;
            s_current = Build(validation);
            s_current.HasCurrentFullValidation = true;
            return s_current;
        }

        public static ScenarioProjectIndex QuickRefresh()
        {
            ClearChecksForChangedSettings();
            s_current = Build(ScenarioProjectValidator.RunQuickCheck(s_cachedChecks));
            s_current.IsQuickRefresh = true;
            s_current.HasCurrentFullValidation = s_fullValidationIsCurrent;
            s_current.LastFullDiagnostics.AddRange(s_lastFullDiagnostics);
            return s_current;
        }

        private static void ClearChecksForChangedSettings()
        {
            string settingsJson = EditorJsonUtility.ToJson(ScenarioEngineSettings.instance);
            if (settingsJson == s_settingsJson) return;
            s_settingsJson = settingsJson;
            s_cachedChecks.Clear();
            s_lastFullDiagnostics.Clear();
            s_fullValidationIsCurrent = false;
        }

        public bool TryGetEntry(string scenarioId, out ScenarioProjectIndexEntry entry)
        {
            return _byId.TryGetValue(scenarioId, out entry);
        }

        public IReadOnlyList<ScenarioReference> GetIncoming(string scenarioId)
        {
            return _incoming.TryGetValue(scenarioId, out List<ScenarioReference> references)
                ? references
                : Array.Empty<ScenarioReference>();
        }

        public IReadOnlyList<ScenarioReference> GetOutgoing(string scenarioId)
        {
            return _outgoing.TryGetValue(scenarioId, out List<ScenarioReference> references)
                ? references
                : Array.Empty<ScenarioReference>();
        }

        /// <summary>
        /// Project edges that do not originate from the given scenario. Used with
        /// working-buffer edges to rebuild the reference graph overlay.
        /// </summary>
        public List<ScenarioReference> GetReferencesExcludingSource(string sourceScenarioId)
        {
            List<ScenarioReference> result = new List<ScenarioReference>();
            for (int referenceIndex = 0; referenceIndex < References.Count; referenceIndex++)
            {
                ScenarioReference reference = References[referenceIndex];
                if (string.Equals(reference.SourceId, sourceScenarioId, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(reference);
            }

            return result;
        }

        public List<ScenarioProjectIndexEntry> Search(string query)
        {
            string needle = query?.Trim() ?? string.Empty;
            List<ScenarioProjectIndexEntry> result = new List<ScenarioProjectIndexEntry>();
            for (int entryIndex = 0; entryIndex < Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = Entries[entryIndex];
                if (string.IsNullOrEmpty(needle) || Matches(entry, needle)) result.Add(entry);
            }

            return result;
        }

        private static ScenarioProjectIndex Build(ScenarioValidationResult validation)
        {
            ScenarioProjectIndex index = new ScenarioProjectIndex();
            index.SavedScenarioChecks = validation;
            index.Diagnostics.AddRange(validation.Diagnostics);
            index.ValidationInputs = validation.Inputs;
            index.ReadVariableSchema();

            foreach (KeyValuePair<string, SoScenario> pair in validation.SoScenarios)
            {
                string path = AssetDatabase.GetAssetPath(pair.Value);
                ScenarioTextAnalysis analysis = validation.SoAnalyses[pair.Key];
                index.AddEntry(pair.Key, path, ScenarioSourceKind.SoScenario, pair.Value, analysis);
            }

            foreach (KeyValuePair<string, TextAsset> pair in validation.TextScenarios)
            {
                string path = AssetDatabase.GetAssetPath(pair.Value);
                ScenarioTextAnalysis analysis = validation.TextAnalyses[pair.Key];
                index.AddEntry(pair.Key, path, ScenarioSourceKind.TextScenario, pair.Value, analysis, pair.Value.text);
            }

            for (int referenceIndex = 0; referenceIndex < validation.References.Count; referenceIndex++)
            {
                ScenarioReference reference = validation.References[referenceIndex];
                index.References.Add(reference);
                index.AddReference(index._outgoing, reference.SourceId, reference);
                if (!string.IsNullOrWhiteSpace(reference.TargetId))
                {
                    index.AddReference(index._incoming, reference.TargetId, reference);
                }
            }

            index.Entries.Sort(static (left, right) => string.Compare(left.ScenarioId, right.ScenarioId,
                StringComparison.OrdinalIgnoreCase));
            return index;
        }

        private void ReadVariableSchema()
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            ScenarioBlackboardPreset preset = AssetDatabase.LoadAssetAtPath<ScenarioBlackboardPreset>(
                settings.BlackboardPresetPath);
            if (preset == null || preset.Entries == null) return;

            for (int entryIndex = 0; entryIndex < preset.Entries.Count; entryIndex++)
            {
                BlackboardPresetEntry entry = preset.Entries[entryIndex];
                if (entry == null || string.IsNullOrWhiteSpace(entry.Key)) continue;
                if (!VariableSchema.ContainsKey(entry.Key)) VariableSchema.Add(entry.Key, entry);
            }
        }

        private void AddEntry(string scenarioId, string assetPath, ScenarioSourceKind sourceKind,
            UnityEngine.Object asset, ScenarioTextAnalysis analysis, string sourceText = null)
        {
            ScenarioProjectIndexEntry entry = new ScenarioProjectIndexEntry
            {
                ScenarioId = scenarioId,
                AssetPath = assetPath,
                AssetGuid = AssetDatabase.AssetPathToGUID(assetPath),
                SourceKind = sourceKind,
                Asset = asset,
                SourceText = sourceText,
            };
            entry.Commands.AddRange(analysis.Commands);
            entry.AnalysisDiagnostics.AddRange(analysis.Diagnostics);
            entry.Diagnostics.AddRange(analysis.Diagnostics);
            entry.VariableUsages.AddRange(analysis.VariableUsages);
            entry.ConditionExpressions.AddRange(analysis.ConditionExpressions);
            entry.TextPlaceholders.AddRange(analysis.TextPlaceholders);
            entry.ReferenceUsages.AddRange(analysis.References);
            AddMatchingDiagnostics(entry);
            AddListedEntry(entry);
        }

        // Lists an entry and makes it findable by id. Tests add prepared entries this way, skipping the analysis.
        internal void AddListedEntry(ScenarioProjectIndexEntry entry)
        {
            Entries.Add(entry);
            _byId[entry.ScenarioId] = entry;
        }

        private void AddMatchingDiagnostics(ScenarioProjectIndexEntry entry)
        {
            for (int diagnosticIndex = 0; diagnosticIndex < Diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = Diagnostics[diagnosticIndex];
                if (string.Equals(diagnostic.AssetPath, entry.AssetPath, StringComparison.Ordinal))
                {
                    entry.Diagnostics.Add(diagnostic);
                }
            }
        }

        private void AddReference(Dictionary<string, List<ScenarioReference>> map, string id,
            ScenarioReference reference)
        {
            if (string.IsNullOrWhiteSpace(id)) return;
            if (!map.TryGetValue(id, out List<ScenarioReference> references))
            {
                references = new List<ScenarioReference>();
                map.Add(id, references);
            }

            references.Add(reference);
        }

        private static bool Matches(ScenarioProjectIndexEntry entry, string needle)
        {
            if (Contains(entry.ScenarioId, needle) || Contains(entry.AssetPath, needle)) return true;

            for (int commandIndex = 0; commandIndex < entry.Commands.Count; commandIndex++)
            {
                if (Contains(entry.Commands[commandIndex]?.ToString(), needle)) return true;
            }

            for (int usageIndex = 0; usageIndex < entry.VariableUsages.Count; usageIndex++)
            {
                if (Contains(entry.VariableUsages[usageIndex].Key, needle)) return true;
            }

            return false;
        }

        private static bool Contains(string value, string needle)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}