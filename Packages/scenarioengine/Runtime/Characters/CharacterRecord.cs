using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    public sealed class CharacterRecord
    {
        [SerializeField]
        [Tooltip(
            "Short unique ID scenarios use for this character, such as NAR in 'NAR: Hello' or '@char NAR'. " +
            "A letter, then letters, digits or '_'. Stored in uppercase.")]
        private string _id;

        [SerializeField]
        [Tooltip("The name the dialogue box and the log show, such as Narrator. Empty shows the ID.")]
        private string _displayName;

        [SerializeField]
        [Tooltip("Use this character's own Speaker Style instead of the default.")]
        private bool _overridesSpeakerStyle;

        [SerializeField]
        private SpeakerStyle _speakerStyle = SpeakerStyle.Plain;

        [SerializeField]
        [Tooltip("Use this character's own Speaker Color instead of the default.")]
        private bool _overridesSpeakerColor;

        [SerializeField]
        [ColorUsage(false)]
        private Color _speakerColor = new Color32(255, 0, 64, 255);

        [SerializeField]
        [Tooltip("The picture in the dialogue box's avatar ring. Empty shows the first letter of the name.")]
        private Sprite _avatar;

        [SerializeField]
        [Tooltip(
            "The prefab @char puts on the stage. It needs a Character Look component that knows its poses. " +
            "Empty means the character only speaks.")]
        private GameObject _lookPrefab;

        [SerializeField]
        [Tooltip(
            "The poses scenarios can name in '@char ID pose:...', such as sit or wave. Each look maps them to its own " +
            "animations or sprites. A letter, then letters, digits or '_'. Empty takes the pose names from the look prefab.")]
        private List<string> _poseIds = new List<string>();

        public string Id => _id;
        public string DisplayName => _displayName;
        public bool OverridesSpeakerStyle => _overridesSpeakerStyle;
        public SpeakerStyle SpeakerStyle => _speakerStyle;
        public bool OverridesSpeakerColor => _overridesSpeakerColor;
        public Color SpeakerColor => _speakerColor;
        public Sprite Avatar => _avatar;
        public GameObject LookPrefab => _lookPrefab;
        public IReadOnlyList<string> PoseIds => _poseIds;

        public CharacterRecord(string id, string displayName)
        {
            _id = id;
            _displayName = displayName;
        }

        internal CharacterRecord WithSpeakerStyle(SpeakerStyle speakerStyle)
        {
            _overridesSpeakerStyle = true;
            _speakerStyle = speakerStyle;
            return this;
        }

        internal CharacterRecord WithSpeakerColor(Color speakerColor)
        {
            _overridesSpeakerColor = true;
            _speakerColor = speakerColor;
            return this;
        }

        internal CharacterRecord WithLookPrefab(GameObject lookPrefab)
        {
            _lookPrefab = lookPrefab;
            return this;
        }

        internal CharacterRecord WithPoseIds(params string[] poseIds)
        {
            _poseIds = new List<string>(poseIds);
            return this;
        }

        internal void NormalizeId()
        {
            if (!string.IsNullOrEmpty(_id)) _id = _id.Trim().ToUpperInvariant();
        }

        public static bool IsValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || !IsAsciiLetter(id[0])) return false;
            for (int index = 1; index < id.Length; index++)
            {
                char character = id[index];
                if (!IsAsciiLetter(character) && !(character >= '0' && character <= '9') && character != '_') return false;
            }

            return true;
        }

        private static bool IsAsciiLetter(char character) =>
            (character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z');
    }
}