using System;
using System.Collections.Generic;
using System.Text;

using RuntimeArgumentDescriptor = ScenarioEngine.ScenarioTextArgumentDescriptor;

namespace ScenarioEngine.Editor
{
    internal enum ScenarioSearchMatchKind
    {
        ScenarioId,
        AssetPath,
        Dialogue,
        ChoiceLabel,
        Comment,
        CommandKeyword,
        CommandValue,
        VariableKey,
        ConditionKey,
        SpeakerId,
        SpeakerName,
        TargetId,
        LineId,
        ChoiceId,
    }

    /// <summary>
    /// One project search hit. Always states which scenario, which source kind,
    /// and whether it came from a working buffer or the last saved asset.
    /// </summary>
    internal sealed class ScenarioSearchResult
    {
        public string ScenarioId;
        public string AssetGuid;
        public ScenarioSourceKind SourceKind;
        public bool FromWorkingBuffer;
        /// <summary>True when the working buffer has unsaved edits; false when it is clean.</summary>
        public bool WorkingBufferIsDirty;
        public string AssetPath;
        public ScenarioSearchMatchKind MatchKind;
        public string Excerpt;
        public int Line;
        /// <summary>1-based match column within the source line when known; 0 otherwise.</summary>
        public int Column;
        public int CommandIndex = -1;
    }

    /// <summary>Project-wide narrative search across saved entries and open working buffers.</summary>
    internal static class ScenarioSearch
    {
        public const int DefaultMaxResults = 250;

        public static List<ScenarioSearchResult> Search(string query, ScenarioProjectIndex index,
            ScenarioTextEditBuffer openBuffer, IDictionary<string, string> speakerDisplayNames = null,
            int maxResults = DefaultMaxResults)
        {
            return Search(query, index, openBuffer, out _, speakerDisplayNames, maxResults);
        }

        public static List<ScenarioSearchResult> Search(string query, ScenarioProjectIndex index,
            ScenarioTextEditBuffer openBuffer, out bool truncated,
            IDictionary<string, string> speakerDisplayNames = null, int maxResults = DefaultMaxResults)
        {
            List<ScenarioSearchResult> results = new List<ScenarioSearchResult>();
            truncated = false;
            string needle = query?.Trim() ?? string.Empty;
            if (needle.Length == 0 || index == null) return results;

            IDictionary<string, string> displayNames = speakerDisplayNames ?? LoadSpeakerDisplayNames();

            if (openBuffer != null) SearchOpenBuffer(openBuffer, needle, displayNames, results, maxResults);

            for (int entryIndex = 0; entryIndex < index.Entries.Count && results.Count < maxResults; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                // Saved content is replaced by asset identity, not scenario ID alone.
                if (IsReplacedByOpenBuffer(entry, openBuffer)) continue;
                SearchSavedEntry(entry, needle, displayNames, results, maxResults);
            }

            truncated = results.Count >= maxResults;
            return results;
        }

        private static void SearchSavedEntry(ScenarioProjectIndexEntry entry, string needle,
            IDictionary<string, string> displayNames, List<ScenarioSearchResult> results, int maxResults)
        {
            ScenarioSearchPass pass = new ScenarioSearchPass
            {
                ScenarioId = entry.ScenarioId,
                AssetGuid = entry.AssetGuid,
                SourceKind = entry.SourceKind,
                AssetPath = entry.AssetPath,
                Needle = needle,
                DisplayNames = displayNames,
                Results = results,
                MaxResults = maxResults,
            };
            pass.SearchIdentity();
            if (entry.SourceKind == ScenarioSourceKind.TextScenario && entry.SourceText != null)
                pass.SearchText(entry.SourceText);
            else
                pass.SearchCommands(entry.Commands);
            if (entry.SourceKind == ScenarioSourceKind.SoScenario ||
                !entry.Diagnostics.Exists(diagnostic => diagnostic.Code == "SCN-LINE-ID-DUPLICATE" || diagnostic.Code == "SCN-CHOICE-ID-SCOPE"))
                pass.SearchBoundIds(entry.Commands);
        }

