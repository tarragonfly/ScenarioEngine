using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEngine;

namespace ScenarioEngine.Samples.BasicDialogue
{
    public sealed class SpriteCharacterLook : CharacterLook
    {
        [Serializable]
        public sealed class Pose
        {
#if UNITY_EDITOR
            [Dropdown(nameof(SpriteCharacterLook.PoseIdChoices), AllowTyping = true)]
#endif
            [Tooltip("One of the character's Pose IDs, such as Happy in '@char GUIDE pose:Happy'.")]
            public string Name;
            public Sprite Sprite;
            public Color Tint = Color.white;
        }

        [SerializeField] private SpriteRenderer _renderer;
        [SerializeField] private List<Pose> _poses = new List<Pose>();

        private readonly List<string> _poseNames = new List<string>();
        private float _opacity = 1f;

        public override string KindLabel => "Sprite";

        public override IReadOnlyList<string> PoseNames
        {
            get
            {
                _poseNames.Clear();
                foreach (Pose pose in _poses) _poseNames.Add(pose.Name);
                return _poseNames;
            }
        }

        public override bool ApplyPose(string pose, bool instant)
        {
            Pose found = _poses.Find(item => string.Equals(item.Name, pose, StringComparison.OrdinalIgnoreCase));
            if (found == null || _renderer == null) return false;
            if (found.Sprite != null) _renderer.sprite = found.Sprite;
            Color tint = found.Tint;
            tint.a = _opacity;
            _renderer.color = tint;
            return true;
        }

        public override void SetOpacity(float opacity)
        {
            _opacity = opacity;
            if (_renderer == null) return;
            Color color = _renderer.color;
            color.a = opacity;
            _renderer.color = color;
        }

        public override void CollectProblems(List<string> problems)
        {
            if (_renderer == null) problems.Add("Sprite Character Look has no Sprite Renderer assigned.");
            if (_poses.Count == 0) problems.Add("Sprite Character Look has no poses.");
        }
    }
}