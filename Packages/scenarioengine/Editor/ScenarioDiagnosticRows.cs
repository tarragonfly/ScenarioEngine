using System;
using System.Collections.Generic;

namespace ScenarioEngine.Editor
{
    internal enum ScenarioDiagnosticFreshness
    {
        WorkingBuffer,
        SavedAsset,
        LastValidation,
        QuickCheck,
        StaleValidation,
    }

    /// <summary>
    /// Groups diagnostics by what they describe so stale content can be replaced
    /// without hiding project configuration, identity, or graph errors.
    /// </summary>
    internal enum ScenarioDiagnosticCategory
    {
        /// <summary>Parser and command/schema/speaker rules for one content revision.</summary>
        Content,
        /// <summary>Project configuration assets: roots, database, preset, characters.</summary>
        Configuration,
        /// <summary>Scenario identity: empty or duplicate IDs.</summary>
        Identity,
        /// <summary>Cross-scenario reference and graph rules.</summary>
        ReferenceGraph,
    }

    /// <summary>
    /// One diagnostics-panel row. Carries scenario identity and which revision the
    /// diagnostic describes so views never present saved content as the open script.
    /// </summary>
    internal sealed class ScenarioDiagnosticRow
    {
        public ScenarioDiagnostic Diagnostic;
        public string ScenarioId;
        public ScenarioDiagnosticFreshness Freshness;
        public ScenarioDiagnosticCategory Category;

        public bool IsGlobal => string.IsNullOrEmpty(ScenarioId);
    }

    internal static class ScenarioDiagnosticRows
    {
        private static readonly HashSet<string> s_identityCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "SCN-ID-EMPTY", "SCN-ID-DUPLICATE", "SCN-OLD-EXTENSION",
        };

