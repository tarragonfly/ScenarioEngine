using System.Collections.Generic;

using UnityEngine;

namespace ScenarioEngine
{
    public abstract class CharacterLook : MonoBehaviour
    {
        public abstract string KindLabel { get; }

        public abstract IReadOnlyList<string> PoseNames { get; }

        public abstract bool ApplyPose(string pose, bool instant);

        public abstract void SetOpacity(float opacity);

        public virtual void SetSpeaking(bool speaking)
        {
        }

        public virtual void CollectProblems(List<string> problems)
        {
        }
    }
}