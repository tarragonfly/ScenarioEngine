using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal sealed class ScenarioVoiceFacts
    {
        public sealed class DuplicateKey
        {
            public string Key;
            public List<string> Paths;
        }

        public VoiceLibrary Library;
        public string LibraryPath;
        public bool AutoVoicing;
        public bool ClipsLoadedByGame;
        public readonly HashSet<string> NeverVoicedSpeakers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, VoiceClipEntry> Entries = new Dictionary<string, VoiceClipEntry>(ScenarioVoiceKeys.KeyComparer);
        public readonly List<VoiceClipEntry> AllEntries = new List<VoiceClipEntry>();
        public readonly List<DuplicateKey> DuplicateEntryKeys = new List<DuplicateKey>();
        public readonly List<DuplicateKey> DuplicateClipNames = new List<DuplicateKey>();
        public readonly List<VoiceFolderClip> FolderClips = new List<VoiceFolderClip>();
        public readonly List<string> ClipsNotStreaming = new List<string>();
        public readonly Dictionary<string, string> SpeakerIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public bool HasLibrary => Library != null;

        public static ScenarioVoiceFacts Empty => new ScenarioVoiceFacts();

        public static VoiceLibrary LoadProjectLibrary()
        {
            ScenarioDatabase database = AssetDatabase.LoadAssetAtPath<ScenarioDatabase>(ScenarioEngineSettings.instance.ScenarioDatabasePath);
            return database != null && database.Voices != null ? database.Voices : null;
        }

        public static ScenarioVoiceFacts CollectForProject() => Collect(LoadProjectLibrary(), ScenarioCharacterCatalog.LoadCast());

        public static ScenarioVoiceFacts Collect(VoiceLibrary library, CharacterCast cast, IReadOnlyList<VoiceFolderClip> folderClips = null)
        {
            ScenarioVoiceFacts facts = new ScenarioVoiceFacts();
            if (cast != null)
                foreach (CharacterRecord record in cast.Characters)
                    if (record != null && !string.IsNullOrWhiteSpace(record.Id)) facts.SpeakerIds.TryAdd(record.Id, record.Id);
            if (library == null) return facts;

            facts.Library = library;
            facts.LibraryPath = AssetDatabase.GetAssetPath(library);
            facts.AutoVoicing = library.AutoVoicing;
            facts.ClipsLoadedByGame = library.ClipsLoadedByGame;
            facts.NeverVoicedSpeakers.UnionWith(library.NeverVoicedSpeakers.Where(speaker => !string.IsNullOrWhiteSpace(speaker))
                .Select(speaker => speaker.Trim()));
            facts.AllEntries.AddRange(library.Entries.Where(entry => entry != null));
            foreach (VoiceClipEntry entry in facts.AllEntries.Where(entry => !string.IsNullOrEmpty(entry.Key))) facts.Entries.TryAdd(entry.Key, entry);
            facts.DuplicateEntryKeys.AddRange(FindDuplicates(facts.AllEntries.Where(entry => !string.IsNullOrEmpty(entry.Key)),
                entry => entry.Key, entry => ClipPath(entry.Clip)));
            facts.FolderClips.AddRange(folderClips ?? VoiceLibraryFolder.FindClips(library.VoiceFolder));
            facts.DuplicateClipNames.AddRange(FindDuplicates(facts.FolderClips, clip => clip.FileName, clip => clip.Path));
            facts.ClipsNotStreaming.AddRange(facts.AllEntries.Where(entry => entry.Clip != null).Select(entry => ClipPath(entry.Clip)).Distinct()
                .Where(path => AssetImporter.GetAtPath(path) is AudioImporter importer &&
                               importer.defaultSampleSettings.loadType != AudioClipLoadType.Streaming));
            return facts;
        }

        private static IEnumerable<DuplicateKey> FindDuplicates<T>(IEnumerable<T> items, Func<T, string> keyOf, Func<T, string> pathOf) =>
            items.GroupBy(keyOf, ScenarioVoiceKeys.KeyComparer).Where(group => group.Count() > 1)
                .Select(group => new DuplicateKey { Key = group.Key, Paths = group.Select(pathOf).ToList() });

        public string SpeakerId(string typedSpeakerId)
        {
            if (string.IsNullOrWhiteSpace(typedSpeakerId)) return typedSpeakerId;
            return SpeakerIds.TryGetValue(typedSpeakerId.Trim(), out string id) ? id : typedSpeakerId.Trim();
        }

        public bool TryFindClip(string key, out VoiceClipEntry entry) =>
            Entries.TryGetValue(key ?? string.Empty, out entry) && entry.Clip != null;

        public void AppendRulesText(StringBuilder rules)
        {
            if (Library == null) return;
            rules.Append("voice:").Append(LibraryPath).Append(':');
            if (!string.IsNullOrEmpty(LibraryPath)) rules.Append(AssetDatabase.GetAssetDependencyHash(LibraryPath));
            rules.Append(':').Append(EditorUtility.GetDirtyCount(Library)).Append('\n');
        }

        public static string ClipPath(AudioClip clip)
        {
            if (clip == null) return "(no clip)";
            string path = AssetDatabase.GetAssetPath(clip);
            return string.IsNullOrEmpty(path) ? clip.name : path;
        }
    }
}
