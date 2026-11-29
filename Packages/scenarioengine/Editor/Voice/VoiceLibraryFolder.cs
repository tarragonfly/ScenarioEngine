using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using UnityEditor;

using UnityEngine;

namespace ScenarioEngine.Editor
{
    internal sealed class VoiceFolderClip
    {
        public string Path;
        public string FileName;
        public AudioClip Clip;
    }

    internal sealed class VoiceLibraryRebuild
    {
        public readonly List<VoiceClipEntry> Entries = new List<VoiceClipEntry>();
        public readonly List<string> InvalidNamePaths = new List<string>();
        public readonly List<string> DuplicateNamePaths = new List<string>();
        public int AddedCount;
        public int RemovedCount;
        public string FolderProblem;
    }

    internal static class VoiceLibraryFolder
    {
        public static List<VoiceFolderClip> FindClips(string folder)
        {
            List<VoiceFolderClip> clips = new List<VoiceFolderClip>();
            if (string.IsNullOrWhiteSpace(folder) || !AssetDatabase.IsValidFolder(folder.TrimEnd('/'))) return clips;
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { folder.TrimEnd('/') }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
                if (clip == null) continue;
                clips.Add(new VoiceFolderClip { Path = path, FileName = Path.GetFileNameWithoutExtension(path), Clip = clip });
            }

            clips.Sort((left, right) => string.CompareOrdinal(left.Path, right.Path));
            return clips;
        }

        public static VoiceLibraryRebuild PlanRebuild(VoiceLibrary library)
        {
            VoiceLibraryRebuild rebuild = new VoiceLibraryRebuild();
            string folder = library.VoiceFolder;
            if (string.IsNullOrWhiteSpace(folder) || !AssetDatabase.IsValidFolder(folder.TrimEnd('/')))
            {
                rebuild.FolderProblem = $"The voice folder '{folder}' is not an asset folder.";
                return rebuild;
            }

            List<VoiceFolderClip> clips = FindClips(folder);
            foreach (IGrouping<string, VoiceFolderClip> sameName in clips.GroupBy(clip => clip.FileName, ScenarioVoiceKeys.KeyComparer))
                if (sameName.Count() > 1) rebuild.DuplicateNamePaths.AddRange(sameName.Select(clip => clip.Path));

            foreach (VoiceFolderClip clip in clips)
            {
                List<VoiceClipEntry> linked = library.Entries.FindAll(entry => entry != null && entry.Clip == clip.Clip && !string.IsNullOrEmpty(entry.Key));
                if (linked.Count > 0)
                {
                    rebuild.Entries.AddRange(linked.Select(entry => new VoiceClipEntry
                    {
                        Key = entry.Key, Clip = clip.Clip, LinkedSpeakerId = entry.LinkedSpeakerId, LinkedText = entry.LinkedText,
                    }));
                    continue;
                }

                if (ScenarioVoiceKeys.IsValidKey(clip.FileName)) rebuild.Entries.Add(new VoiceClipEntry { Key = clip.FileName, Clip = clip.Clip });
                else rebuild.InvalidNamePaths.Add(clip.Path);
            }

            rebuild.AddedCount = rebuild.Entries.Count(entry => !library.Entries.Exists(old => IsSameEntry(old, entry)));
            rebuild.RemovedCount = library.Entries.Count(old => !rebuild.Entries.Exists(entry => IsSameEntry(old, entry)));
            return rebuild;
        }

        public static VoiceLibraryRebuild RebuildFromFolder(VoiceLibrary library)
        {
            VoiceLibraryRebuild rebuild = PlanRebuild(library);
            if (rebuild.FolderProblem != null)
            {
                Debug.LogWarning($"[VoiceLibrary] {rebuild.FolderProblem}", library);
                return rebuild;
            }

            ApplyRebuild(library, rebuild);
            if (rebuild.InvalidNamePaths.Count > 0)
                Debug.LogWarning($"[VoiceLibrary] {rebuild.InvalidNamePaths.Count} clips were left out because their file names are not valid voice keys (allowed: {ScenarioVoiceKeys.AllowedCharacters}; 'none' and 'stop' are reserved):\n" +
                                 string.Join("\n", rebuild.InvalidNamePaths), library);
            if (rebuild.DuplicateNamePaths.Count > 0)
                Debug.LogWarning($"[VoiceLibrary] {rebuild.DuplicateNamePaths.Count} clips share a file name with another clip, so their keys are not unique:\n" +
                                 string.Join("\n", rebuild.DuplicateNamePaths), library);
            return rebuild;
        }

        public static void ApplyRebuild(VoiceLibrary library, VoiceLibraryRebuild rebuild)
        {
            Undo.RecordObject(library, "Rebuild Voice Library");
            library.Entries = new List<VoiceClipEntry>(rebuild.Entries);
            EditorUtility.SetDirty(library);
        }

        private static bool IsSameEntry(VoiceClipEntry left, VoiceClipEntry right) =>
            left != null && right != null && left.Clip == right.Clip && string.Equals(left.Key, right.Key, StringComparison.Ordinal);
    }
}