        /// <summary>The open buffer's ID and path come before its content so identity hits stay first.</summary>
        private static void SearchOpenBuffer(ScenarioTextEditBuffer openBuffer, string needle,
            IDictionary<string, string> displayNames, List<ScenarioSearchResult> results, int maxResults)
        {
            ScenarioSearchPass pass = new ScenarioSearchPass
            {
                ScenarioId = openBuffer.ScenarioId,
                AssetGuid = openBuffer.AssetGuid,
                SourceKind = ScenarioSourceKind.TextScenario,
                AssetPath = openBuffer.AssetPath,
                FromWorkingBuffer = true,
                WorkingBufferIsDirty = openBuffer.IsDirty,
                Needle = needle,
                DisplayNames = displayNames,
                Results = results,
                MaxResults = maxResults,
            };
            pass.SearchIdentity();
            pass.SearchText(openBuffer.Text);
            if (openBuffer.HasResolvedIds && openBuffer.Document?.Text == openBuffer.Text)
                pass.SearchBoundIds(openBuffer.Commands);
        }

        private static bool IsReplacedByOpenBuffer(ScenarioProjectIndexEntry entry, ScenarioTextEditBuffer openBuffer)
        {
            if (openBuffer == null || entry == null) return false;
            if (!string.IsNullOrEmpty(openBuffer.AssetPath) &&
                string.Equals(entry.AssetPath, openBuffer.AssetPath, StringComparison.Ordinal))
                return true;
            if (!string.IsNullOrEmpty(openBuffer.AssetGuid) &&
                string.Equals(entry.AssetGuid, openBuffer.AssetGuid, StringComparison.Ordinal))
                return true;
            return !string.IsNullOrEmpty(openBuffer.ScenarioId) &&
                   string.Equals(entry.ScenarioId, openBuffer.ScenarioId, StringComparison.Ordinal);
        }

        /// <summary>
        /// One search pass over a single scenario: the needle being searched for, the scenario
        /// identity stamped on every hit, and the shared result list the hits land in.
        /// </summary>
        private sealed class ScenarioSearchPass
        {
            public string ScenarioId;
            public string AssetGuid;
            public ScenarioSourceKind SourceKind;
            public string AssetPath;
            public bool FromWorkingBuffer;
            public bool WorkingBufferIsDirty;
            public string Needle;
            public IDictionary<string, string> DisplayNames;
            public List<ScenarioSearchResult> Results;
            public int MaxResults;

            private bool IsFull => Results.Count >= MaxResults;

            /// <summary>Hits on the scenario's own ID and file path.</summary>
            public void SearchIdentity()
            {
                if (Contains(ScenarioId, Needle)) AddHit(ScenarioSearchMatchKind.ScenarioId, ScenarioId);
                if (Contains(AssetPath, Needle)) AddHit(ScenarioSearchMatchKind.AssetPath, AssetPath);
            }

            public void SearchText(string text)
            {
                if (string.IsNullOrEmpty(text)) return;
                string[] lines = text.Split('\n');
                for (int lineIndex = 0; lineIndex < lines.Length && !IsFull; lineIndex++)
                {
                    string rawLine = lines[lineIndex].TrimEnd('\r');
                    string trimmed = rawLine.Trim();
                    if (trimmed.Length == 0) continue;
                    int lineNumber = lineIndex + 1;

                    if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
                        trimmed.StartsWith("#", StringComparison.Ordinal))
                    {
                        // Comments stay searchable through raw source lines.
                        AddTextHit(ScenarioSearchMatchKind.Comment, rawLine, trimmed, lineNumber);
                        continue;
                    }

                    if (trimmed.StartsWith("@", StringComparison.Ordinal))
                    {
                        SearchCommandLine(rawLine, trimmed, lineNumber);
                        continue;
                    }

                    SearchDialogueLine(rawLine, trimmed, lineNumber);
                }
            }

