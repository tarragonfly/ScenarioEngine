using System;
using System.Collections.Generic;

using ScenarioEngine.Inspector;

using UnityEngine;

namespace ScenarioEngine
{
    public abstract class CharacterLook : MonoBehaviour
    {
#if UNITY_EDITOR
        private static Func<CharacterLook, IEnumerable<DropdownChoice>> s_poseIdChoices;
#endif

        public abstract string KindLabel { get; }

        public abstract IReadOnlyList<string> PoseNames { get; }

        public bool IsSpeaking { get; private set; }

        public float VoiceLoudness { get; private set; }

        public abstract bool ApplyPose(string pose, bool instant);

        public abstract void SetOpacity(float opacity);

        public void SetSpeaking(bool speaking)
        {
            if (!speaking) VoiceLoudness = 0f;
            if (IsSpeaking == speaking) return;
            IsSpeaking = speaking;
            OnSpeakingChanged(speaking);
        }

        public void SetVoiceLoudness(float loudness) => VoiceLoudness = IsSpeaking ? Mathf.Clamp01(loudness) : 0f;

        protected virtual void OnSpeakingChanged(bool speaking)
        {
        }

        public virtual void CollectProblems(List<string> problems)
        {
        }

#if UNITY_EDITOR
        public static void RegisterPoseIdChoices(Func<CharacterLook, IEnumerable<DropdownChoice>> poseIdChoices) =>
            s_poseIdChoices = poseIdChoices;

        protected IEnumerable<DropdownChoice> PoseIdChoices() => s_poseIdChoices?.Invoke(this);
#endif
    }
}