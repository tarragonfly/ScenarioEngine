using System;
using System.Collections.Generic;
using System.Linq;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    public sealed class ScenarioCompletionItem
    {
        public string Label;
        public string InsertText;
        public string Detail;
        public int ReplacementStart;
        public int ReplacementLength;
    }

    public static class ScenarioCompletionService
    {
        public static List<ScenarioCompletionItem> GetCompletions(string source, int cursorIndex)
        {
            string text = source ?? string.Empty;
            int cursor = Math.Max(0, Math.Min(cursorIndex, text.Length));
            int lineStart = text.LastIndexOf('\n', Math.Max(0, cursor - 1));
            lineStart = lineStart < 0 ? 0 : lineStart + 1;
            string beforeCursor = text.Substring(lineStart, cursor - lineStart);
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;

            List<ScenarioCompletionItem> speakers = SpeakerCompletions(beforeCursor, lineStart);
            if (speakers.Count > 0) return speakers;
            if (TryGetVariableListCompletions(text, beforeCursor, lineStart, cursor, index,
                    out List<ScenarioCompletionItem> listItems)) return listItems;
            if (TryGetCompletionContext(beforeCursor, lineStart, cursor, out CompletionContext completion))
                return CommandLineCompletions(text, cursor, lineStart, index, completion);
            return new List<ScenarioCompletionItem>();
        }

        private static List<ScenarioCompletionItem> CommandLineCompletions(string source, int cursor, int lineStart,
            ScenarioProjectIndex index, CompletionContext completion)
        {
            ExtendReplacement(source, cursor, ref completion);
            MergeFollowingArguments(source, lineStart, ref completion);
            if (completion.IsKeyword) return CommandKeywordCompletions(completion);
            if (completion.IsArgument) return ArgumentCompletions(completion);
            if (TryGetArgument(completion.Keyword, completion.ArgumentName, out ScenarioTextArgumentDescriptor argument) &&
                argument.EnumValues.Length > 0)
                return EnumCompletions(completion, argument.EnumValues);
            if (TryGetShowCharacterDescriptor(completion.Keyword, out ScenarioCommandDescriptor showCharacter) &&
                IsArgumentOfField(showCharacter, nameof(CommandShowCharacter.Pose), completion.ArgumentName))
                return PoseCompletions(source, lineStart, showCharacter, completion);
            if (string.Equals(completion.ArgumentName, "key", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(completion.ArgumentName, "condition", StringComparison.OrdinalIgnoreCase))
                return VariableCompletions(index, completion);
            if (IsScenarioTargetArgument(completion.ArgumentName)) return ScenarioCompletions(index, completion);
            return new List<ScenarioCompletionItem>();
        }

        private static void ExtendReplacement(string source, int cursor, ref CompletionContext context)
        {
            bool inQuotes = false;
            for (int index = context.ReplacementStart; index < cursor; index++)
            {
                if (source[index] == '"' && !ScenarioTextParser.IsEscaped(source, index)) inQuotes = !inQuotes;
            }
            int end = cursor;
            while (end < source.Length && source[end] != '\r' && source[end] != '\n')
            {
                char current = source[end];
                if (current == '"' && !ScenarioTextParser.IsEscaped(source, end))
                {
                    inQuotes = !inQuotes;
                    end++;
                    continue;
                }
                if (!inQuotes && context.IsArgument && current == ':')
                {
                    end++;
                    break;
                }
                if (!inQuotes && char.IsWhiteSpace(current)) break;
                end++;
            }
            context.ReplacementLength = end - context.ReplacementStart;
        }

        private static void MergeFollowingArguments(string source, int lineStart, ref CompletionContext context)
        {
            if (context.IsKeyword) return;
            int lineEnd = source.IndexOf('\n', lineStart);
            if (lineEnd < 0) lineEnd = source.Length;
            string fullLine = source.Substring(lineStart, lineEnd - lineStart);
            string trimmedLine = fullLine.TrimStart();
            int separator = trimmedLine.IndexOfAny(s_spaceOrTab);
            if (separator < 0) return;
            int argumentsStart = lineStart + fullLine.Length - trimmedLine.Length + separator + 1;
            HashSet<string> allArguments;
            if (context.IsArgument)
            {
                int followingStart = context.ReplacementStart + context.ReplacementLength;
                followingStart = FindTokenEnd(source, followingStart, lineEnd);
                allArguments = FindExistingArguments(source.Substring(followingStart, lineEnd - followingStart), context.Keyword, null);
                string argumentsWithoutActive = source.Substring(argumentsStart,
                                                    context.ReplacementStart - argumentsStart) + " " +
                                                source.Substring(followingStart, lineEnd - followingStart);
                context.PositionalArgumentCount = CountPositionalArguments(argumentsWithoutActive, context.Keyword,
                    out context.FirstPositionalArgument);
            }
            else
            {
                string arguments = source.Substring(argumentsStart, lineEnd - argumentsStart);
                allArguments = FindExistingArguments(arguments, context.Keyword, context.ArgumentName);
                context.PositionalArgumentCount = CountPositionalArguments(arguments, context.Keyword, out context.FirstPositionalArgument);
            }
            context.ExistingArguments ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            context.ExistingArguments.UnionWith(allArguments);
        }

        private static int FindTokenEnd(string source, int start, int lineEnd)
        {
            bool inQuotes = false;
            int end = start;
            while (end < lineEnd)
            {
                if (source[end] == '"' && !ScenarioTextParser.IsEscaped(source, end)) inQuotes = !inQuotes;
                else if (!inQuotes && char.IsWhiteSpace(source[end])) break;
                end++;
            }
            return end;
        }

        private static List<ScenarioCompletionItem> CommandKeywordCompletions(CompletionContext context)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                string keyword = descriptors[descriptorIndex].Keyword;
                if (string.IsNullOrWhiteSpace(keyword)) continue;
                if (keyword.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                    result.Add(Item(context, $"@{keyword}", keyword, descriptors[descriptorIndex].MenuPath));
                for (int aliasIndex = 0; aliasIndex < descriptors[descriptorIndex].Aliases.Length; aliasIndex++)
                {
                    string alias = descriptors[descriptorIndex].Aliases[aliasIndex];
                    if (!alias.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    result.Add(Item(context, $"@{alias}", alias, $"Alias for @{keyword}"));
                }
            }

            return result;
        }

        private static List<ScenarioCompletionItem> ArgumentCompletions(CompletionContext context)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                ScenarioCommandDescriptor descriptor = descriptors[descriptorIndex];
                if (!MatchesKeyword(descriptor, context.Keyword)) continue;
                for (int argumentIndex = 0; argumentIndex < descriptor.TextArguments.Count; argumentIndex++)
                {
                    ScenarioTextArgumentDescriptor argument = descriptor.TextArguments[argumentIndex];
                    if (IsArgumentPresent(context.ExistingArguments, argument)) continue;
                    if (IsOccupiedPositionally(context, descriptor, argument)) continue;
                    AddArgumentNameItems(result, context, argument);
                }
            }

            return result;
        }

        private static void AddArgumentNameItems(List<ScenarioCompletionItem> result, CompletionContext context,
            ScenarioTextArgumentDescriptor argument)
        {
            if (argument.Name.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                result.Add(Item(context, argument.Name, argument.Name + ":", argument.ValueType.ToString()));
            for (int aliasIndex = 0; aliasIndex < argument.Aliases.Length; aliasIndex++)
            {
                string alias = argument.Aliases[aliasIndex];
                if (!alias.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(Item(context, alias, alias + ":", $"Alias for {argument.Name}"));
            }
        }

        private static bool MatchesKeyword(ScenarioCommandDescriptor descriptor, string keyword)
        {
            if (string.Equals(descriptor.Keyword, keyword, StringComparison.OrdinalIgnoreCase)) return true;
            for (int aliasIndex = 0; aliasIndex < descriptor.Aliases.Length; aliasIndex++)
                if (string.Equals(descriptor.Aliases[aliasIndex], keyword, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool MatchesArgumentName(ScenarioTextArgumentDescriptor argument, string argumentName)
        {
            if (string.Equals(argument.Name, argumentName, StringComparison.OrdinalIgnoreCase)) return true;
            for (int aliasIndex = 0; aliasIndex < argument.Aliases.Length; aliasIndex++)
                if (string.Equals(argument.Aliases[aliasIndex], argumentName, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static List<ScenarioCompletionItem> EnumCompletions(CompletionContext context, string[] values)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            for (int valueIndex = 0; valueIndex < values.Length; valueIndex++)
            {
                string value = values[valueIndex];
                if (!value.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(Item(context, value, FormatValue(context, value)));
            }

            return result;
        }

        private static bool TryGetShowCharacterDescriptor(string keyword, out ScenarioCommandDescriptor showCharacter)
        {
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                showCharacter = descriptors[descriptorIndex];
                if (showCharacter.Type == typeof(CommandShowCharacter) && MatchesKeyword(showCharacter, keyword)) return true;
            }

            showCharacter = null;
            return false;
        }

        private static bool IsArgumentOfField(ScenarioCommandDescriptor descriptor, string fieldName, string argumentName) =>
            descriptor.TextArguments.Exists(argument => argument.Field?.Name == fieldName && MatchesArgumentName(argument, argumentName));

        private static List<ScenarioCompletionItem> PoseCompletions(string source, int lineStart, ScenarioCommandDescriptor showCharacter,
            CompletionContext context)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            CharacterRecord record = ScenarioCharacterCatalog.FindRecord(FindCharacterIdOnLine(source, lineStart, showCharacter, context.Keyword));
            if (record == null) return result;
            foreach (string pose in ScenarioCastFacts.ScriptPoseNames(record).Distinct(StringComparer.Ordinal))
            {
                if (pose.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase))
                    result.Add(Item(context, pose, FormatValue(context, pose)));
            }

            return result;
        }

        private static string FindCharacterIdOnLine(string source, int lineStart, ScenarioCommandDescriptor showCharacter, string keyword)
        {
            int lineEnd = source.IndexOf('\n', lineStart);
            string line = source.Substring(lineStart, (lineEnd < 0 ? source.Length : lineEnd) - lineStart).Trim();
            int separator = line.IndexOfAny(s_spaceOrTab);
            if (separator < 0) return null;

            string firstPositionalArgument = null;
            foreach (string token in ScenarioTextParser.SplitArguments(line.Substring(separator + 1)))
            {
                int colon = ScenarioTextParser.FindNamedArgumentColon(token, keyword);
                if (colon < 0) firstPositionalArgument ??= token.Trim('"');
                else if (IsArgumentOfField(showCharacter, nameof(CommandShowCharacter.CharacterId), token.Substring(0, colon)))
                    return token.Substring(colon + 1).Trim('"');
            }

            return firstPositionalArgument;
        }

        private static List<ScenarioCompletionItem> VariableCompletions(ScenarioProjectIndex index, CompletionContext context)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            foreach (KeyValuePair<string, string> variable in KnownVariables(index))
            {
                if (!variable.Key.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(Item(context, variable.Key, FormatValue(context, variable.Key), variable.Value));
            }

            return result;
        }

        private static List<KeyValuePair<string, string>> KnownVariables(ScenarioProjectIndex index)
        {
            List<KeyValuePair<string, string>> variables = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, BlackboardPresetEntry> pair in index.VariableSchema)
                variables.Add(new KeyValuePair<string, string>(pair.Key, $"{pair.Value.Type}: {pair.Value.Description}"));
            foreach (KeyValuePair<string, VariableType> pair in index.ValidationInputs.InferredVariables)
                if (!index.VariableSchema.ContainsKey(pair.Key))
                    variables.Add(new KeyValuePair<string, string>(pair.Key, $"{pair.Value} (from scripts)"));
            return variables;
        }

        private static readonly string[] s_assignmentOperators = { "=", "+=", "-=", "?=", "++", "--" };
        private static readonly char[] s_spaceOrTab = { ' ', '\t' };

        private static bool TryGetVariableListCompletions(string source, string line, int lineStart, int cursor,
            ScenarioProjectIndex index, out List<ScenarioCompletionItem> items)
        {
            items = new List<ScenarioCompletionItem>();
            string trimmed = line.TrimStart();
            if (!trimmed.StartsWith("@", StringComparison.Ordinal)) return false;
            int separator = trimmed.IndexOfAny(s_spaceOrTab);
            if (separator < 0) return false;
            int tailStart = line.Length - trimmed.Length + separator + 1;
            string keyword = trimmed.Substring(1, separator - 1);
            if (!TryFindVariableListStart(line, tailStart, keyword, out int listStart, out bool isAssignmentList,
                    out bool isCondition)) return false;

            int entryStart = FindListEntryStart(line, listStart);
            string prefix = line.Substring(entryStart);

            int typedStart = FindTypedNameStart(prefix);
            string before = prefix.Substring(0, typedStart);
            bool isValue = isAssignmentList && before.IndexOf('=') >= 0;
            bool isExpression = isCondition || isValue;
            if (typedStart > 0 && (!isExpression || IsInsideQuotedText(before))) return true;
            string typedName = prefix.Substring(typedStart);
            if (typedName.Length > 0 && char.IsDigit(typedName[0])) return true;

            int replacementStart = lineStart + entryStart + typedStart;
            int replacementEnd = FindVariableNameEnd(source, cursor);
            AddVariableNameItems(items, index, typedName, isAssignmentList, isValue, replacementStart, replacementEnd);
            if (isExpression) AddExpressionFunctionItems(items, typedName, isCondition, replacementStart, replacementEnd);
            return true;
        }

        private static bool TryFindVariableListStart(string line, int tailStart, string keyword, out int listStart,
            out bool isAssignmentList, out bool isCondition)
        {
            isCondition = false;
            if (IsSetKeyword(keyword))
            {
                listStart = tailStart;
                isAssignmentList = true;
                return true;
            }

            listStart = 0;
            isAssignmentList = false;
            string tail = line.Substring(tailStart);
            int openQuote = FindOpenQuote(tail);
            if (openQuote < 1 || tail[openQuote - 1] != ':') return false;
            int nameStart = openQuote - 1;
            while (nameStart > 0 && char.IsLetter(tail[nameStart - 1])) nameStart--;
            string argumentName = tail.Substring(nameStart, openQuote - 1 - nameStart);
            isAssignmentList = string.Equals(argumentName, "set", StringComparison.OrdinalIgnoreCase);
            isCondition = string.Equals(argumentName, "if", StringComparison.OrdinalIgnoreCase);
            if (!isAssignmentList && !isCondition &&
                !string.Equals(argumentName, "condition", StringComparison.OrdinalIgnoreCase)) return false;
            listStart = tailStart + openQuote + 1;
            return true;
        }

        private static int FindOpenQuote(string tail)
        {
            int openQuote = -1;
            for (int position = 0; position < tail.Length; position++)
            {
                if (tail[position] != '"' || ScenarioTextParser.IsEscaped(tail, position)) continue;
                openQuote = openQuote < 0 ? position : -1;
            }
            return openQuote;
        }

        private static int FindListEntryStart(string line, int listStart)
        {
            int entryStart = line.LastIndexOf(';') + 1;
            if (entryStart < listStart) entryStart = listStart;
            while (entryStart < line.Length && char.IsWhiteSpace(line[entryStart])) entryStart++;
            return entryStart;
        }

        private static int FindTypedNameStart(string prefix)
        {
            int typedStart = prefix.Length;
            while (typedStart > 0 && (char.IsLetterOrDigit(prefix[typedStart - 1]) || prefix[typedStart - 1] == '_'))
                typedStart--;
            return typedStart;
        }

        private static int FindVariableNameEnd(string source, int cursor)
        {
            int end = cursor;
            while (end < source.Length && (char.IsLetterOrDigit(source[end]) || source[end] == '_')) end++;
            return end;
        }

        private static void AddVariableNameItems(List<ScenarioCompletionItem> items, ScenarioProjectIndex index,
            string typedName, bool isAssignmentList, bool isValue, int replacementStart, int replacementEnd)
        {
            foreach (KeyValuePair<string, string> variable in KnownVariables(index))
            {
                if (!variable.Key.StartsWith(typedName, StringComparison.OrdinalIgnoreCase)) continue;
                AddListItem(items, variable.Key, variable.Key, variable.Value, replacementStart, replacementEnd);
                if (!isAssignmentList || isValue || !string.Equals(variable.Key, typedName, StringComparison.Ordinal)) continue;
                foreach (string symbol in s_assignmentOperators)
                    AddListItem(items, variable.Key + symbol, variable.Key + symbol, variable.Value, replacementStart,
                        replacementEnd);
            }
        }

        private static void AddExpressionFunctionItems(List<ScenarioCompletionItem> items, string typedName,
            bool isCondition, int replacementStart, int replacementEnd)
        {
            foreach (string function in ScenarioExpression.FunctionNames)
            {
                bool conditionsRejectFunction = isCondition && function == "random";
                if (conditionsRejectFunction) continue;
                if (typedName.Length == 0 || !function.StartsWith(typedName, StringComparison.OrdinalIgnoreCase)) continue;
                AddListItem(items, function + "(", function + "(", "function", replacementStart, replacementEnd);
            }
        }

        private static bool IsInsideQuotedText(string text)
        {
            char open = '\0';
            for (int index = 0; index < text.Length; index++)
            {
                char current = text[index];
                if (current == '\\')
                {
                    index++;
                    continue;
                }
                if (open == '\0' && (current == '\'' || current == '"')) open = current;
                else if (current == open) open = '\0';
            }
            return open != '\0';
        }

        private static bool IsSetKeyword(string keyword)
        {
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int index = 0; index < descriptors.Count; index++)
            {
                ScenarioCommandDescriptor descriptor = descriptors[index];
                if (descriptor.Type != typeof(CommandSetVariable)) continue;
                if (MatchesKeyword(descriptor, keyword)) return true;
            }
            return false;
        }

        private static void AddListItem(List<ScenarioCompletionItem> items, string label, string insertText, string detail,
            int replacementStart, int replacementEnd)
        {
            items.Add(Item(label, insertText, detail, replacementStart, replacementEnd - replacementStart));
        }

        private static ScenarioCompletionItem Item(CompletionContext context, string label, string insertText, string detail = null)
        {
            return Item(label, insertText, detail, context.ReplacementStart, context.ReplacementLength);
        }

        private static ScenarioCompletionItem Item(string label, string insertText, string detail, int replacementStart,
            int replacementLength)
        {
            return new ScenarioCompletionItem
            {
                Label = label,
                InsertText = insertText,
                Detail = detail,
                ReplacementStart = replacementStart,
                ReplacementLength = replacementLength,
            };
        }

        private static List<ScenarioCompletionItem> ScenarioCompletions(ScenarioProjectIndex index, CompletionContext context)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            for (int entryIndex = 0; entryIndex < index.Entries.Count; entryIndex++)
            {
                ScenarioProjectIndexEntry entry = index.Entries[entryIndex];
                if (!entry.ScenarioId.StartsWith(context.Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(Item(context, entry.ScenarioId, FormatValue(context, entry.ScenarioId),
                    entry.SourceKind == ScenarioSourceKind.SoScenario ? "SoScenario" : "Text scenario"));
            }

            return result;
        }

        private static bool IsScenarioTargetArgument(string argument)
        {
            return string.Equals(argument, "scenario", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(argument, "target", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(argument, "true", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(argument, "false", StringComparison.OrdinalIgnoreCase);
        }

        private static bool TryGetCompletionContext(string line, int lineStart, int cursor, out CompletionContext context)
        {
            context = default;
            string trimmed = line.TrimStart();
            if (trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith("#", StringComparison.Ordinal) ||
                !trimmed.StartsWith("@", StringComparison.Ordinal)) return false;
            int separator = trimmed.IndexOfAny(s_spaceOrTab);
            int leadingWhitespace = line.Length - trimmed.Length;
            if (separator < 0)
            {
                context = new CompletionContext
                {
                    IsKeyword = true,
                    Prefix = trimmed.Substring(1),
                    ReplacementStart = lineStart + leadingWhitespace + 1,
                    ReplacementLength = trimmed.Length - 1,
                };
                return true;
            }

            string keyword = trimmed.Substring(1, separator - 1);
            string tail = trimmed.Substring(separator + 1);
            int tokenStart = FindTokenStart(tail);
            string token = tail.Substring(tokenStart);
            int replacementStart = cursor - token.Length;
            int colon = ScenarioTextParser.FindNamedArgumentColon(token, keyword);
            if (colon < 0)
            {
                context = new CompletionContext
                {
                    IsArgument = true,
                    Keyword = keyword,
                    Prefix = token,
                    ReplacementStart = replacementStart,
                    ReplacementLength = token.Length,
                    ExistingArguments = FindExistingArguments(tail, keyword, null),
                };
                return true;
            }

            string argumentName = token.Substring(0, colon);
            string rawValue = token.Substring(colon + 1);
            bool needsQuote = TryGetArgument(keyword, argumentName, out ScenarioTextArgumentDescriptor argument) &&
                              argument.Quote;
            context = new CompletionContext
            {
                Keyword = keyword,
                ArgumentName = argumentName,
                Prefix = rawValue.Trim('"'),
                ReplacementStart = replacementStart + colon + 1,
                ReplacementLength = rawValue.Length,
                ValueNeedsQuote = needsQuote,
                ExistingArguments = FindExistingArguments(tail, keyword, argumentName),
            };
            return true;
        }

        private static bool TryGetArgument(string keyword, string argumentName,
            out ScenarioTextArgumentDescriptor argument)
        {
            IReadOnlyList<ScenarioCommandDescriptor> descriptors = ScenarioCommandCatalog.Descriptors;
            for (int descriptorIndex = 0; descriptorIndex < descriptors.Count; descriptorIndex++)
            {
                ScenarioCommandDescriptor descriptor = descriptors[descriptorIndex];
                if (!MatchesKeyword(descriptor, keyword)) continue;

                for (int argumentIndex = 0; argumentIndex < descriptor.TextArguments.Count; argumentIndex++)
                {
                    ScenarioTextArgumentDescriptor candidate = descriptor.TextArguments[argumentIndex];
                    if (!MatchesArgumentName(candidate, argumentName)) continue;
                    argument = candidate;
                    return true;
                }
            }
            argument = null;
            return false;
        }

        private static int FindTokenStart(string tail)
        {
            bool inQuotes = false;
            int tokenStart = 0;
            for (int index = 0; index < tail.Length; index++)
            {
                if (tail[index] == '"' && !ScenarioTextParser.IsEscaped(tail, index)) inQuotes = !inQuotes;
                else if (!inQuotes && char.IsWhiteSpace(tail[index])) tokenStart = index + 1;
            }
            return tokenStart;
        }

        private static HashSet<string> FindExistingArguments(string tail, string keyword, string activeArgument)
        {
            HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string token in ScenarioTextParser.SplitArguments(tail))
            {
                int colon = ScenarioTextParser.FindNamedArgumentColon(token, keyword);
                if (colon <= 0) continue;
                string name = token.Substring(0, colon);
                if (!string.Equals(name, activeArgument, StringComparison.OrdinalIgnoreCase)) result.Add(name);
            }
            return result;
        }

        private static int CountPositionalArguments(string tail, string keyword, out string firstPositionalArgument)
        {
            int count = 0;
            firstPositionalArgument = null;
            foreach (string token in ScenarioTextParser.SplitArguments(tail))
            {
                if (ScenarioTextParser.FindNamedArgumentColon(token, keyword) >= 0) continue;
                firstPositionalArgument ??= token.Trim('"');
                count++;
            }
            return count;
        }

        private static List<ScenarioCompletionItem> SpeakerCompletions(string line, int lineStart)
        {
            List<ScenarioCompletionItem> result = new List<ScenarioCompletionItem>();
            string prefix = line.TrimStart();
            if (prefix.StartsWith("@", StringComparison.Ordinal) || prefix.StartsWith("#", StringComparison.Ordinal) ||
                prefix.StartsWith("//", StringComparison.Ordinal) || prefix.Contains(":")) return result;
            int leadingWhitespace = line.Length - prefix.Length;
            List<CharacterProfile> characters = ScenarioCharacterCatalog.LoadProfiles();
            for (int index = 0; index < characters.Count; index++)
            {
                CharacterProfile character = characters[index];
                if (!character.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(Item(character.Id, character.Id + ": ", ScenarioCharacterCatalog.EditorName(character), lineStart + leadingWhitespace, prefix.Length));
            }
            return result;
        }

        private static bool IsArgumentPresent(HashSet<string> existing, ScenarioTextArgumentDescriptor argument)
        {
            if (existing == null) return false;
            if (existing.Contains(argument.Name)) return true;
            for (int aliasIndex = 0; aliasIndex < argument.Aliases.Length; aliasIndex++)
            {
                if (existing.Contains(argument.Aliases[aliasIndex])) return true;
            }
            return false;
        }

        private static bool IsOccupiedPositionally(CompletionContext context, ScenarioCommandDescriptor descriptor,
            ScenarioTextArgumentDescriptor argument)
        {
            if (argument.Order < 0 || context.PositionalArgumentCount == 0) return false;
            if (string.Equals(descriptor.Keyword, "choice", StringComparison.OrdinalIgnoreCase))
                return IsChoiceArgumentOccupiedPositionally(context, descriptor, argument);
            int availablePosition = 0;
            for (int index = 0; index < descriptor.TextArguments.Count; index++)
            {
                ScenarioTextArgumentDescriptor candidate = descriptor.TextArguments[index];
                if (candidate.Order < 0 || IsArgumentPresent(context.ExistingArguments, candidate)) continue;
                if (ReferenceEquals(candidate, argument)) return availablePosition < context.PositionalArgumentCount;
                availablePosition++;
            }
            return false;
        }

        private static bool IsChoiceArgumentOccupiedPositionally(CompletionContext context,
            ScenarioCommandDescriptor descriptor, ScenarioTextArgumentDescriptor argument)
        {
            ScenarioTextArgumentDescriptor id = descriptor.TextArguments.Find(candidate => candidate.Name == "id");
            ScenarioTextArgumentDescriptor label = descriptor.TextArguments.Find(candidate => candidate.Name == "label");
            ScenarioTextArgumentDescriptor target = descriptor.TextArguments.Find(candidate => candidate.Name == "target");
            bool hasId = IsArgumentPresent(context.ExistingArguments, id);
            bool hasLabel = IsArgumentPresent(context.ExistingArguments, label);
            bool hasTarget = IsArgumentPresent(context.ExistingArguments, target);
            if (hasLabel && hasTarget) return !hasId && ReferenceEquals(argument, id);

            int position = 0;
            bool idTakesFirstToken = !hasId && context.PositionalArgumentCount >= 2 &&
                                     ChoiceEntry.IsValidChoiceId(context.FirstPositionalArgument);
            if (idTakesFirstToken)
            {
                if (ReferenceEquals(argument, id)) return true;
                position++;
            }
            if (!hasLabel && position < context.PositionalArgumentCount)
            {
                if (ReferenceEquals(argument, label)) return true;
                position++;
            }
            return !hasTarget && position < context.PositionalArgumentCount && ReferenceEquals(argument, target);
        }

        private static string FormatValue(CompletionContext context, string value)
        {
            if (!context.ValueNeedsQuote) return value;
            return $"\"{value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
        }

        private struct CompletionContext
        {
            public bool IsKeyword;
            public bool IsArgument;
            public string Keyword;
            public string ArgumentName;
            public string Prefix;
            public int ReplacementStart;
            public int ReplacementLength;
            public bool ValueNeedsQuote;
            public HashSet<string> ExistingArguments;
            public int PositionalArgumentCount;
            public string FirstPositionalArgument;
        }
    }
}