            private void SearchCommandLine(string rawLine, string trimmed, int lineNumber)
            {
                int keywordEnd = 1;
                while (keywordEnd < trimmed.Length && !char.IsWhiteSpace(trimmed[keywordEnd])) keywordEnd++;
                string keyword = trimmed.Substring(1, keywordEnd - 1);
                AddTextHit(ScenarioSearchMatchKind.CommandKeyword, rawLine, keyword, lineNumber);

                // Command type names are searchable alongside keywords for discovered commands.
                ScenarioTextCommandDescriptor descriptor = ScenarioTextParser.FindDescriptor(keyword);
                if (descriptor?.CommandType != null)
                    AddTextHit(ScenarioSearchMatchKind.CommandKeyword, rawLine, descriptor.CommandType.Name, lineNumber);

                // @set has no named arguments: the rest of the line is one assignment list.
                if (descriptor?.CommandType == typeof(CommandSetVariable))
                {
                    AddAssignmentTextHits(rawLine, trimmed.Substring(keywordEnd), lineNumber);
                    return;
                }

                foreach (KeyValuePair<string, string> argument in EnumerateNamedArguments(trimmed))
                    AddNamedArgumentHits(argument, rawLine, lineNumber);

                SearchPositionalArguments(rawLine, trimmed, descriptor, lineNumber);
            }

            private void AddNamedArgumentHits(KeyValuePair<string, string> argument, string rawLine, int lineNumber)
            {
                if (string.Equals(argument.Key, "set", StringComparison.OrdinalIgnoreCase))
                {
                    AddAssignmentTextHits(rawLine, argument.Value, lineNumber);
                    return;
                }

                if (string.Equals(argument.Key, "if", StringComparison.OrdinalIgnoreCase))
                {
                    AddIfConditionHits(rawLine, argument.Value, lineNumber);
                    return;
                }

                ScenarioSearchMatchKind kind = ClassifyArgument(argument.Key, argument.Value, out string matchedText);
                if (kind == ScenarioSearchMatchKind.ConditionKey)
                {
                    foreach (string conditionKey in EnumerateConditionKeys(argument.Value))
                        AddTextHit(ScenarioSearchMatchKind.ConditionKey, rawLine, conditionKey, lineNumber);
                    return;
                }

                AddTextHit(kind, rawLine, matchedText, lineNumber);
            }

            /// <summary>Variable names inside an if: expression are condition keys; the whole expression is a command value.</summary>
            private void AddIfConditionHits(string rawLine, string conditionText, int lineNumber)
            {
                if (ScenarioExpression.TryParse(conditionText, out ScenarioExpression condition, out _))
                    foreach (string key in condition.VariableKeys)
                        AddTextHit(ScenarioSearchMatchKind.ConditionKey, rawLine, key, lineNumber);
                AddTextHit(ScenarioSearchMatchKind.CommandValue, rawLine, conditionText, lineNumber);
            }

            /// <summary>Variable names in an assignment list are variable hits; values are command values.</summary>
            private void AddAssignmentTextHits(string rawLine, string assignmentText, int lineNumber)
            {
                if (!ScenarioTextParser.TryParseAssignments(assignmentText, out List<VariableAssignment> assignments, out _))
                {
                    AddTextHit(ScenarioSearchMatchKind.CommandValue, rawLine, assignmentText.Trim(), lineNumber);
                    return;
                }

                foreach (VariableAssignment assignment in assignments)
                {
                    AddTextHit(ScenarioSearchMatchKind.VariableKey, rawLine, assignment.VariableKey, lineNumber);
                    if (assignment.ValueKind == VariableValueKind.Expression &&
                        assignment.TryGetExpression(out ScenarioExpression expression, out _))
                        foreach (string key in expression.VariableKeys)
                            AddTextHit(ScenarioSearchMatchKind.VariableKey, rawLine, key, lineNumber);
                    AddTextHit(assignment.ValueKind == VariableValueKind.Variable
                            ? ScenarioSearchMatchKind.VariableKey
                            : ScenarioSearchMatchKind.CommandValue,
                        rawLine, assignment.Value, lineNumber);
                }
            }

