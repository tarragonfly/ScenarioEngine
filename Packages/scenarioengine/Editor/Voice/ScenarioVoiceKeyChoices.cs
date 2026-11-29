using System.Collections.Generic;

using ScenarioEngine.Inspector;

namespace ScenarioEngine.Editor
{
    internal static class ScenarioVoiceKeyChoices
    {
        public static List<DropdownChoice> Build()
        {
            List<DropdownChoice> choices = new List<DropdownChoice>
            {
                new DropdownChoice("none (silent line)", ScenarioVoiceKeys.SilentKey),
                new DropdownChoice("stop (stop the kept voice)", ScenarioVoiceKeys.StopKey),
            };
            VoiceLibrary library = ScenarioVoiceFacts.LoadProjectLibrary();
            if (library == null) return choices;

            List<string> keys = new List<string>();
            foreach (VoiceClipEntry entry in library.Entries)
                if (entry != null && ScenarioVoiceKeys.IsValidKey(entry.Key)) keys.Add(entry.Key);
            keys.Sort(ScenarioVoiceKeys.KeyComparer);
            foreach (string key in keys) choices.Add(new DropdownChoice("Clips/" + key, key));
            return choices;
        }
    }
}
