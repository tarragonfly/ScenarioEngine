using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEngine;
#if UNITY_EDITOR
using UnityEditor.Animations;
#endif

namespace ScenarioEngine
{
    public sealed class AnimatorCharacterLook : CharacterLook
    {
        [Serializable]
        private sealed class AnimatorPose
        {
#if UNITY_EDITOR
            [Dropdown(nameof(AnimatorCharacterLook.PoseIdChoices), AllowTyping = true)]
#endif
            [Tooltip(
                "The pose this entry plays, one of the character's Pose IDs, such as wave in '@char ANA pose:wave'. " +
                "A character with no Pose IDs uses this name as the pose.")]
            public string Name;

            [Tooltip("The Animator state this pose plays.")]
            public string State;

            [Min(0)]
            public int Layer;

            [Min(0f)]
            [Tooltip("Seconds the Animator blends into this state during a normal transition.")]
            public float BlendSeconds = 0.2f;
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [SerializeField]
        private Animator _animator;

        [SerializeField]
        private List<AnimatorPose> _poses = new List<AnimatorPose>();

        [SerializeField]
        [Tooltip("Animator bool set while this character's voice line plays, for mouth movement. Empty sets nothing.")]
        private string _speakingParameter;

        private readonly List<string> _poseNames = new List<string>();
        private MaterialPropertyBlock _propertyBlock;

        public override string KindLabel => "3D model";

        public override IReadOnlyList<string> PoseNames
        {
            get
            {
                _poseNames.Clear();
                foreach (AnimatorPose pose in _poses)
                {
                    if (pose != null && !string.IsNullOrWhiteSpace(pose.Name)) _poseNames.Add(pose.Name);
                }

                return _poseNames;
            }
        }

        public override bool ApplyPose(string pose, bool instant)
        {
            AnimatorPose found = _poses.Find(item => item != null && string.Equals(item.Name, pose, StringComparison.Ordinal));
            if (found == null || _animator == null) return false;
            if (instant || found.BlendSeconds <= 0f) _animator.Play(found.State, found.Layer, 0f);
            else _animator.CrossFadeInFixedTime(found.State, found.BlendSeconds, found.Layer);
            return true;
        }

        public override void SetOpacity(float opacity)
        {
            _propertyBlock ??= new MaterialPropertyBlock();
            foreach (Renderer childRenderer in GetComponentsInChildren<Renderer>(true))
            {
                childRenderer.enabled = opacity > 0f;
                Material[] materials = childRenderer.sharedMaterials;
                for (int materialIndex = 0; materialIndex < materials.Length; materialIndex++)
                {
                    Material material = materials[materialIndex];
                    if (material == null) continue;
                    int colorId = FindColorProperty(material);
                    if (colorId == 0) continue;
                    childRenderer.GetPropertyBlock(_propertyBlock, materialIndex);
                    Color color = material.GetColor(colorId);
                    color.a *= opacity;
                    _propertyBlock.SetColor(colorId, color);
                    childRenderer.SetPropertyBlock(_propertyBlock, materialIndex);
                }
            }
        }

        protected override void OnSpeakingChanged(bool speaking)
        {
            if (string.IsNullOrEmpty(_speakingParameter) || _animator == null || !_animator.isActiveAndEnabled) return;
            if (HasBoolParameter(_animator.parameters, _speakingParameter)) _animator.SetBool(_speakingParameter, speaking);
        }

        private static bool HasBoolParameter(AnimatorControllerParameter[] parameters, string name) =>
            Array.Exists(parameters, parameter => parameter.type == AnimatorControllerParameterType.Bool &&
                                                  string.Equals(parameter.name, name, StringComparison.Ordinal));

        private AnimatorControllerParameter[] ControllerParameters()
        {
#if UNITY_EDITOR
            if (_animator.runtimeAnimatorController is AnimatorController controller) return controller.parameters;
#endif
            return _animator.parameters;
        }

        private static int FindColorProperty(Material material)
        {
            if (material.HasProperty(BaseColorId)) return BaseColorId;
            return material.HasProperty(ColorId) ? ColorId : 0;
        }

        public override void CollectProblems(List<string> problems)
        {
            if (_animator == null)
            {
                problems.Add("Animator Character Look has no Animator.");
                return;
            }

            if (_animator.runtimeAnimatorController == null) problems.Add("Animator Character Look's Animator has no controller.");
            else if (!string.IsNullOrEmpty(_speakingParameter) && !HasBoolParameter(ControllerParameters(), _speakingParameter))
                problems.Add($"Animator Character Look's controller has no bool parameter '{_speakingParameter}' for the speaking state.");
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            foreach (AnimatorPose pose in _poses)
            {
                if (pose == null || string.IsNullOrWhiteSpace(pose.Name) || string.IsNullOrWhiteSpace(pose.State))
                    problems.Add("An Animator pose needs a name and a state.");
                else if (!names.Add(pose.Name)) problems.Add($"Animator pose '{pose.Name}' is listed more than once.");
            }
        }
    }
}