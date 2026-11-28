using System;
using System.Collections.Generic;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Works out the type of every scenario variable from the blackboard preset and every assignment in
    /// the project (including copies and expressions), then reports type conflicts, case-only key clashes,
    /// expressions that combine the wrong types, if: conditions that do not give true or false, and reads of
    /// variables nothing sets.
    /// Runs over the per-scenario analyses already in the validation result, so cached quick checks
    /// only pay for merging usages, never for reparsing scenarios.
    /// </summary>
    internal static class ScenarioVariableCatalog
    {
        private sealed class LocatedUsage
        {
            public ScenarioVariableUsage Usage;
            public string AssetPath;
        }

        private sealed class LocatedCondition
        {
            public ScenarioConditionExpressionUsage Condition;
            public string AssetPath;
        }

        private sealed class LocatedPlaceholder
        {
            public ScenarioTextPlaceholderUsage Placeholder;
            public string AssetPath;
        }

        /// <summary>The type a copy or expression write gets from the variables it reads.</summary>
        private enum ValueTypeState
        {
            /// <summary>The type is known.</summary>
            Known,
            /// <summary>It reads only variables nothing sets, so the type cannot be worked out.</summary>
            Unknown,
            /// <summary>It reads a variable that is set somewhere but whose type is not worked out yet (or conflicts).</summary>
            Waiting,
            /// <summary>The expression combines types that do not fit, such as text minus a number.</summary>
            Invalid,
        }

        /// <summary>
        /// The variable types known while inferring: the blackboard preset, the types inferred so far,
        /// every key some scenario writes, and a cache of parsed expressions shared by all checks.
        /// </summary>
        private sealed class VariableTypeTable
        {
            public readonly Dictionary<string, VariableType> PresetVariables;
            public Dictionary<string, VariableType> Inferred = new Dictionary<string, VariableType>(StringComparer.Ordinal);
            public readonly HashSet<string> WrittenKeys = new HashSet<string>(StringComparer.Ordinal);
            private readonly Dictionary<string, ScenarioExpression> _parsedExpressions =
                new Dictionary<string, ScenarioExpression>(StringComparer.Ordinal);

            public VariableTypeTable(Dictionary<string, VariableType> presetVariables)
            {
                PresetVariables = presetVariables;
            }

            /// <summary>
            /// The type a copy or expression write gives its variable, or false while it is unresolved or invalid.
            /// Arithmetic (+=, -=) on a value of unknown type counts as Int, because an unset variable reads as 0.
            /// </summary>
            public bool TryGetWrittenType(ScenarioVariableUsage usage, bool lenient, out VariableType type)
            {
                type = default;
                ValueTypeState state = GetValueType(usage, lenient, out VariableType? valueType, out _);
                bool isArithmetic = IsArithmetic(usage);
                if (state == ValueTypeState.Known)
                {
                    if (isArithmetic && !IsNumber(valueType.Value)) return false;
                    type = valueType.Value;
                    return true;
                }

                if (state != ValueTypeState.Unknown || !isArithmetic) return false;
                type = VariableType.Int;
                return true;
            }

            /// <param name="lenient">When true, an expression reads variables that are set somewhere but unresolved as unknown instead of waiting.</param>
            public ValueTypeState GetValueType(ScenarioVariableUsage usage, bool lenient, out VariableType? type, out string error)
            {
                type = null;
                error = null;
                if (usage.ValueKind == VariableValueKind.Variable)
                {
                    type = GetKnownType(usage.CopiedFromKey);
                    if (type != null) return ValueTypeState.Known;
                    return WrittenKeys.Contains(usage.CopiedFromKey ?? string.Empty) ? ValueTypeState.Waiting : ValueTypeState.Unknown;
                }

                ScenarioExpression expression = GetExpression(usage.Expression);
                if (expression == null) return ValueTypeState.Waiting;
                return GetExpressionType(expression, lenient ? null : WrittenKeys, out type, out error);
            }

            /// <summary>Variables nothing sets count as unknown; ones set somewhere but not resolved yet make the result wait.</summary>
            public ValueTypeState GetExpressionType(ScenarioExpression expression, HashSet<string> writtenKeys,
                out VariableType? type, out string error)
            {
                type = null;
                error = null;
                if (writtenKeys != null)
                {
                    foreach (string key in expression.VariableKeys)
                        if (GetKnownType(key) == null && writtenKeys.Contains(key)) return ValueTypeState.Waiting;
                }

                if (!expression.TryGetResultType(GetKnownType, out type, out error))
                    return ValueTypeState.Invalid;
                return type == null ? ValueTypeState.Unknown : ValueTypeState.Known;
            }

            public ScenarioExpression GetExpression(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (_parsedExpressions.TryGetValue(text, out ScenarioExpression expression)) return expression;
                // Text scenarios only hold expressions that parse; assets report syntax errors per scenario.
                if (!ScenarioExpression.TryParse(text, out expression, out _)) expression = null;
                _parsedExpressions[text] = expression;
                return expression;
            }

            public bool ReadsAny(ScenarioVariableUsage usage, HashSet<string> keys)
            {
                if (usage.ValueKind == VariableValueKind.Variable) return keys.Contains(usage.CopiedFromKey ?? string.Empty);
                ScenarioExpression expression = GetExpression(usage.Expression);
                if (expression == null) return false;
                foreach (string key in expression.VariableKeys)
                    if (keys.Contains(key)) return true;
                return false;
            }

            public VariableType? GetKnownType(string key)
            {
                if (string.IsNullOrEmpty(key)) return null;
                if (PresetVariables.TryGetValue(key, out VariableType presetType)) return presetType;
                return Inferred.TryGetValue(key, out VariableType inferredType) ? inferredType : null;
            }
        }

        public static void Validate(ScenarioValidationResult result, Dictionary<string, VariableType> presetVariables,
            string castPath = null, IReadOnlyList<ScenarioTextPlaceholderUsage> displayNamePlaceholders = null)
        {
            List<LocatedUsage> usages = new List<LocatedUsage>();
            List<LocatedCondition> conditions = new List<LocatedCondition>();
            List<LocatedPlaceholder> placeholders = new List<LocatedPlaceholder>();
            if (displayNamePlaceholders != null) AddDisplayNamePlaceholders(usages, placeholders, castPath, displayNamePlaceholders);
            foreach (KeyValuePair<string, SoScenario> pair in result.SoScenarios)
            {
                if (!result.SoAnalyses.TryGetValue(pair.Key, out ScenarioTextAnalysis analysis)) continue;
                string assetPath = AssetDatabase.GetAssetPath(pair.Value);
                AddAnalysis(usages, conditions, assetPath, analysis.VariableUsages, analysis.ConditionExpressions);
                AddPlaceholders(placeholders, assetPath, analysis.TextPlaceholders);
            }

            foreach (KeyValuePair<string, UnityEngine.TextAsset> pair in result.TextScenarios)
            {
                if (!result.TextAnalyses.TryGetValue(pair.Key, out ScenarioTextAnalysis analysis)) continue;
                string assetPath = AssetDatabase.GetAssetPath(pair.Value);
                AddAnalysis(usages, conditions, assetPath, analysis.VariableUsages, analysis.ConditionExpressions);
                AddPlaceholders(placeholders, assetPath, analysis.TextPlaceholders);
            }

            InferTypesAndCheck(usages, conditions, placeholders, presetVariables, result.Diagnostics, result.Inputs.InferredVariables);
        }

        public static SortedDictionary<string, VariableType> InferWithWorkingScenario(ScenarioProjectIndex index,
            string scenarioId, string assetPath, IReadOnlyList<CommandBase> workingCommands, List<ScenarioDiagnostic> diagnostics)
        {
            List<LocatedUsage> usages = new List<LocatedUsage>();
            List<LocatedCondition> conditions = new List<LocatedCondition>();
            List<LocatedPlaceholder> placeholders = new List<LocatedPlaceholder>();
            foreach (ScenarioProjectIndexEntry entry in index.Entries)
            {
                if (string.Equals(entry.ScenarioId, scenarioId, StringComparison.Ordinal)) continue;
                AddAnalysis(usages, conditions, entry.AssetPath, entry.VariableUsages, entry.ConditionExpressions);
                AddPlaceholders(placeholders, entry.AssetPath, entry.TextPlaceholders);
            }
            ScenarioTextAnalysis working = ScenarioSemanticAnalyzer.AnalyzeCommands(workingCommands);
            AddAnalysis(usages, conditions, assetPath, working.VariableUsages, working.ConditionExpressions);
            AddPlaceholders(placeholders, assetPath, working.TextPlaceholders);

            SortedDictionary<string, VariableType> inferred = new SortedDictionary<string, VariableType>(StringComparer.Ordinal);
            InferTypesAndCheck(usages, conditions, placeholders, index.ValidationInputs.Variables, diagnostics, inferred);
            return inferred;
        }

        private static void InferTypesAndCheck(List<LocatedUsage> usages, List<LocatedCondition> conditions,
            List<LocatedPlaceholder> placeholders, Dictionary<string, VariableType> presetVariables, List<ScenarioDiagnostic> diagnostics,
            SortedDictionary<string, VariableType> inferredOutput)
        {
            HashSet<string> reported = new HashSet<string>(StringComparer.Ordinal);
            VariableTypeTable table = new VariableTypeTable(presetVariables);
            ReportCaseClashes(diagnostics, presetVariables, usages, reported);

            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> literalSources = new Dictionary<string, List<(VariableType Type, LocatedUsage Where)>>(StringComparer.Ordinal);
            List<LocatedUsage> copyAndExpressionWrites = new List<LocatedUsage>();
            CollectWrites(usages, table, literalSources, copyAndExpressionWrites);

            HashSet<string> conflicted = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> typeSources =
                InferTypes(table, literalSources, copyAndExpressionWrites, conflicted);

            HashSet<string> keysWithInvalidValues = new HashSet<string>(StringComparer.Ordinal);
            foreach (LocatedUsage write in copyAndExpressionWrites)
                if (table.GetValueType(write.Usage, false, out _, out _) == ValueTypeState.Invalid)
                    keysWithInvalidValues.Add(write.Usage.Key);

            foreach (LocatedUsage write in copyAndExpressionWrites)
                CheckCopyOrExpressionWrite(write, table, conflicted, keysWithInvalidValues, diagnostics, reported);

            ReportTypeConflicts(typeSources, conflicted, diagnostics, reported);

            foreach (LocatedCondition condition in conditions)
                CheckCondition(condition, table, diagnostics, reported);

            foreach (LocatedPlaceholder placeholder in placeholders)
                ReportPlaceholderTypeError(placeholder, table, diagnostics, reported);

            ReportReads(diagnostics, presetVariables, table.Inferred, usages, table.WrittenKeys, reported);

            inferredOutput.Clear();
            foreach (KeyValuePair<string, VariableType> pair in table.Inferred) inferredOutput[pair.Key] = pair.Value;
        }

        /// <summary>Splits the writes into literal type sources and the copy/expression writes resolved pass by pass.</summary>
        private static void CollectWrites(List<LocatedUsage> usages, VariableTypeTable table,
            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> literalSources,
            List<LocatedUsage> copyAndExpressionWrites)
        {
            foreach (LocatedUsage location in usages)
            {
                ScenarioVariableUsage usage = location.Usage;
                if (usage.Kind != ScenarioVariableUsageKind.Write) continue;
                table.WrittenKeys.Add(usage.Key);
                if (usage.TakesTypeFromVariables) copyAndExpressionWrites.Add(location);
                else if (!table.PresetVariables.ContainsKey(usage.Key)) AddTypeSource(literalSources, usage.Key, usage.Type, location);
            }
        }

        // A copy or expression takes the current types of what it reads, and widening a source (Int to Float)
        // must reach every write that reads it, so recompute every key from scratch until nothing changes.
        // Each pass can only resolve a write or widen a type (at most twice per write), but a conflict removes
        // a key, so the pass count is capped. The first round waits for every variable an expression reads;
        // the second lets expressions caught in a loop (Count = Count + 1 with no literal anywhere) read the
        // unresolved ones as unknown, the way the runtime reads an unset variable. Copies always wait.
        private static Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> InferTypes(
            VariableTypeTable table, Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> literalSources,
            List<LocatedUsage> copyAndExpressionWrites, HashSet<string> conflicted)
        {
            int passLimit = 2 * copyAndExpressionWrites.Count + 1;
            Dictionary<string, VariableType> previousInferred = new Dictionary<string, VariableType>(StringComparer.Ordinal);
            bool settled = false;
            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> typeSources = literalSources;
            for (int pass = 0; pass <= 2 * passLimit + 1; pass++)
            {
                bool lenient = pass > passLimit;
                typeSources = BuildTypeSources(table, literalSources, copyAndExpressionWrites, lenient);
                Dictionary<string, VariableType> next = CombineTypeSources(typeSources, conflicted);
                bool stable = SameTypes(next, table.Inferred);
                previousInferred = table.Inferred;
                table.Inferred = next;
                if (stable && lenient)
                {
                    settled = true;
                    break;
                }
                if (stable) pass = passLimit;
            }

            // Expressions that feed each other's types can flip between results forever (A = B + 'x'; B = A + 1).
            // Keep only the types that stayed the same in the last two passes; the strict checks below report the rest.
            if (!settled) table.Inferred = KeepSteadyTypes(table.Inferred, previousInferred);
            return typeSources;
        }

        /// <summary>One pass over the writes: the literal sources plus every copy/expression write that resolves right now.</summary>
        private static Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> BuildTypeSources(
            VariableTypeTable table, Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> literalSources,
            List<LocatedUsage> copyAndExpressionWrites, bool lenient)
        {
            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> typeSources =
                new Dictionary<string, List<(VariableType Type, LocatedUsage Where)>>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, List<(VariableType Type, LocatedUsage Where)>> pair in literalSources)
                typeSources.Add(pair.Key, new List<(VariableType Type, LocatedUsage Where)>(pair.Value));
            foreach (LocatedUsage write in copyAndExpressionWrites)
            {
                if (table.PresetVariables.ContainsKey(write.Usage.Key)) continue;
                if (table.TryGetWrittenType(write.Usage, lenient, out VariableType type))
                    AddTypeSource(typeSources, write.Usage.Key, type, write);
            }
            return typeSources;
        }

        private static Dictionary<string, VariableType> CombineTypeSources(
            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> typeSources, HashSet<string> conflicted)
        {
            Dictionary<string, VariableType> next = new Dictionary<string, VariableType>(StringComparer.Ordinal);
            conflicted.Clear();
            foreach (KeyValuePair<string, List<(VariableType Type, LocatedUsage Where)>> pair in typeSources)
            {
                if (TryCombine(pair.Value, out VariableType type)) next[pair.Key] = type;
                else conflicted.Add(pair.Key);
            }
            return next;
        }

        private static bool SameTypes(Dictionary<string, VariableType> next, Dictionary<string, VariableType> current)
        {
            if (next.Count != current.Count) return false;
            foreach (KeyValuePair<string, VariableType> pair in next)
                if (!current.TryGetValue(pair.Key, out VariableType previous) || previous != pair.Value) return false;
            return true;
        }

        /// <summary>Keeps only the types that stayed the same in the last two passes.</summary>
        private static Dictionary<string, VariableType> KeepSteadyTypes(Dictionary<string, VariableType> inferred,
            Dictionary<string, VariableType> previousInferred)
        {
            Dictionary<string, VariableType> steady = new Dictionary<string, VariableType>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, VariableType> pair in inferred)
                if (previousInferred.TryGetValue(pair.Key, out VariableType previous) && previous == pair.Value)
                    steady.Add(pair.Key, pair.Value);
            return steady;
        }

        private static void ReportTypeConflicts(
            Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> typeSources, HashSet<string> conflicted,
            List<ScenarioDiagnostic> diagnostics, HashSet<string> reported)
        {
            foreach (string key in conflicted)
            {
                List<(VariableType Type, LocatedUsage Where)> sources = typeSources[key];
                foreach ((VariableType type, LocatedUsage where) in sources)
                    Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-VAR-TYPE-CONFLICT", where,
                        $"'{key}' is set as {type} here but as {DescribeOtherTypes(sources, type)} elsewhere. Use one type for a variable.");
            }
        }

        /// <summary>
        /// Checks one copy or expression write against the final types. Strict: a variable that is set somewhere but
        /// whose type never settled is an error here, so mutually dependent expressions are not approved one by one.
        /// </summary>
        private static void CheckCopyOrExpressionWrite(LocatedUsage write, VariableTypeTable table,
            HashSet<string> conflicted, HashSet<string> keysWithInvalidValues,
            List<ScenarioDiagnostic> diagnostics, HashSet<string> reported)
        {
            ScenarioVariableUsage usage = write.Usage;
            // A conflicting source is already reported where it is set.
            if (table.ReadsAny(usage, conflicted)) return;
            ValueTypeState state = table.GetValueType(usage, false, out VariableType? type, out string error);
            if (state != ValueTypeState.Known)
            {
                ReportUnresolvedWrite(write, state, error, table, keysWithInvalidValues, diagnostics, reported);
                return;
            }
            ReportResolvedWriteMismatch(write, type.Value, table.PresetVariables, diagnostics, reported);
        }

        private static void ReportUnresolvedWrite(LocatedUsage write, ValueTypeState state, string error,
            VariableTypeTable table, HashSet<string> keysWithInvalidValues, List<ScenarioDiagnostic> diagnostics,
            HashSet<string> reported)
        {
            ScenarioVariableUsage usage = write.Usage;
            string key = usage.Key;
            bool isCopy = usage.ValueKind == VariableValueKind.Variable;
            string valueText = isCopy ? usage.CopiedFromKey : usage.Expression;
            switch (state)
            {
                case ValueTypeState.Invalid:
                    Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-EXPR-TYPE", write,
                        $"'{key}{OperationSymbol(usage.Operation)}{valueText}': {error}");
                    return;
                case ValueTypeState.Waiting:
                    if (table.ReadsAny(usage, keysWithInvalidValues)) return;
                    Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-VAR-TYPE-UNKNOWN", write,
                        $"Cannot work out the type of '{key}' from '{valueText}': the variables it reads only get their type from each other.");
                    return;
                default:
                    if (IsArithmetic(usage)) return;
                    Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-VAR-TYPE-UNKNOWN", write, isCopy
                        ? $"Cannot copy '{valueText}' into '{key}': the type of '{valueText}' is unknown because nothing sets it to a value."
                        : $"Cannot work out the type of '{key}' from '{valueText}': it only reads variables nothing sets.");
                    return;
            }
        }

        private static void ReportResolvedWriteMismatch(LocatedUsage write, VariableType type,
            Dictionary<string, VariableType> presetVariables, List<ScenarioDiagnostic> diagnostics, HashSet<string> reported)
        {
            ScenarioVariableUsage usage = write.Usage;
            string key = usage.Key;
            bool isCopy = usage.ValueKind == VariableValueKind.Variable;
            string valueText = isCopy ? usage.CopiedFromKey : usage.Expression;
            if (IsArithmetic(usage) && !IsNumber(type))
            {
                Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-EXPR-TYPE", write,
                    $"'{key}{OperationSymbol(usage.Operation)}' needs a number, but '{valueText}' is {type}.");
                return;
            }

            if (!presetVariables.TryGetValue(key, out VariableType presetType)) return;
            bool fits = IsArithmetic(usage)
                ? IsNumber(presetType) && ScenarioProjectValidator.IsAssignable(type, presetType)
                : ScenarioProjectValidator.IsAssignable(type, presetType);
            if (fits) return;
            Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-VAR-TYPE", write, isCopy
                ? $"'{key}' is {presetType} in the blackboard preset, but '{valueText}' is {type}."
                : $"'{key}' is {presetType} in the blackboard preset, but '{valueText}' gives {type}.");
        }

        private static string OperationSymbol(VariableAssignmentOperation operation)
        {
            switch (operation)
            {
                case VariableAssignmentOperation.Add: return "+=";
                case VariableAssignmentOperation.Subtract: return "-=";
                case VariableAssignmentOperation.AssignIfUnset: return "?=";
                default: return "=";
            }
        }

        private static void CheckCondition(LocatedCondition location, VariableTypeTable table,
            List<ScenarioDiagnostic> diagnostics, HashSet<string> reported)
        {
            string text = location.Condition.Expression;
            ScenarioExpression expression = table.GetExpression(text);
            if (expression == null) return;
            ValueTypeState state = table.GetExpressionType(expression, null, out VariableType? type, out string error);
            if (state == ValueTypeState.Invalid)
                Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-EXPR-TYPE", location.AssetPath,
                    location.Condition.Range, $"Condition '{text}': {error}");
            else if (state == ValueTypeState.Known && type != VariableType.Bool)
                Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-EXPR-TYPE", location.AssetPath,
                    location.Condition.Range, $"A condition must give true or false, but '{text}' gives {type.Value}. For example, write 'Gold > 0' instead of 'Gold'.");
        }

        private static void ReportPlaceholderTypeError(LocatedPlaceholder location, VariableTypeTable table,
            List<ScenarioDiagnostic> diagnostics, HashSet<string> reported)
        {
            string text = location.Placeholder.Expression;
            ScenarioExpression expression = table.GetExpression(text);
            if (expression == null) return;
            if (table.GetExpressionType(expression, null, out _, out string error) != ValueTypeState.Invalid) return;
            Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-EXPR-TYPE", location.AssetPath,
                location.Placeholder.Range, $"Text placeholder '{{{text}}}': {error}");
        }

        private static bool IsArithmetic(ScenarioVariableUsage usage)
            => usage.Operation == VariableAssignmentOperation.Add || usage.Operation == VariableAssignmentOperation.Subtract;

        private static void AddAnalysis(List<LocatedUsage> usages, List<LocatedCondition> conditions, string assetPath,
            IReadOnlyList<ScenarioVariableUsage> variableUsages, IReadOnlyList<ScenarioConditionExpressionUsage> conditionExpressions)
        {
            AddUsages(usages, assetPath, variableUsages);
            for (int index = 0; index < conditionExpressions.Count; index++)
                conditions.Add(new LocatedCondition { Condition = conditionExpressions[index], AssetPath = assetPath });
        }

        private static void AddPlaceholders(List<LocatedPlaceholder> placeholders, string assetPath,
            IReadOnlyList<ScenarioTextPlaceholderUsage> textPlaceholders)
        {
            for (int index = 0; index < textPlaceholders.Count; index++)
                placeholders.Add(new LocatedPlaceholder { Placeholder = textPlaceholders[index], AssetPath = assetPath });
        }

        private static void AddDisplayNamePlaceholders(List<LocatedUsage> usages, List<LocatedPlaceholder> placeholders,
            string castPath, IReadOnlyList<ScenarioTextPlaceholderUsage> displayNamePlaceholders)
        {
            AddPlaceholders(placeholders, castPath, displayNamePlaceholders);
            foreach (ScenarioTextPlaceholderUsage placeholder in displayNamePlaceholders)
            {
                if (!ScenarioExpression.TryParse(placeholder.Expression, out ScenarioExpression expression, out _)) continue;
                foreach (string key in expression.VariableKeys)
                {
                    ScenarioVariableUsage read = new ScenarioVariableUsage { Key = key, Kind = ScenarioVariableUsageKind.Read, Range = placeholder.Range };
                    usages.Add(new LocatedUsage { Usage = read, AssetPath = castPath });
                }
            }
        }

        private static void AddUsages(List<LocatedUsage> usages, string assetPath, IReadOnlyList<ScenarioVariableUsage> variableUsages)
        {
            for (int index = 0; index < variableUsages.Count; index++)
            {
                ScenarioVariableUsage usage = variableUsages[index];
                if (string.IsNullOrWhiteSpace(usage?.Key) || !VariableAssignment.IsValidKey(usage.Key)) continue;
                usages.Add(new LocatedUsage { Usage = usage, AssetPath = assetPath });
            }
        }

        private static void AddTypeSource(Dictionary<string, List<(VariableType Type, LocatedUsage Where)>> typeSources,
            string key, VariableType type, LocatedUsage location)
        {
            if (!typeSources.TryGetValue(key, out List<(VariableType Type, LocatedUsage Where)> sources))
            {
                sources = new List<(VariableType Type, LocatedUsage Where)>();
                typeSources.Add(key, sources);
            }
            sources.Add((type, location));
        }

        /// <summary>Int and Float together become Float; any other mix is a conflict.</summary>
        private static bool TryCombine(List<(VariableType Type, LocatedUsage Where)> sources, out VariableType combined)
        {
            combined = sources[0].Type;
            for (int index = 1; index < sources.Count; index++)
            {
                VariableType next = sources[index].Type;
                if (next == combined) continue;
                if (IsNumber(next) && IsNumber(combined))
                {
                    combined = VariableType.Float;
                    continue;
                }
                return false;
            }
            return true;
        }

        private static bool IsNumber(VariableType type) => type == VariableType.Int || type == VariableType.Float;

        private static string DescribeOtherTypes(List<(VariableType Type, LocatedUsage Where)> sources, VariableType type)
        {
            SortedSet<string> others = new SortedSet<string>(StringComparer.Ordinal);
            foreach ((VariableType other, LocatedUsage _) in sources)
                if (other != type && !(IsNumber(other) && IsNumber(type))) others.Add(other.ToString());
            return string.Join(" or ", others);
        }

        private static void ReportCaseClashes(List<ScenarioDiagnostic> diagnostics, Dictionary<string, VariableType> presetVariables,
            List<LocatedUsage> usages, HashSet<string> reported)
        {
            Dictionary<string, SortedSet<string>> spellings = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in presetVariables.Keys) AddSpelling(spellings, key);
            foreach (LocatedUsage location in usages) AddSpelling(spellings, location.Usage.Key);

            foreach (LocatedUsage location in usages)
            {
                SortedSet<string> group = spellings[location.Usage.Key];
                if (group.Count < 2) continue;
                List<string> others = new List<string>();
                foreach (string spelling in group)
                    if (!string.Equals(spelling, location.Usage.Key, StringComparison.Ordinal)) others.Add($"'{spelling}'");
                Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-VAR-CASE", location,
                    $"'{location.Usage.Key}' differs from {string.Join(" and ", others)} only by letter case. Use one spelling.");
            }
        }

        private static void AddSpelling(Dictionary<string, SortedSet<string>> spellings, string key)
        {
            if (!spellings.TryGetValue(key, out SortedSet<string> group))
            {
                group = new SortedSet<string>(StringComparer.Ordinal);
                spellings.Add(key, group);
            }
            group.Add(key);
        }

        private static void ReportReads(List<ScenarioDiagnostic> diagnostics, Dictionary<string, VariableType> presetVariables,
            Dictionary<string, VariableType> inferred, List<LocatedUsage> usages, HashSet<string> writtenKeys, HashSet<string> reported)
        {
            SortedSet<string> knownKeys = new SortedSet<string>(presetVariables.Keys, StringComparer.Ordinal);
            knownKeys.UnionWith(writtenKeys);
            foreach (LocatedUsage location in usages)
            {
                ScenarioVariableUsage usage = location.Usage;
                if (usage.Kind != ScenarioVariableUsageKind.Read) continue;
                if (!knownKeys.Contains(usage.Key))
                {
                    if (HasCaseClash(usage.Key, knownKeys)) continue;
                    string hint = FindNearMiss(usage.Key, knownKeys);
                    Report(diagnostics, reported, ScenarioDiagnosticSeverity.Warning, "SCN-VAR-UNASSIGNED", location,
                        $"'{usage.Key}' is never set; it reads as false, 0 or empty." +
                        (hint == null ? string.Empty : $" Did you mean '{hint}'?"));
                    continue;
                }

                if (usage.ComparesNumber && !presetVariables.ContainsKey(usage.Key) &&
                    inferred.TryGetValue(usage.Key, out VariableType type) && type == VariableType.String)
                    Report(diagnostics, reported, ScenarioDiagnosticSeverity.Error, "SCN-CONDITION-TYPE", location,
                        $"Numeric condition requires a numeric variable, but '{usage.Key}' is set as {type}.");
            }
        }

        private static bool HasCaseClash(string key, SortedSet<string> knownKeys)
        {
            foreach (string known in knownKeys)
                if (string.Equals(known, key, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Closest known key within two edits, ignoring case; null when none is that close.</summary>
        private static string FindNearMiss(string key, SortedSet<string> knownKeys)
        {
            string best = null;
            int bestDistance = 3;
            foreach (string known in knownKeys)
            {
                if (Math.Abs(known.Length - key.Length) >= bestDistance) continue;
                int distance = EditDistance(key.ToLowerInvariant(), known.ToLowerInvariant());
                if (distance >= bestDistance) continue;
                best = known;
                bestDistance = distance;
            }
            return best;
        }

        private static int EditDistance(string left, string right)
        {
            var previous = new int[right.Length + 1];
            var current = new int[right.Length + 1];
            for (int column = 0; column <= right.Length; column++) previous[column] = column;
            for (int row = 1; row <= left.Length; row++)
            {
                current[0] = row;
                for (int column = 1; column <= right.Length; column++)
                {
                    int substitution = previous[column - 1] + (left[row - 1] == right[column - 1] ? 0 : 1);
                    current[column] = Math.Min(substitution, Math.Min(previous[column] + 1, current[column - 1] + 1));
                }
                (previous, current) = (current, previous);
            }
            return previous[right.Length];
        }

        private static void Report(List<ScenarioDiagnostic> diagnostics, HashSet<string> reported,
            ScenarioDiagnosticSeverity severity, string code, LocatedUsage location, string message)
            => Report(diagnostics, reported, severity, code, location.AssetPath, location.Usage.Range, message);

        private static void Report(List<ScenarioDiagnostic> diagnostics, HashSet<string> reported,
            ScenarioDiagnosticSeverity severity, string code, string assetPath, ScenarioSourceRange range, string message)
        {
            int line = range?.StartLine ?? 0;
            int commandIndex = range?.CommandIndex ?? -1;
            if (!reported.Add(code + "\n" + assetPath + "\n" + line + "\n" + commandIndex + "\n" + message)) return;
            diagnostics.Add(new ScenarioDiagnostic(severity, code, message, assetPath, line, commandIndex));
        }
    }
}