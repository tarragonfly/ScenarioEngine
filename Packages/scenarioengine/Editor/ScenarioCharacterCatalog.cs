using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEditor;

namespace ScenarioEngine.Editor
{
    public static class ScenarioCharacterCatalog
    {
        public static CharacterCast LoadCast()
        {
            string path = ScenarioEngineSettings.instance.CharactersAssetPath;
            return string.IsNullOrWhiteSpace(path) ? null : AssetDatabase.LoadAssetAtPath<CharacterCast>(path);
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