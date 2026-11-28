using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    [CreateAssetMenu(menuName = "Scenario Engine/Characters", fileName = "Characters")]
    public sealed class CharacterCast : ScriptableObject
    {
        [SerializeField]
        private CharacterDefaults _defaults = new CharacterDefaults();

        [SerializeField]
        [Tooltip("Names of the stage positions @char can put a character in. The scene's Character Stage has a Transform for each.")]
        private List<string> _stageSlots = new List<string> { "Left", "Center", "Right" };

        [SerializeField]
        private List<CharacterRecord> _characters = new List<CharacterRecord>();

        public CharacterDefaults Defaults => _defaults;
        public IReadOnlyList<string> StageSlots => _stageSlots;
        public IReadOnlyList<CharacterRecord> Characters => _characters;

        public bool TryFind(string id, out CharacterProfile profile)
        {
            profile = null;
            if (string.IsNullOrWhiteSpace(id)) return false;
            for (int index = 0; index < _characters.Count; index++)
            {
                CharacterRecord record = _characters[index];
                if (record == null || !string.Equals(record.Id, id, StringComparison.OrdinalIgnoreCase)) continue;
                profile = CharacterProfile.Resolve(_defaults, record);
                return true;
            }

            return false;
        }

        public bool HasStageSlot(string slot)
        {
            if (string.IsNullOrWhiteSpace(slot)) return false;
            for (int index = 0; index < _stageSlots.Count; index++)
            {
                if (string.Equals(_stageSlots[index], slot, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        internal void SetDefaults(CharacterDefaults defaults) => _defaults = defaults;

        internal void SetStageSlots(params string[] slots) => _stageSlots = new List<string>(slots);

        internal void Add(CharacterRecord record) => _characters.Add(record);

        private void OnValidate()
        {
            for (int index = 0; index < _characters.Count; index++) _characters[index]?.NormalizeId();
        }
    }
}