            /// <summary>
            /// Searches accepted positional argument syntax using the parser's own command
            /// descriptors, so search never grows an independent text grammar.
            /// </summary>
            private void SearchPositionalArguments(string rawLine, string trimmed,
                ScenarioTextCommandDescriptor descriptor, int lineNumber)
            {
                List<string> positional = CollectPositionalTokens(trimmed);
                for (int positionIndex = 0; positionIndex < positional.Count && !IsFull; positionIndex++)
                {
                    string token = positional[positionIndex];
                    string argumentName = FindPositionalArgumentName(descriptor, positionIndex, positional.Count);
                    ScenarioSearchMatchKind kind = ClassifyArgument(argumentName, token, out string matchedText);
                    if (kind == ScenarioSearchMatchKind.ConditionKey)
                    {
                        foreach (string conditionKey in EnumerateConditionKeys(token))
                            AddTextHit(ScenarioSearchMatchKind.ConditionKey, rawLine, conditionKey, lineNumber);
                        continue;
                    }

                    AddTextHit(kind, rawLine, matchedText, lineNumber);
                }
            }

            private void SearchDialogueLine(string rawLine, string trimmed, int lineNumber)
            {
                int colonIndex = trimmed.IndexOf(':');
                if (colonIndex > 0)
                {
                    string speaker = trimmed.Substring(0, colonIndex).Trim();
                    string dialogue = trimmed.Substring(colonIndex + 1).Trim();
                    AddTextHit(ScenarioSearchMatchKind.SpeakerId, rawLine, speaker, lineNumber);
                    AddTextHit(ScenarioSearchMatchKind.SpeakerName, rawLine, ResolveDisplayName(DisplayNames, speaker),
                        lineNumber);
                    AddTextHit(ScenarioSearchMatchKind.Dialogue, rawLine, dialogue, lineNumber);
                    return;
                }

                // Malformed or continuation source stays searchable as raw dialogue text.
                AddTextHit(ScenarioSearchMatchKind.Dialogue, rawLine, trimmed, lineNumber);
            }

            public void SearchCommands(IReadOnlyList<CommandBase> commands)
            {
                if (commands == null) return;
                for (int commandIndex = 0; commandIndex < commands.Count && !IsFull; commandIndex++)
                {
                    CommandBase command = commands[commandIndex];
                    if (command == null) continue;
                    AddCommandHit(ScenarioSearchMatchKind.CommandKeyword, GetCommandKeyword(command), commandIndex);

                    switch (command)
                    {
                        case CommandTextDialogue dialogue:
                            AddCommandHit(ScenarioSearchMatchKind.SpeakerId, dialogue.SpeakerId, commandIndex);
                            AddCommandHit(ScenarioSearchMatchKind.SpeakerName,
                                ResolveDisplayName(DisplayNames, dialogue.SpeakerId), commandIndex);
                            AddCommandHit(ScenarioSearchMatchKind.Dialogue, dialogue.DialogueLine, commandIndex);
                            break;
                        case CommandChoice choice:
                            SearchChoiceEntries(choice, commandIndex);
                            break;
                        case CommandSetVariable setVariable:
                            SearchAssignments(setVariable.Assignments, commandIndex);
                            break;
                        case CommandGoToTextScenario goToText:
                            AddCommandHit(ScenarioSearchMatchKind.TargetId, goToText.TargetTextScenarioId, commandIndex);
                            break;
                        case CommandGoToScenario goTo:
                            AddCommandHit(ScenarioSearchMatchKind.TargetId, goTo.TargetScenarioId, commandIndex);
                            break;
                        case CommandNestTextScenario nestText:
                            AddCommandHit(ScenarioSearchMatchKind.TargetId, nestText.TargetTextScenarioId, commandIndex);
                            break;
                        case CommandNestScenario nest:
                            AddCommandHit(ScenarioSearchMatchKind.TargetId, nest.TargetScenarioId, commandIndex);
                            break;
                        case CommandPlayTextScenario playText:
                            AddCommandHit(ScenarioSearchMatchKind.TargetId,
                                playText.ScenarioAsset != null ? playText.ScenarioAsset.name : null, commandIndex);
                            break;
                        case CommandBranchBase branch:
                            SearchBranch(branch.ScenarioIdIfTrue, branch.ScenarioIdIfFalse, branch.Condition, commandIndex);
                            break;
                        case CommandLog log:
                            AddCommandHit(ScenarioSearchMatchKind.CommandValue, log.Message, commandIndex);
                            break;
                        case CommandSetGameObject setGameObject:
                            AddCommandHit(ScenarioSearchMatchKind.CommandValue, setGameObject.TargetName, commandIndex);
                            break;
                        default:
                            AddCommandHit(ScenarioSearchMatchKind.CommandValue, command.ToString(), commandIndex);
                            break;
                    }
                }
            }

