using System;
using System.Collections.Generic;
using System.Threading;

using Cysharp.Threading.Tasks;

using ScenarioEngine.Inspector;

using UnityEngine;

namespace ScenarioEngine
{
    [CreateAssetMenu(menuName = "Scenario Engine/Voice Library", fileName = "VoiceLibrary")]
    public sealed class VoiceLibrary : ScriptableObject, IVoiceClipLoader
    {
        [Tooltip("Lines without @voice play the clip whose key is <ScenarioId>.<line>: the source line in a text scenario, the step number in an asset scenario.")]
        public bool AutoVoicing;

        [Tooltip("Asset folder with the voice clips, such as Assets/Voice. Clips can sit in any subfolder; a clip's key is its file name.")]
        public string VoiceFolder = "Assets/Voice";

        [Tooltip("Character IDs whose lines never get a voice, such as NAR. Validation and the Voice Over window don't count their lines.")]
#if UNITY_EDITOR
        [Dropdown(nameof(GetCharacterIds), AllowTyping = true)]
#endif
        public List<string> NeverVoicedSpeakers = new List<string>();

        [Label("Clips come from a game loader")]
        [Tooltip("The game loads clips with its own IVoiceClipLoader, such as Addressables. Validation and the tools then can't tell whether a clip exists.")]
        public bool ClipsLoadedByGame;

        public List<VoiceClipEntry> Entries = new List<VoiceClipEntry>();

#if UNITY_EDITOR
        private IEnumerable<DropdownChoice> GetCharacterIds() => CommandBase.CharacterIdChoices();
#endif

        public bool TryFind(string key, out VoiceClipEntry entry)
        {
            entry = null;
            if (string.IsNullOrEmpty(key) || Entries == null) return false;
            foreach (VoiceClipEntry candidate in Entries)
            {
                if (candidate == null || !ScenarioVoiceKeys.KeyComparer.Equals(candidate.Key, key)) continue;
                entry = candidate;
                return true;
            }

            return false;
        }

        public bool IsNeverVoiced(string speakerId)
        {
            if (string.IsNullOrEmpty(speakerId)) return false;
            foreach (string neverVoiced in NeverVoicedSpeakers)
                if (string.Equals(neverVoiced, speakerId, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public UniTask<AudioClip> LoadAsync(string key, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return UniTask.FromResult(TryFind(key, out VoiceClipEntry entry) ? entry.Clip : null);
        }

        public void Release(string key)
        {
        }
    }

    [Serializable]
    public sealed class VoiceClipEntry
    {
        public string Key;
        public AudioClip Clip;

        [Tooltip("Speaker of the line this clip was linked for. Validation reports the line when its speaker changes.")]
        public string LinkedSpeakerId;

        [TextArea(1, 4)]
        [Tooltip("Text of the line this clip was linked for. Validation reports the line when its text changes after recording.")]
        public string LinkedText;
    }
}