        private static readonly HashSet<string> s_referenceGraphCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "SCN-TARGET", "SCN-TARGET-EMPTY", "SCN-CYCLE", "SCN-NESTING-DEPTH", "SCN-TEXT-ASSET",
        };

        private static readonly HashSet<string> s_configurationCodes = new HashSet<string>(StringComparer.Ordinal)
        {
            "SCN-ROOT-SO", "SCN-ROOT-TEXT", "SCN-DATABASE", "SCN-DATABASE-STALE", "SCN-PRESET",
            "SCN-VAR-DECL", "SCN-VAR-DUPLICATE", "SCN-CHARACTERS-ASSET", "SCN-CHARACTER-ID", "SCN-CHARACTER-DUPLICATE",
            "SCN-CHARACTER-LOOK", "SCN-CHARACTER-NAME", "SCN-STAGE-SLOT-NAME", "SCN-STAGE-DEFAULT-TIME",
        };

        public static ScenarioDiagnosticCategory Classify(string code)
        {
            if (string.IsNullOrEmpty(code)) return ScenarioDiagnosticCategory.Content;
            if (s_identityCodes.Contains(code)) return ScenarioDiagnosticCategory.Identity;
            if (s_referenceGraphCodes.Contains(code)) return ScenarioDiagnosticCategory.ReferenceGraph;
            if (s_configurationCodes.Contains(code)) return ScenarioDiagnosticCategory.Configuration;
            return ScenarioDiagnosticCategory.Content;
        }

        public static List<ScenarioDiagnosticRow> Build(ScenarioProjectIndex index, ScenarioTextEditBuffer openBuffer,
            string selectedScenarioId, bool selectedOnly)
        {
            List<ScenarioDiagnosticRow> rows = new List<ScenarioDiagnosticRow>();
            if (index == null) return rows;

            string bufferId = openBuffer != null ? openBuffer.ScenarioId : null;
            string bufferPath = openBuffer != null ? openBuffer.AssetPath : null;

            AddWorkingBufferRows(rows, openBuffer, bufferId);
            AddSavedAssetRows(rows, index, openBuffer, bufferId, bufferPath);

            bool hasWorkingBufferReplacements = openBuffer != null && openBuffer.WorkingValidation != null;
            AddIndexDiagnosticRows(rows, index, hasWorkingBufferReplacements, bufferPath, bufferId);
            AddLastFullValidationRows(rows, index, hasWorkingBufferReplacements, bufferPath, bufferId);

            List<ScenarioDiagnosticRow> deduplicated = Deduplicate(rows);
            if (!selectedOnly) return deduplicated;
            return FilterToSelectedScenario(deduplicated, selectedScenarioId, bufferId);
        }

        private static bool MatchesOpenBuffer(ScenarioProjectIndexEntry entry, ScenarioTextEditBuffer openBuffer,
            string bufferId, string bufferPath)
        {
            return openBuffer != null &&
                   (string.Equals(entry.ScenarioId, bufferId, StringComparison.Ordinal) ||
                    (!string.IsNullOrEmpty(bufferPath) &&
                     string.Equals(entry.AssetPath, bufferPath, StringComparison.Ordinal)));
        }

        private static void AddSavedAssetRows(List<ScenarioDiagnosticRow> rows, ScenarioProjectIndex index,
            ScenarioTextEditBuffer openBuffer, string bufferId, string bufferPath)
        {
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (MatchesOpenBuffer(entry, openBuffer, bufferId, bufferPath)) continue;
                for (int diagnosticIndex = 0; diagnosticIndex < entry.AnalysisDiagnostics.Count; diagnosticIndex++)
                {
                    rows.Add(new ScenarioDiagnosticRow
                    {
                        Diagnostic = entry.AnalysisDiagnostics[diagnosticIndex],
                        ScenarioId = entry.ScenarioId,
                        Freshness = ScenarioDiagnosticFreshness.SavedAsset,
                        Category = Classify(entry.AnalysisDiagnostics[diagnosticIndex].Code),
                    });
                }
            }
        }

        private static ScenarioDiagnosticFreshness IndexDiagnosticFreshness(ScenarioProjectIndex index)
        {
            if (index.IsQuickRefresh) return ScenarioDiagnosticFreshness.QuickCheck;
            return index.HasCurrentFullValidation
                ? ScenarioDiagnosticFreshness.LastValidation
                : ScenarioDiagnosticFreshness.StaleValidation;
        }

        private static void AddIndexDiagnosticRows(List<ScenarioDiagnosticRow> rows, ScenarioProjectIndex index,
            bool hasWorkingBufferReplacements, string bufferPath, string bufferId)
        {
            for (int diagnosticIndex = 0; diagnosticIndex < index.Diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = index.Diagnostics[diagnosticIndex];
                ScenarioDiagnosticCategory category = Classify(diagnostic.Code);
                if (hasWorkingBufferReplacements && IsReplacedByWorkingBuffer(diagnostic, category, bufferPath,
                        bufferId))
                    continue;
                ScenarioProjectIndexEntry owner = FindEntryByPath(index, diagnostic.AssetPath);
                rows.Add(new ScenarioDiagnosticRow
                {
                    Diagnostic = diagnostic,
                    ScenarioId = owner?.ScenarioId,
                    Freshness = IndexDiagnosticFreshness(index),
                    Category = category,
                });
            }
        }

        private static void AddLastFullValidationRows(List<ScenarioDiagnosticRow> rows, ScenarioProjectIndex index,
            bool hasWorkingBufferReplacements, string bufferPath, string bufferId)
        {
            foreach (ScenarioDiagnostic diagnostic in index.LastFullDiagnostics)
            {
                ScenarioDiagnosticCategory category = Classify(diagnostic.Code);
                if (hasWorkingBufferReplacements && IsReplacedByWorkingBuffer(diagnostic, category, bufferPath, bufferId)) continue;
                ScenarioProjectIndexEntry owner = FindEntryByPath(index, diagnostic.AssetPath);
                rows.Add(new ScenarioDiagnosticRow
                {
                    Diagnostic = diagnostic, ScenarioId = owner?.ScenarioId, Category = category,
                    Freshness = index.HasCurrentFullValidation ? ScenarioDiagnosticFreshness.LastValidation : ScenarioDiagnosticFreshness.StaleValidation,
                });
            }
        }

        private static List<ScenarioDiagnosticRow> FilterToSelectedScenario(List<ScenarioDiagnosticRow> rows,
            string selectedScenarioId, string bufferId)
        {
            List<ScenarioDiagnosticRow> filtered = new List<ScenarioDiagnosticRow>(rows.Count);
            for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            {
                ScenarioDiagnosticRow row = rows[rowIndex];
                // Configuration and duplicate-ID errors stay visible even without an index entry.
                if (row.IsGlobal || string.Equals(row.ScenarioId, selectedScenarioId, StringComparison.Ordinal) ||
                    (!string.IsNullOrEmpty(bufferId) &&
                     string.Equals(row.ScenarioId, bufferId, StringComparison.Ordinal)))
                    filtered.Add(row);
            }

            return filtered;
        }

        /// <summary>
        /// True when the project diagnostic is stale for the open buffer and is replaced by
        /// an equivalent working-buffer report. Configuration and identity are never replaced.
        /// </summary>
        internal static bool IsReplacedByWorkingBuffer(ScenarioDiagnostic diagnostic,
            ScenarioDiagnosticCategory category, string bufferPath, string bufferId)
        {
            if (category == ScenarioDiagnosticCategory.Configuration ||
                category == ScenarioDiagnosticCategory.Identity)
                return false;
            bool matchesBufferPath = !string.IsNullOrEmpty(bufferPath) &&
                                    string.Equals(diagnostic.AssetPath, bufferPath, StringComparison.Ordinal);
            if (category == ScenarioDiagnosticCategory.Content && matchesBufferPath) return true;
            if (category == ScenarioDiagnosticCategory.ReferenceGraph && matchesBufferPath) return true;
            // Pathless graph reports such as cycles are replaced when the open buffer takes part.
            return category == ScenarioDiagnosticCategory.ReferenceGraph &&
                   string.IsNullOrEmpty(diagnostic.AssetPath) && !string.IsNullOrEmpty(bufferId) &&
                   diagnostic.Message.IndexOf(bufferId, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void AddWorkingBufferRows(List<ScenarioDiagnosticRow> rows, ScenarioTextEditBuffer openBuffer,
            string bufferId)
        {
            if (openBuffer == null) return;
            ScenarioWorkingBufferValidation validation = openBuffer.WorkingValidation;
            if (validation != null)
            {
                AddRows(rows, validation.ContentDiagnostics, bufferId, ScenarioDiagnosticFreshness.WorkingBuffer);
                AddRows(rows, validation.BufferReferenceDiagnostics, bufferId,
                    ScenarioDiagnosticFreshness.WorkingBuffer);
                AddRows(rows, validation.OverlayGraphDiagnostics, bufferId, ScenarioDiagnosticFreshness.WorkingBuffer);
                return;
            }

            if (openBuffer.Document != null)
                AddRows(rows, openBuffer.Document.Diagnostics, bufferId, ScenarioDiagnosticFreshness.WorkingBuffer);
        }

        private static void AddRows(List<ScenarioDiagnosticRow> rows, IReadOnlyList<ScenarioDiagnostic> diagnostics,
            string scenarioId, ScenarioDiagnosticFreshness freshness)
        {
            if (diagnostics == null) return;
            for (int diagnosticIndex = 0; diagnosticIndex < diagnostics.Count; diagnosticIndex++)
            {
                ScenarioDiagnostic diagnostic = diagnostics[diagnosticIndex];
                rows.Add(new ScenarioDiagnosticRow
                {
                    Diagnostic = diagnostic,
                    ScenarioId = scenarioId,
                    Freshness = freshness,
                    Category = Classify(diagnostic.Code),
                });
            }
        }

        public static List<ScenarioDiagnosticRow> Deduplicate(List<ScenarioDiagnosticRow> rows)
        {
            List<ScenarioDiagnosticRow> result = new List<ScenarioDiagnosticRow>(rows.Count);
            Dictionary<string, int> seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int index = 0; index < rows.Count; index++)
            {
                ScenarioDiagnosticRow row = rows[index];
                ScenarioDiagnostic diagnostic = row.Diagnostic;
                string key = $"{diagnostic.Code}|{diagnostic.AssetPath}|{diagnostic.Line}|{diagnostic.StartColumn}|" +
                             $"{diagnostic.EndColumn}|{diagnostic.CommandIndex}|{diagnostic.Message}";
                if (seen.TryGetValue(key, out int existingIndex))
                {
                    if (result[existingIndex].Diagnostic.Severity == ScenarioDiagnosticSeverity.Warning &&
                        diagnostic.Severity == ScenarioDiagnosticSeverity.Error)
                        result[existingIndex] = row;
                    continue;
                }

                seen.Add(key, result.Count);
                result.Add(row);
            }

            result.Sort(CompareRows);
            return result;
        }

        private static int CompareRows(ScenarioDiagnosticRow left, ScenarioDiagnosticRow right)
        {
            int pathCompare = string.Compare(left.Diagnostic.AssetPath, right.Diagnostic.AssetPath,
                StringComparison.OrdinalIgnoreCase);
            if (pathCompare != 0) return pathCompare;
            int lineCompare = left.Diagnostic.Line.CompareTo(right.Diagnostic.Line);
            if (lineCompare != 0) return lineCompare;
            int columnCompare = left.Diagnostic.StartColumn.CompareTo(right.Diagnostic.StartColumn);
            if (columnCompare != 0) return columnCompare;
            return string.Compare(left.Diagnostic.Code, right.Diagnostic.Code, StringComparison.Ordinal);
        }

        private static ScenarioProjectIndexEntry FindEntryByPath(ScenarioProjectIndex index, string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath)) return null;
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (string.Equals(entry.AssetPath, assetPath, StringComparison.Ordinal)) return entry;
            }

            return null;
        }
    }
}