            private void SearchChoiceEntries(CommandChoice choice, int commandIndex)
            {
                if (choice.Choices == null) return;
                for (int entryIndex = 0; entryIndex < choice.Choices.Count && !IsFull; entryIndex++)
                {
                    ChoiceEntry entry = choice.Choices[entryIndex];
                    if (entry == null) continue;
                    AddCommandHit(ScenarioSearchMatchKind.ChoiceLabel, entry.Label, commandIndex);
                    AddCommandHit(ScenarioSearchMatchKind.TargetId, entry.ResolvedTargetId, commandIndex);
                    SearchConditionKeys(entry.AvailabilityCondition, commandIndex);
                    SearchAssignments(entry.Assignments, commandIndex);
                }
            }

            private void SearchAssignments(List<VariableAssignment> assignments, int commandIndex)
            {
                if (assignments == null) return;
                for (int index = 0; index < assignments.Count && !IsFull; index++)
                {
                    VariableAssignment assignment = assignments[index];
                    if (assignment == null) continue;
                    AddCommandHit(ScenarioSearchMatchKind.VariableKey, assignment.VariableKey, commandIndex);
                    if (assignment.ValueKind == VariableValueKind.Expression &&
                        assignment.TryGetExpression(out ScenarioExpression expression, out _))
                        foreach (string key in expression.VariableKeys)
                            AddCommandHit(ScenarioSearchMatchKind.VariableKey, key, commandIndex);
                    AddCommandHit(assignment.ValueKind == VariableValueKind.Variable
                            ? ScenarioSearchMatchKind.VariableKey
                            : ScenarioSearchMatchKind.CommandValue,
                        assignment.Value, commandIndex);
                }
            }

            private void SearchBranch(string trueId, string falseId, ConditionGroup condition, int commandIndex)
            {
                AddCommandHit(ScenarioSearchMatchKind.TargetId, trueId, commandIndex);
                AddCommandHit(ScenarioSearchMatchKind.TargetId, falseId, commandIndex);
                SearchConditionKeys(condition, commandIndex);
            }

            private void SearchConditionKeys(ConditionGroup condition, int commandIndex)
            {
                if (condition != null && condition.UsesExpression)
                {
                    if (condition.TryGetExpression(out ScenarioExpression expression, out _))
                        foreach (string key in expression.VariableKeys)
                            AddCommandHit(ScenarioSearchMatchKind.ConditionKey, key, commandIndex);
                    AddCommandHit(ScenarioSearchMatchKind.CommandValue, condition.Expression, commandIndex);
                    return;
                }

                if (condition?.Conditions == null) return;
                for (int index = 0; index < condition.Conditions.Count && !IsFull; index++)
                {
                    ScenarioCondition item = condition.Conditions[index];
                    if (item == null) continue;
                    AddCommandHit(ScenarioSearchMatchKind.ConditionKey, item.VariableKey, commandIndex);
                    AddCommandHit(ScenarioSearchMatchKind.CommandValue, item.CompareValue, commandIndex);
                }
            }

