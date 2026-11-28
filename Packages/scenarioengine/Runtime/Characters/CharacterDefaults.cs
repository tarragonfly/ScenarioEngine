using System;

using UnityEngine;

namespace ScenarioEngine
{
    [Serializable]
    public sealed class CharacterDefaults
    {
        [SerializeField]
        [Tooltip(
            "How the dialogue box shows a character's name and avatar. Plain is the quiet look for the player and " +
            "side characters, Colored shows the avatar ring and the name in Speaker Color, Hidden shows neither, " +
            "for narration.")]
        private SpeakerStyle _speakerStyle = SpeakerStyle.Plain;

        [SerializeField]
        [ColorUsage(false)]
        [Tooltip(
            "The colour of the avatar ring and of the name in the dialogue box and the log. A colour too dark to " +
            "read on the dialogue box keeps the name in the plain colour.")]
        private Color _speakerColor = new Color32(255, 0, 64, 255);

        [SerializeField]
        [Tooltip("The stage slot a character appears in when @char names no slot and the character isn't on stage yet.")]
        private string _stageSlot = "Center";

        [SerializeField]
        [Min(0f)]
        [Tooltip("Seconds a character takes to fade in, move or fade out when @char or @hidechar sets no time.")]
        private float _transitionSeconds = 0.3f;

        public SpeakerStyle SpeakerStyle => _speakerStyle;
        public Color SpeakerColor => _speakerColor;
        public string StageSlot => _stageSlot;
        public float TransitionSeconds => _transitionSeconds;

        internal CharacterDefaults()
        {
        }

        internal CharacterDefaults(SpeakerStyle speakerStyle, Color speakerColor, string stageSlot, float transitionSeconds)
        {
            _speakerStyle = speakerStyle;
            _speakerColor = speakerColor;
            _stageSlot = stageSlot;
            _transitionSeconds = transitionSeconds;
        }
    }
}