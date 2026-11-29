using System;
using System.Collections.Generic;
using System.Linq;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal sealed class VoiceClipMatch
    {
        public string Key;
        public AudioClip Clip;
        public ScenarioVoiceLine Line;
    }

    internal sealed class VoiceRelink
    {
        public VoiceClipEntry Entry;
        public string NewKey;
        public ScenarioVoiceLine Line;
    }

    internal sealed class VoiceRelinkPlan
    {
        public readonly List<VoiceRelink> Moves = new List<VoiceRelink>();
        public readonly List<VoiceClipEntry> EntriesToReview = new List<VoiceClipEntry>();
    }

    internal static class VoiceLibraryEdits
    {
        public static void LinkClip(VoiceLibrary library, string key, AudioClip clip, string speakerId, string text)
        {
            BeginEdit(library, "Link Voice Clip");
            SetEntry(library, key, clip, speakerId, text);
            EndEdit(library);
        }

        public static List<VoiceClipMatch> FindExactMatches(VoiceOverScan scan)
        {
            Dictionary<string, List<VoiceOverRow>> newClipsByName = scan.Rows
                .Where(row => row.Kind == VoiceOverRowKind.NewClip && !row.HasInvalidFileName && !row.HasDuplicateFileName)
                .GroupBy(row => row.Key, ScenarioVoiceKeys.KeyComparer)
                .ToDictionary(group => group.Key, group => group.ToList(), ScenarioVoiceKeys.KeyComparer);
            List<VoiceClipMatch> matches = new List<VoiceClipMatch>();
            HashSet<string> matchedKeys = new HashSet<string>(ScenarioVoiceKeys.KeyComparer);
            foreach (VoiceOverRow row in scan.Rows)
            {
                bool needsClip = row.Kind is VoiceOverRowKind.LineWithoutClip or VoiceOverRowKind.KeptVoiceWithoutClip;
                if (!needsClip || row.Key == null || matchedKeys.Contains(row.Key)) continue;
                if (!newClipsByName.TryGetValue(row.Key, out List<VoiceOverRow> clips) || clips.Count != 1) continue;
                matchedKeys.Add(row.Key);
                matches.Add(new VoiceClipMatch { Key = row.Key, Clip = clips[0].Clip, Line = row.Line });
            }

            return matches;
        }

        public const string StaleScanProblem = "Rescan first. Scenarios or clips changed after this scan, so its lines and keys may be out of date.";

        public const string IncompleteScenarioListProblem =
            "The scenario list is incomplete because of a configuration error, a scenario ID error or a scenario that doesn't parse, so clips may look unused. Fix the errors from Validate All Scenarios, then rescan.";

        public static bool IsScanCurrent(VoiceOverScan scan, out string problem)
        {
            if (!scan.HasCompleteScenarioList) problem = IncompleteScenarioListProblem;
            else problem = scan.IsComplete && !scan.IsStale() ? null : StaleScanProblem;
            return problem == null;
        }

        public static int LinkAllExactMatches(VoiceLibrary library, VoiceOverScan scan)
        {
            if (!IsScanCurrent(scan, out _)) return 0;
            List<VoiceClipMatch> matches = FindExactMatches(scan);
            if (matches.Count == 0) return 0;
            BeginEdit(library, "Link All Exact Voice Clip Matches");
            foreach (VoiceClipMatch match in matches)
                SetEntry(library, match.Key, match.Clip, match.Line?.SpeakerId, match.Line?.Text);
            EndEdit(library);
            return matches.Count;
        }

        public static void RememberCurrentText(VoiceLibrary library, string key, string speakerId, string text)
        {
            VoiceClipEntry entry = library.Entries.Find(candidate => candidate != null && ScenarioVoiceKeys.KeyComparer.Equals(candidate.Key, key));
            if (entry == null) return;
            BeginEdit(library, "Remember Current Voice Line Text");
            entry.LinkedSpeakerId = speakerId;
            entry.LinkedText = text;
            EndEdit(library);
        }

        public static bool TryRemoveEntry(VoiceLibrary library, VoiceOverScan scan, string key, out string problem)
        {
            if (!IsScanCurrent(scan, out problem)) return false;

            BeginEdit(library, "Remove Voice Clip Entry");
            library.Entries.RemoveAll(entry => entry != null && ScenarioVoiceKeys.KeyComparer.Equals(entry.Key, key));
            EndEdit(library);
            return true;
        }

        public static void ApplyRebuild(VoiceLibrary library, VoiceLibraryRebuild rebuild, VoiceOverScan scan)
        {
            foreach (VoiceClipEntry entry in rebuild.Entries)
            {
                if (!string.IsNullOrEmpty(entry.LinkedText)) continue;
                List<(ScenarioVoiceScenario Scenario, ScenarioVoiceLine Line)> lines = scan.LinesPlaying(entry.Key);
                if (lines.Count != 1) continue;
                entry.LinkedSpeakerId = lines[0].Line.SpeakerId;
                entry.LinkedText = lines[0].Line.Text;
            }

            Undo.IncrementCurrentGroup();
            VoiceLibraryFolder.ApplyRebuild(library, rebuild);
            EndEdit(library);
        }

        public static VoiceRelinkPlan PlanRelinkMovedLines(VoiceOverScan scan)
        {
            VoiceRelinkPlan plan = new VoiceRelinkPlan();
            if (scan.Facts == null || !scan.Facts.AutoVoicing) return plan;
            HashSet<string> newKeys = new HashSet<string>(ScenarioVoiceKeys.KeyComparer);
            HashSet<string> keysWrittenInScenarios = new HashSet<string>(scan.Scenarios.SelectMany(scenario => scenario.Commands ?? Array.Empty<CommandBase>())
                .OfType<CommandVoice>().Where(command => !string.IsNullOrEmpty(command.Key)).Select(command => command.Key), ScenarioVoiceKeys.KeyComparer);
            foreach (VoiceClipEntry entry in scan.Facts.AllEntries)
            {
                ScenarioVoiceScenario resolved = FindScenarioOfMovedLine(scan, entry);
                if (resolved == null) continue;
                ScenarioVoiceLine movedTo = keysWrittenInScenarios.Contains(entry.Key) ? null : FindSingleMatchingLine(scan, resolved, entry, newKeys);
                if (movedTo == null)
                {
                    plan.EntriesToReview.Add(entry);
                    continue;
                }

                newKeys.Add(movedTo.Key);
                plan.Moves.Add(new VoiceRelink { Entry = entry, NewKey = movedTo.Key, Line = movedTo });
            }

            return plan;
        }

        private static ScenarioVoiceScenario FindScenarioOfMovedLine(VoiceOverScan scan, VoiceClipEntry entry)
        {
            if (string.IsNullOrEmpty(entry.LinkedText) || !ScenarioVoiceKeys.TryParseLineKey(entry.Key, out string scenarioId, out int number)) return null;
            ScenarioVoiceScenario resolved = scan.FindResolved(scenarioId);
            ScenarioVoiceLine current = resolved?.Lines.Find(line => line.LineNumber == number);
            bool stillMatches = current != null && ScenarioVoiceKeys.KeyComparer.Equals(current.Key, entry.Key) &&
                                ScenarioVoiceLines.MatchesLinkedLine(entry, current.SpeakerId, current.Text);
            return stillMatches ? null : resolved;
        }

        private static ScenarioVoiceLine FindSingleMatchingLine(VoiceOverScan scan, ScenarioVoiceScenario resolved, VoiceClipEntry entry,
            HashSet<string> keysTakenByThisPlan)
        {
            List<ScenarioVoiceLine> candidates = resolved.Lines.Where(line => line.Voicing == ScenarioVoicing.Auto && line.HasClip == false &&
                !scan.Facts.Entries.ContainsKey(line.Key) && !keysTakenByThisPlan.Contains(line.Key) &&
                ScenarioVoiceLines.MatchesLinkedLine(entry, line.SpeakerId, line.Text)).ToList();
            return candidates.Count == 1 ? candidates[0] : null;
        }

        public static bool TryRelinkMovedLines(VoiceLibrary library, VoiceOverScan scan, VoiceRelinkPlan plan, out string problem)
        {
            if (!IsScanCurrent(scan, out problem)) return false;

            if (plan.Moves.Count > 0)
            {
                BeginEdit(library, "Relink Moved Voice Lines");
                foreach (VoiceRelink move in plan.Moves) move.Entry.Key = move.NewKey;
                EndEdit(library);
            }

            scan.RefreshRows();
            scan.ListForReview(plan.EntriesToReview.Select(entry => entry.Key));
            return true;
        }

        public static int UseStreamingLoadType(IEnumerable<string> clipPaths)
        {
            int changed = 0;
            foreach (string path in clipPaths)
            {
                if (AssetImporter.GetAtPath(path) is not AudioImporter importer) continue;
                AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                if (settings.loadType == AudioClipLoadType.Streaming) continue;
                settings.loadType = AudioClipLoadType.Streaming;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
                changed++;
            }

            return changed;
        }

        private static void SetEntry(VoiceLibrary library, string key, AudioClip clip, string speakerId, string text)
        {
            VoiceClipEntry entry = library.Entries.Find(candidate => candidate != null && ScenarioVoiceKeys.KeyComparer.Equals(candidate.Key, key));
            if (entry == null)
            {
                entry = new VoiceClipEntry { Key = key };
                library.Entries.Add(entry);
            }

            entry.Clip = clip;
            entry.LinkedSpeakerId = speakerId;
            entry.LinkedText = text;
        }

        private static void BeginEdit(VoiceLibrary library, string undoName)
        {
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(library, undoName);
        }

        private static void EndEdit(VoiceLibrary library)
        {
            EditorUtility.SetDirty(library);
            if (EditorUtility.IsPersistent(library)) AssetDatabase.SaveAssetIfDirty(library);
        }
    }
}