            public void SearchBoundIds(IReadOnlyList<CommandBase> commands)
            {
                SearchLineIdBindings(commands);
                SearchChoiceIds(commands);
            }

            private void SearchLineIdBindings(IReadOnlyList<CommandBase> commands)
            {
                foreach (ScenarioTextId binding in ScenarioTextIds.GetLocations(commands))
                {
                    if (IsFull) return;
                    if (!Contains(binding.Id, Needle)) continue;
                    AddBoundIdResult(commands, ScenarioSearchMatchKind.LineId, binding.Kind, binding.Id,
                        binding.CommandIndex, binding.ChoiceIndex);
                }
            }

            private void SearchChoiceIds(IReadOnlyList<CommandBase> commands)
            {
                for (int commandIndex = 0; commandIndex < commands.Count; commandIndex++)
                {
                    if (commands[commandIndex] is not CommandChoice choice || choice.Choices == null) continue;
                    for (int option = 0; option < choice.Choices.Count; option++)
                    {
                        if (IsFull) return;
                        string choiceId = choice.Choices[option]?.ChoiceId;
                        if (string.IsNullOrEmpty(choiceId) || !Contains(choiceId, Needle)) continue;
                        AddBoundIdResult(commands, ScenarioSearchMatchKind.ChoiceId, "Choice", choiceId, commandIndex,
                            option);
                    }
                }
            }

            private void AddBoundIdResult(IReadOnlyList<CommandBase> commands, ScenarioSearchMatchKind matchKind,
                string idKind, string id, int commandIndex, int choiceIndex)
            {
                int line = SourceKind == ScenarioSourceKind.TextScenario ? commands[commandIndex].SourceLine : 0;
                if (line > 0 && choiceIndex >= 0) line += choiceIndex;
                AddHit(matchKind, ScenarioId + " / " + idKind + " / " + id, line, line > 0 ? 1 : 0, commandIndex);
            }

            private void AddTextHit(ScenarioSearchMatchKind kind, string rawLine, string value, int line)
            {
                if (Contains(value, Needle)) AddHit(kind, BuildExcerpt(value, Needle), line, FindMatchColumn(rawLine, value, Needle));
            }

            private void AddCommandHit(ScenarioSearchMatchKind kind, string value, int commandIndex)
            {
                if (Contains(value, Needle)) AddHit(kind, BuildExcerpt(value, Needle), commandIndex: commandIndex);
            }

            /// <summary>One hit stamped with this pass's scenario identity; duplicates of an earlier hit are dropped.</summary>
            private void AddHit(ScenarioSearchMatchKind kind, string excerpt, int line = 0, int column = 0, int commandIndex = -1)
            {
                Add(Results, MaxResults, new ScenarioSearchResult
                {
                    ScenarioId = ScenarioId,
                    AssetGuid = AssetGuid,
                    SourceKind = SourceKind,
                    FromWorkingBuffer = FromWorkingBuffer,
                    WorkingBufferIsDirty = WorkingBufferIsDirty,
                    AssetPath = AssetPath,
                    MatchKind = kind,
                    Excerpt = excerpt,
                    Line = line,
                    Column = column,
                    CommandIndex = commandIndex,
                });
            }
        }

