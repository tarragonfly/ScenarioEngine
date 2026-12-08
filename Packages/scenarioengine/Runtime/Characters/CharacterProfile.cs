using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    public sealed class CharacterProfile
    {
        public string Id { get; }
        public string DisplayName { get; }
        public SpeakerStyle SpeakerStyle { get; }
        public Color SpeakerColor { get; }
        public Sprite Avatar { get; }
        public GameObject LookPrefab { get; }
        public IReadOnlyList<string> PoseIds { get; }

        private CharacterProfile(string id, string displayName, SpeakerStyle speakerStyle, Color speakerColor,
            Sprite avatar, GameObject lookPrefab, IReadOnlyList<string> poseIds)
        {
            Id = id;
            DisplayName = displayName;
            SpeakerStyle = speakerStyle;
            SpeakerColor = speakerColor;
            Avatar = avatar;
            LookPrefab = lookPrefab;
            PoseIds = poseIds;
        }

        public static CharacterProfile Resolve(CharacterDefaults defaults, CharacterRecord record)
        {
            string displayName = string.IsNullOrWhiteSpace(record.DisplayName) ? record.Id : record.DisplayName;
            SpeakerStyle speakerStyle = record.OverridesSpeakerStyle || defaults == null ? record.SpeakerStyle : defaults.SpeakerStyle;
            Color speakerColor = record.OverridesSpeakerColor || defaults == null ? record.SpeakerColor : defaults.SpeakerColor;
            List<string> poseIds = record.PoseIds == null ? new List<string>() : new List<string>(record.PoseIds);
            return new CharacterProfile(record.Id, displayName, speakerStyle, speakerColor, record.Avatar, record.LookPrefab, poseIds);
        }

        public override string ToString() => $"[{Id}] {DisplayName}";
    }
}