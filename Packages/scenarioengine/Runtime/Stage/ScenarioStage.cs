using System;
using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    public sealed class ScenarioStage
    {
        [Serializable]
        private sealed class SavedStage
        {
            public List<StagedCharacter> Characters = new List<StagedCharacter>();
        }

        private readonly List<StagedCharacter> _characters = new List<StagedCharacter>();

        public IReadOnlyList<StagedCharacter> Characters => _characters;

        public StagedCharacter Find(string id)
        {
            int index = IndexOf(id);
            return index < 0 ? null : _characters[index];
        }

        public StageTransition Show(string id, string pose, string slot)
        {
            int index = IndexOf(id);
            StagedCharacter before = index < 0 ? null : _characters[index].Copy();
            StagedCharacter after = new StagedCharacter
            {
                Id = before != null ? before.Id : id,
                Pose = string.IsNullOrWhiteSpace(pose) ? before?.Pose : pose,
                Slot = string.IsNullOrWhiteSpace(slot) ? before?.Slot : slot,
            };
            if (index < 0) _characters.Add(after);
            else _characters[index] = after;
            return new StageTransition(after.Id, before, after.Copy());
        }

        public StageTransition Hide(string id)
        {
            int index = IndexOf(id);
            if (index < 0) return new StageTransition(id, null, null);
            StagedCharacter before = _characters[index];
            _characters.RemoveAt(index);
            return new StageTransition(before.Id, before.Copy(), null);
        }

        public void Clear() => _characters.Clear();

        public string ToJson() => _characters.Count == 0 ? null : JsonUtility.ToJson(new SavedStage { Characters = _characters });

        public void LoadFromJson(string json)
        {
            _characters.Clear();
            if (string.IsNullOrEmpty(json)) return;
            SavedStage saved = JsonUtility.FromJson<SavedStage>(json);
            if (saved?.Characters == null) return;
            foreach (StagedCharacter character in saved.Characters)
            {
                if (character != null && !string.IsNullOrWhiteSpace(character.Id) && IndexOf(character.Id) < 0)
                    _characters.Add(character.Copy());
            }
        }

        public bool TryLoadFromJson(string json)
        {
            try
            {
                LoadFromJson(json);
                return true;
            }
            catch (ArgumentException)
            {
                _characters.Clear();
                return false;
            }
        }

        private int IndexOf(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return -1;
            for (int index = 0; index < _characters.Count; index++)
            {
                if (string.Equals(_characters[index].Id, id, StringComparison.OrdinalIgnoreCase)) return index;
            }

            return -1;
        }
    }
}