        private static string FindPositionalArgumentName(ScenarioTextCommandDescriptor descriptor,
            int positionIndex, int tokenCount)
        {
            if (descriptor == null) return null;
            List<RuntimeArgumentDescriptor> byPosition = new List<RuntimeArgumentDescriptor>();
            for (int index = 0; index < descriptor.Arguments.Count; index++)
            {
                RuntimeArgumentDescriptor argument = descriptor.Arguments[index];
                if (argument.Position >= 0) byPosition.Add(argument);
            }

            byPosition.Sort(static (left, right) => left.Position.CompareTo(right.Position));
            // @choice uses an optional leading ID, so trailing positions align from the end.
            if (string.Equals(descriptor.Keyword, "choice", StringComparison.Ordinal) && tokenCount >= 2 &&
                positionIndex == 0)
                return "id";
            return positionIndex < byPosition.Count ? byPosition[positionIndex].Name : null;
        }

        private static List<string> CollectPositionalTokens(string line)
        {
            List<string> positional = new List<string>();
            List<string> tokens = SplitArgumentTokens(line, out string keyword);
            foreach (string token in tokens)
                if (ScenarioTextParser.FindNamedArgumentColon(token, keyword) < 0) positional.Add(Unquote(token));
            return positional;
        }

        /// <summary>Splits a command line into its argument tokens the way the parser does; the keyword is returned without '@'.</summary>
        private static List<string> SplitArgumentTokens(string line, out string keyword)
        {
            keyword = null;
            List<string> tokens = new List<string>();
            foreach (string token in ScenarioTextParser.SplitArguments(line))
            {
                if (keyword == null && token.StartsWith("@", StringComparison.Ordinal)) keyword = token.Substring(1);
                else tokens.Add(token);
            }
            return tokens;
        }

        /// <summary>Removes the outer quotes of a token value; escapes stay as written.</summary>
        private static string Unquote(string value)
        {
            return value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"'
                ? value.Substring(1, value.Length - 2)
                : value;
        }

        private static ScenarioSearchMatchKind ClassifyArgument(string name, string value, out string matchedText)
        {
            matchedText = value;
            if (string.Equals(name, "key", StringComparison.OrdinalIgnoreCase))
                return ScenarioSearchMatchKind.VariableKey;
            if (string.Equals(name, "label", StringComparison.OrdinalIgnoreCase))
                return ScenarioSearchMatchKind.ChoiceLabel;
            if (string.Equals(name, "condition", StringComparison.OrdinalIgnoreCase))
                return ScenarioSearchMatchKind.ConditionKey;
            if (string.Equals(name, "scenario", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "false", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "target", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "name", StringComparison.OrdinalIgnoreCase))
                return ScenarioSearchMatchKind.TargetId;
            return ScenarioSearchMatchKind.CommandValue;
        }

        internal static IEnumerable<KeyValuePair<string, string>> EnumerateNamedArguments(string line)
        {
            List<string> tokens = SplitArgumentTokens(line, out string keyword);
            foreach (string token in tokens)
            {
                int colon = ScenarioTextParser.FindNamedArgumentColon(token, keyword);
                if (colon <= 0) continue;
                yield return new KeyValuePair<string, string>(token.Substring(0, colon), Unquote(token.Substring(colon + 1)));
            }
        }

        internal static IEnumerable<string> EnumerateConditionKeys(string conditionText)
        {
            foreach (string part in SplitEscaped(conditionText, ';'))
            {
                string key = FirstEscapedPart(part, ':');
                if (!string.IsNullOrEmpty(key)) yield return UnescapeConditionPart(key);
            }
        }

        private static IEnumerable<string> SplitEscaped(string value, char separator)
        {
            if (string.IsNullOrEmpty(value)) yield break;
            StringBuilder builder = new StringBuilder();
            for (int index = 0; index < value.Length; index++)
            {
                char current = value[index];
                if (current == '\\' && index + 1 < value.Length)
                {
                    builder.Append(current);
                    index++;
                    builder.Append(value[index]);
                    continue;
                }

                if (current == separator)
                {
                    yield return builder.ToString();
                    builder.Clear();
                    continue;
                }

                builder.Append(current);
            }

            if (builder.Length > 0) yield return builder.ToString();
        }

