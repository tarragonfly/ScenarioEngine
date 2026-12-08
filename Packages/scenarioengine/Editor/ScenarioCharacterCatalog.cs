using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEditor;
using UnityEditor.SceneManagement;

namespace ScenarioEngine.Editor
{
    public static class ScenarioCharacterCatalog
    {
        public static CharacterCast LoadCast()
        {
            string path = ScenarioEngineSettings.instance.CharactersAssetPath;
            return string.IsNullOrWhiteSpace(path) ? null : AssetDatabase.LoadAssetAtPath<CharacterCast>(path);
        }

        public static CharacterRecord FindRecord(string characterId)
        {
            CharacterCast cast = LoadCast();
            if (cast == null || string.IsNullOrWhiteSpace(characterId)) return null;
            foreach (CharacterRecord record in cast.Characters)
            {
                if (record != null && string.Equals(record.Id, characterId, StringComparison.OrdinalIgnoreCase)) return record;
            }

            return null;
        }

        public static List<CharacterProfile> LoadProfiles()
        {
            List<CharacterProfile> profiles = new List<CharacterProfile>();
            CharacterCast cast = LoadCast();
            if (cast == null) return profiles;
            for (int index = 0; index < cast.Characters.Count; index++)
            {
                CharacterRecord record = cast.Characters[index];
                if (record == null || string.IsNullOrWhiteSpace(record.Id)) continue;
                profiles.Add(CharacterProfile.Resolve(cast.Defaults, record));
            }

            profiles.Sort((left, right) => string.Compare(left.Id, right.Id, StringComparison.OrdinalIgnoreCase));
            return profiles;
        }

        public static List<DropdownChoice> BuildCharacterChoices()
        {
            List<DropdownChoice> choices = new List<DropdownChoice>();
            List<CharacterProfile> profiles = LoadProfiles();
            for (int index = 0; index < profiles.Count; index++)
            {
                CharacterProfile profile = profiles[index];
                choices.Add(new DropdownChoice(MenuLabel(profile), profile.Id));
            }

            return choices;
        }

        public static List<DropdownChoice> BuildPoseIdChoices(CharacterLook look)
        {
            List<DropdownChoice> choices = new List<DropdownChoice>();
            CharacterCast cast = LoadCast();
            string lookPrefabPath = look == null ? null : FindLookPrefabPath(look);
            if (cast == null || string.IsNullOrEmpty(lookPrefabPath)) return choices;

            HashSet<string> added = new HashSet<string>(StringComparer.Ordinal);
            foreach (CharacterRecord record in cast.Characters)
            {
                if (record == null || record.LookPrefab == null || AssetDatabase.GetAssetPath(record.LookPrefab) != lookPrefabPath) continue;
                foreach (string poseId in record.PoseIds)
                {
                    if (!string.IsNullOrWhiteSpace(poseId) && added.Add(poseId)) choices.Add(new DropdownChoice(poseId, poseId));
                }
            }

            return choices;
        }

        private static string FindLookPrefabPath(CharacterLook look)
        {
            PrefabStage prefabStage = PrefabStageUtility.GetPrefabStage(look.gameObject);
            if (prefabStage != null) return prefabStage.assetPath;
            return PrefabUtility.IsPartOfPrefabAsset(look)
                ? AssetDatabase.GetAssetPath(look)
                : PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(look);
        }

        public static string EditorName(CharacterProfile profile)
        {
            bool hasValuePlaceholder = !ScenarioPlaceholderText.TryParse(profile.DisplayName, out ScenarioPlaceholderText displayName, out _) ||
                                       displayName.Expressions.Count > 0;
            if (hasValuePlaceholder) return profile.Id;
            return displayName.TryFill(null, out string nameWithLiteralBraces, out _) ? nameWithLiteralBraces : profile.Id;
        }

        public static string MenuLabel(CharacterProfile profile)
        {
            string editorName = EditorName(profile);
            return string.Equals(editorName, profile.Id, StringComparison.Ordinal) ? profile.Id : $"{editorName} ({profile.Id})";
        }
    }
}