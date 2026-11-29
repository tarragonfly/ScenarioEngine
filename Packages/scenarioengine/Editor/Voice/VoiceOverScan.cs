using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal sealed class VoiceOverScenarioSource
    {
        public string ScenarioId;
        public string AssetPath;
        public bool IsText;
        public string SourceText;
        public IReadOnlyList<CommandBase> Commands;
    }

    internal sealed class VoiceOverScan
    {
        private readonly List<VoiceOverScenarioSource> _scenarios;
        private readonly CharacterCast _cast;
        private readonly Func<IEnumerable<string>> _listScenarioAssetPaths;
        private readonly Func<VoiceLibrary> _loadCurrentLibrary;
        private string _libraryFingerprint;
        private readonly List<ScenarioVoiceScenario> _resolved = new List<ScenarioVoiceScenario>();
        private readonly Dictionary<string, DateTime> _clipCreatedUtc = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        private List<VoiceFolderClip> _folderClips;
        private int _nextScenario;
        private string _inputsFingerprint;
        private readonly HashSet<string> _keysToReview = new HashSet<string>(ScenarioVoiceKeys.KeyComparer);

        public VoiceLibrary Library { get; }
        public bool HasCompleteScenarioList { get; }
        public ScenarioVoiceFacts Facts { get; private set; }
        public bool IsComplete { get; private set; }
        public readonly List<VoiceOverRow> Rows = new List<VoiceOverRow>();
        public int TotalLinesNeedingVoice { get; private set; }
        public int TotalLinesWithClip { get; private set; }
        public IReadOnlyList<VoiceOverScenarioSource> Scenarios => _scenarios;
        public IReadOnlyList<ScenarioVoiceScenario> ResolvedScenarios => _resolved;
        public float Progress => _scenarios.Count == 0 ? 1f : (float)_nextScenario / _scenarios.Count;

        public VoiceOverScan(IEnumerable<VoiceOverScenarioSource> scenarios, VoiceLibrary library, CharacterCast cast,
            Func<IEnumerable<string>> listScenarioAssetPaths = null, Func<VoiceLibrary> loadCurrentLibrary = null, bool hasCompleteScenarioList = true)
        {
            HasCompleteScenarioList = hasCompleteScenarioList;
            _scenarios = scenarios.OrderBy(scenario => scenario.ScenarioId, StringComparer.Ordinal).ToList();
            Library = library;
            _cast = cast;
            _listScenarioAssetPaths = listScenarioAssetPaths ?? (() => _scenarios.Select(scenario => scenario.AssetPath));
            _loadCurrentLibrary = loadCurrentLibrary ?? (() => Library);
        }

        public static VoiceOverScan ForProject()
        {
            List<VoiceOverScenarioSource> scenarios = new List<VoiceOverScenarioSource>();
            ScenarioProjectIndex index = ScenarioProjectIndex.Current;
            foreach (ScenarioProjectIndexEntry entry in index.Entries)
                scenarios.Add(new VoiceOverScenarioSource
                {
                    ScenarioId = entry.ScenarioId,
                    AssetPath = entry.AssetPath,
                    IsText = entry.SourceKind == ScenarioSourceKind.TextScenario,
                    SourceText = entry.SourceText,
                    Commands = entry.Commands,
                });
            return new VoiceOverScan(scenarios, ScenarioVoiceFacts.LoadProjectLibrary(), ScenarioCharacterCatalog.LoadCast(),
                ProjectScenarioAssetPaths, ScenarioVoiceFacts.LoadProjectLibrary,
                HasEveryScenarioParsed(index.SavedScenarioChecks?.HasCompleteScenarioList == true, index.Entries));
        }

        internal static bool HasEveryScenarioParsed(bool hasCompleteScenarioList, IEnumerable<ScenarioProjectIndexEntry> entries) =>
            hasCompleteScenarioList && !entries.Any(entry => entry.SourceKind == ScenarioSourceKind.TextScenario && entry.AnalysisDiagnostics.Count > 0);

        private static IEnumerable<string> ProjectScenarioAssetPaths()
        {
            ScenarioEngineSettings settings = ScenarioEngineSettings.instance;
            List<string> paths = new List<string>();
            if (AssetDatabase.IsValidFolder(settings.SoScenariosRootPath))
                paths.AddRange(AssetDatabase.FindAssets("t:SoScenario", new[] { settings.SoScenariosRootPath }).Select(AssetDatabase.GUIDToAssetPath));
            if (AssetDatabase.IsValidFolder(settings.TextScenariosRootPath))
                paths.AddRange(AssetDatabase.FindAssets("t:TextAsset", new[] { settings.TextScenariosRootPath }).Select(AssetDatabase.GUIDToAssetPath)
                    .Where(ScenarioImporter.IsTextScenarioPath));
            return paths;
        }

        public bool Step(double budgetMilliseconds)
        {
            if (IsComplete) return true;
            Stopwatch timer = Stopwatch.StartNew();
            if (Facts == null)
            {
                _folderClips = Library == null ? new List<VoiceFolderClip>() : VoiceLibraryFolder.FindClips(Library.VoiceFolder);
                foreach (VoiceFolderClip clip in _folderClips) _clipCreatedUtc[clip.Path] = File.GetCreationTimeUtc(clip.Path);
                Facts = ScenarioVoiceFacts.Collect(Library, _cast, _folderClips);
                _libraryFingerprint = CalculateLibraryFingerprint();
                _inputsFingerprint = CalculateInputsFingerprint();
            }

            while (_nextScenario < _scenarios.Count && timer.Elapsed.TotalMilliseconds < budgetMilliseconds)
            {
                VoiceOverScenarioSource scenario = _scenarios[_nextScenario++];
                _resolved.Add(ScenarioVoiceLines.Resolve(scenario.ScenarioId, scenario.Commands, Facts));
            }

            if (_nextScenario < _scenarios.Count) return false;
            BuildRows();
            IsComplete = true;
            return true;
        }

        public void RunToCompletion()
        {
            while (!Step(double.MaxValue))
            {
            }
        }

        public void RefreshRows()
        {
            if (!IsComplete) return;
            Facts = ScenarioVoiceFacts.Collect(Library, _cast, _folderClips);
            _libraryFingerprint = CalculateLibraryFingerprint();
            for (int index = 0; index < _scenarios.Count; index++)
                _resolved[index] = ScenarioVoiceLines.Resolve(_scenarios[index].ScenarioId, _scenarios[index].Commands, Facts);
            BuildRows();
        }

        public bool IsStale()
        {
            if (!IsComplete) return false;
            VoiceLibrary current = _loadCurrentLibrary();
            if (current != Library) return true;
            return !string.Equals(_inputsFingerprint, CalculateInputsFingerprint(), StringComparison.Ordinal) ||
                   !string.Equals(_libraryFingerprint, CalculateLibraryFingerprint(), StringComparison.Ordinal);
        }

        private string CalculateLibraryFingerprint() => Library == null ? string.Empty : JsonUtility.ToJson(Library);

        public void ListForReview(IEnumerable<string> keys)
        {
            _keysToReview.Clear();
            _keysToReview.UnionWith(keys);
            if (IsComplete) BuildRows();
        }

        public ScenarioVoiceScenario FindResolved(string scenarioId) =>
            _resolved.Find(resolved => string.Equals(resolved.ScenarioId, scenarioId, StringComparison.OrdinalIgnoreCase));

        public VoiceOverScenarioSource FindScenario(string scenarioId) =>
            _scenarios.Find(scenario => string.Equals(scenario.ScenarioId, scenarioId, StringComparison.Ordinal));

        public List<(ScenarioVoiceScenario Scenario, ScenarioVoiceLine Line)> LinesPlaying(string key)
        {
            List<(ScenarioVoiceScenario, ScenarioVoiceLine)> lines = new List<(ScenarioVoiceScenario, ScenarioVoiceLine)>();
            foreach (ScenarioVoiceScenario scenario in _resolved)
                foreach (ScenarioVoiceLine line in scenario.Lines)
                    if (ScenarioVoiceKeys.KeyComparer.Equals(line.Key, key)) lines.Add((scenario, line));
            return lines;
        }

        private string CalculateInputsFingerprint()
        {
            StringBuilder fingerprint = new StringBuilder();
            foreach (string path in _listScenarioAssetPaths().Where(path => !string.IsNullOrEmpty(path)).OrderBy(path => path, StringComparer.Ordinal))
                fingerprint.Append(path).Append(':').Append(AssetDatabase.GetAssetDependencyHash(path)).Append('\n');
            if (Library != null)
                foreach (VoiceFolderClip clip in VoiceLibraryFolder.FindClips(Library.VoiceFolder))
                    fingerprint.Append(clip.Path).Append(':').Append(AssetDatabase.GetAssetDependencyHash(clip.Path)).Append('\n');
            return fingerprint.ToString();
        }

        private void BuildRows()
        {
            Rows.Clear();
            TotalLinesNeedingVoice = 0;
            TotalLinesWithClip = 0;
            if (Facts == null) return;

            HashSet<string> takenKeys = VoiceKeySuggestions.CollectTakenKeys(_scenarios.Select(scenario => scenario.Commands), Facts);
            HashSet<string> playedKeys = new HashSet<string>(ScenarioVoiceKeys.KeyComparer);
            Dictionary<string, ScenarioVoiceLine> lineByKey = new Dictionary<string, ScenarioVoiceLine>(ScenarioVoiceKeys.KeyComparer);
            for (int index = 0; index < _resolved.Count; index++)
                AddScenarioRows(_scenarios[index], _resolved[index], takenKeys, playedKeys, lineByKey);
            playedKeys.UnionWith(_scenarios.SelectMany(scenario => scenario.Commands ?? Array.Empty<CommandBase>()).OfType<CommandVoice>()
                .Where(voice => !string.IsNullOrEmpty(voice.Key)).Select(voice => voice.Key));

            AddReviewRows();
            AddNewClipRows(lineByKey);
            AddUnusedEntryRows(playedKeys);
            if (Facts.ClipsNotStreaming.Count > 0 && !Facts.ClipsLoadedByGame)
                Rows.Add(new VoiceOverRow
                {
                    Kind = VoiceOverRowKind.LoadTypeFinding,
                    Title = $"{Facts.ClipsNotStreaming.Count} voice clips don't use the Streaming load type",
                    NextStep = "Use Streaming load type reimports them with Streaming",
                    Text = string.Join("\n", Facts.ClipsNotStreaming),
                });
        }

        private void AddScenarioRows(VoiceOverScenarioSource source, ScenarioVoiceScenario resolved, HashSet<string> takenKeys,
            HashSet<string> playedKeys, Dictionary<string, ScenarioVoiceLine> lineByKey)
        {
            Dictionary<ScenarioVoiceLine, string> suggestions = VoiceKeySuggestions.Suggest(resolved, takenKeys);
            foreach (ScenarioVoiceLine line in resolved.Lines)
            {
                if (line.Key != null)
                {
                    playedKeys.Add(line.Key);
                    lineByKey.TryAdd(line.Key, line);
                }

                VoiceOverRow row = LineRow(source, line);
                if (row == null) continue;
                suggestions.TryGetValue(line, out row.SuggestedKey);
                if (row.Kind == VoiceOverRowKind.LineWithoutKey) row.NextStep = NextStepForLineWithoutKey(row.SuggestedKey);
                Rows.Add(row);
            }

            foreach (ScenarioKeptVoiceCommand kept in resolved.KeptVoices)
            {
                playedKeys.Add(kept.Key);
                if (kept.HasClip == false) Rows.Add(KeptVoiceRow(source, kept));
            }

            AddCoverageRows(source, resolved);
        }

        private static string NextStepForLineWithoutKey(string suggestedKey) => suggestedKey == null
            ? "Rename the scenario so its ID can be part of a key, or write @voice <key> before the line"
            : $"Add @voice keys writes @voice {suggestedKey} above it, or turn on autovoicing";

        private VoiceOverRow LineRow(VoiceOverScenarioSource source, ScenarioVoiceLine line)
        {
            VoiceOverRow row = NewLineRow(source, line);
            if (line.TextChanged)
            {
                row.Kind = VoiceOverRowKind.TextChanged;
                row.Title = "Recorded for different text";
                row.NextStep = "Re-record, or use Remember current text if the change doesn't matter";
                return row;
            }

            if (!line.NeedsVoice || line.HasClip != false) return null;
            if (line.Key == null)
            {
                row.Kind = VoiceOverRowKind.LineWithoutKey;
                row.Title = "No voice key for this line";
                row.NextStep = "Write @voice <key> before the line, or turn on autovoicing";
                return row;
            }

            row.Kind = VoiceOverRowKind.LineWithoutClip;
            row.Title = "No clip for this line";
            row.NextStep = $"Deliver {line.Key}.wav or link a clip";
            return row;
        }

        private static VoiceOverRow NewLineRow(VoiceOverScenarioSource source, ScenarioVoiceLine line) => new VoiceOverRow
        {
            ScenarioId = source.ScenarioId,
            AssetPath = source.AssetPath,
            IsTextScenario = source.IsText,
            Step = line.CommandIndex,
            SourceLine = line.SourceLine,
            Speaker = line.SpeakerId,
            Key = line.Key,
            Text = line.Text,
            LinkedText = line.Entry?.LinkedText,
            Clip = line.Entry?.Clip,
            ClipPath = line.Entry?.Clip != null ? ScenarioVoiceFacts.ClipPath(line.Entry.Clip) : null,
            Line = line,
        };

        private static VoiceOverRow KeptVoiceRow(VoiceOverScenarioSource source, ScenarioKeptVoiceCommand kept) => new VoiceOverRow
        {
            Kind = VoiceOverRowKind.KeptVoiceWithoutClip,
            ScenarioId = source.ScenarioId,
            AssetPath = source.AssetPath,
            IsTextScenario = source.IsText,
            Step = kept.CommandIndex,
            SourceLine = kept.SourceLine,
            Key = kept.Key,
            Text = string.Empty,
            Title = "No clip for this kept voice",
            NextStep = $"Deliver {kept.Key}.wav or link a clip",
        };

        private void AddReviewRows()
        {
            foreach (VoiceClipEntry entry in Facts.AllEntries)
            {
                if (string.IsNullOrEmpty(entry.Key) || !_keysToReview.Contains(entry.Key)) continue;
                ScenarioVoiceKeys.TryParseLineKey(entry.Key, out string scenarioId, out int number);
                Rows.Add(new VoiceOverRow
                {
                    Kind = VoiceOverRowKind.RelinkReview,
                    ScenarioId = scenarioId,
                    Key = entry.Key,
                    Clip = entry.Clip,
                    ClipPath = ScenarioVoiceFacts.ClipPath(entry.Clip),
                    Speaker = entry.LinkedSpeakerId,
                    Text = entry.LinkedText,
                    LinkedText = entry.LinkedText,
                    Title = $"Line {number} moved, and its new line isn't clear",
                    NextStep = "Listen and link by hand",
                });
            }
        }

        private void AddCoverageRows(VoiceOverScenarioSource source, ScenarioVoiceScenario resolved)
        {
            List<ScenarioVoiceLine> needed = resolved.Lines.Where(line => line.NeedsVoice).ToList();
            if (needed.Count == 0) return;
            VoiceOverRow scenarioRow = CoverageRow(source, null, needed);
            Rows.Add(scenarioRow);
            TotalLinesNeedingVoice += scenarioRow.LinesNeedingVoice;
            TotalLinesWithClip += scenarioRow.LinesWithClip;
            foreach (IGrouping<string, ScenarioVoiceLine> speaker in needed.GroupBy(line => line.SpeakerId ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(group => group.Key, StringComparer.Ordinal))
                Rows.Add(CoverageRow(source, speaker.Key, speaker.ToList()));
        }

        private static VoiceOverRow CoverageRow(VoiceOverScenarioSource source, string speaker, List<ScenarioVoiceLine> needed)
        {
            VoiceOverRow row = new VoiceOverRow
            {
                Kind = speaker == null ? VoiceOverRowKind.ScenarioCoverage : VoiceOverRowKind.SpeakerCoverage,
                ScenarioId = source.ScenarioId,
                AssetPath = source.AssetPath,
                IsTextScenario = source.IsText,
                Speaker = speaker,
                LinesNeedingVoice = needed.Count,
                LinesWithClip = needed.Count(line => line.HasClip == true && !line.TextChanged),
            };
            row.Title = speaker == null ? $"{source.ScenarioId}: {row.CoverageText}" : $"{speaker}: {row.CoverageText}";
            row.NextStep = row.LinesWithClip == row.LinesNeedingVoice ? "Done" : "Record or link the missing lines";
            return row;
        }

        private void AddNewClipRows(Dictionary<string, ScenarioVoiceLine> lineByKey)
        {
            HashSet<AudioClip> linkedClips = new HashSet<AudioClip>(Facts.AllEntries.Where(entry => entry.Clip != null).Select(entry => entry.Clip));
            HashSet<string> duplicateNames = new HashSet<string>(Facts.DuplicateClipNames.Select(duplicate => duplicate.Key), ScenarioVoiceKeys.KeyComparer);
            List<VoiceOverRow> newClips = new List<VoiceOverRow>();
            foreach (VoiceFolderClip clip in Facts.FolderClips.Where(clip => !linkedClips.Contains(clip.Clip)))
            {
                VoiceOverRow row = new VoiceOverRow
                {
                    Kind = VoiceOverRowKind.NewClip,
                    Key = clip.FileName,
                    Clip = clip.Clip,
                    ClipPath = clip.Path,
                    HasInvalidFileName = !ScenarioVoiceKeys.IsValidKey(clip.FileName),
                    HasDuplicateFileName = duplicateNames.Contains(clip.FileName),
                    ClipCreatedUtc = _clipCreatedUtc.TryGetValue(clip.Path, out DateTime created) ? created : DateTime.MinValue,
                    Title = "Clip not linked yet",
                };
                if (!row.HasInvalidFileName && lineByKey.TryGetValue(clip.FileName, out ScenarioVoiceLine line)) ShowMatchingLine(row, line);
                row.NextStep = NextStepForNewClip(row);
                newClips.Add(row);
            }

            newClips.Sort((left, right) => right.ClipCreatedUtc.CompareTo(left.ClipCreatedUtc));
            Rows.AddRange(newClips);
        }

        private void ShowMatchingLine(VoiceOverRow row, ScenarioVoiceLine line)
        {
            VoiceOverScenarioSource source = _scenarios[_resolved.FindIndex(resolved => resolved.Lines.Contains(line))];
            row.MatchingLine = line;
            row.Speaker = line.SpeakerId;
            row.Text = line.Text;
            row.ScenarioId = source.ScenarioId;
            row.AssetPath = source.AssetPath;
            row.IsTextScenario = source.IsText;
            row.Step = line.CommandIndex;
            row.SourceLine = line.SourceLine;
        }

        private static string NextStepForNewClip(VoiceOverRow row)
        {
            if (row.HasInvalidFileName) return "Rename to a valid key";
            if (row.HasDuplicateFileName) return "Rename one of the clips that share this file name";
            if (row.MatchingLine != null) return "Link it to the matching line";
            return "Write @voice " + row.Key + " before its line, or rename the clip to the line's key";
        }

        private void AddUnusedEntryRows(HashSet<string> playedKeys)
        {
            foreach (VoiceClipEntry entry in Facts.AllEntries)
            {
                if (string.IsNullOrEmpty(entry.Key) || playedKeys.Contains(entry.Key)) continue;
                bool readsAsLine = ScenarioVoiceKeys.TryParseLineKey(entry.Key, out string scenarioId, out int number);
                Rows.Add(new VoiceOverRow
                {
                    Kind = VoiceOverRowKind.UnusedEntry,
                    Key = entry.Key,
                    Clip = entry.Clip,
                    ClipPath = ScenarioVoiceFacts.ClipPath(entry.Clip),
                    Speaker = entry.LinkedSpeakerId,
                    LinkedText = entry.LinkedText,
                    Text = entry.LinkedText,
                    Title = "Nothing plays this clip",
                    NextStep = readsAsLine && Facts.AutoVoicing
                        ? $"Line {number} of {scenarioId} isn't a dialogue line. Relink the clip, or remove the entry"
                        : "Write @voice " + entry.Key + " before its line, or remove the entry",
                });
            }
        }
    }
}