        private static string FirstEscapedPart(string value, char separator)
        {
            for (int index = 0; index < value.Length; index++)
            {
                char current = value[index];
                if (current == '\\' && index + 1 < value.Length)
                {
                    index++;
                    continue;
                }

                if (current == separator) return value.Substring(0, index);
            }

            return value;
        }

        private static string UnescapeConditionPart(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            StringBuilder builder = new StringBuilder(value.Length);
            for (int index = 0; index < value.Length; index++)
            {
                if (value[index] == '\\' && index + 1 < value.Length)
                {
                    index++;
                    builder.Append(value[index]);
                    continue;
                }

                builder.Append(value[index]);
            }

            return builder.ToString();
        }

        private static string GetCommandKeyword(CommandBase command)
        {
            if (ScenarioCommandCatalog.TryGetDescriptor(command.GetType(), out ScenarioCommandDescriptor descriptor))
                return descriptor.Keyword;
            return command.GetType().Name;
        }

        /// <summary>Preserves the exact match column within the source line when it can be located.</summary>
        private static int FindMatchColumn(string rawLine, string value, string needle)
        {
            if (string.IsNullOrEmpty(rawLine) || string.IsNullOrEmpty(value) || string.IsNullOrEmpty(needle))
                return 0;
            int valueOffset = rawLine.IndexOf(value, StringComparison.Ordinal);
            if (valueOffset < 0)
            {
                int matchIndex = value.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
                return matchIndex >= 0 ? matchIndex + 1 : 0;
            }

            int matchInValue = value.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            return matchInValue >= 0 ? valueOffset + matchInValue + 1 : valueOffset + 1;
        }

        private static void Add(List<ScenarioSearchResult> results, int maxResults, ScenarioSearchResult result)
        {
            if (results.Count >= maxResults) return;
            for (int index = 0; index < results.Count; index++)
            {
                ScenarioSearchResult existing = results[index];
                if (existing.MatchKind == result.MatchKind && existing.CommandIndex == result.CommandIndex &&
                    existing.Line == result.Line && existing.ScenarioId == result.ScenarioId &&
                    string.Equals(existing.Excerpt, result.Excerpt, StringComparison.Ordinal)) return;
            }

            results.Add(result);
        }

        private static bool Contains(string value, string needle)
        {
            return !string.IsNullOrEmpty(value) && !string.IsNullOrEmpty(needle) &&
                   value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string BuildExcerpt(string value, string needle)
        {
            string singleLine = (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            const int maxLength = 96;
            int matchIndex = singleLine.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (matchIndex < 0) matchIndex = 0;
            int start = Math.Max(0, matchIndex - 24);
            if (start > 0)
            {
                int spaceIndex = singleLine.IndexOf(' ', start);
                if (spaceIndex >= 0 && spaceIndex < matchIndex) start = spaceIndex + 1;
            }

            int length = Math.Min(maxLength, singleLine.Length - start);
            string excerpt = singleLine.Substring(start, length).Trim();
            if (start > 0) excerpt = "... " + excerpt;
            if (start + length < singleLine.Length) excerpt += " ...";
            return excerpt;
        }

        private static string ResolveDisplayName(IDictionary<string, string> displayNames, string speakerId)
        {
            if (string.IsNullOrEmpty(speakerId) || displayNames == null) return speakerId;
            return displayNames.TryGetValue(speakerId.ToUpperInvariant(), out string displayName) &&
                   !string.IsNullOrEmpty(displayName)
                ? displayName
                : speakerId;
        }

        private static Dictionary<string, string> LoadSpeakerDisplayNames()
        {
            Dictionary<string, string> displayNames = new Dictionary<string, string>(StringComparer.Ordinal);
            List<CharacterProfile> characters = ScenarioCharacterCatalog.LoadProfiles();
            for (int index = 0; index < characters.Count; index++)
                displayNames[characters[index].Id.ToUpperInvariant()] = ScenarioCharacterCatalog.EditorName(characters[index]);
            return displayNames;
        }
    }
}