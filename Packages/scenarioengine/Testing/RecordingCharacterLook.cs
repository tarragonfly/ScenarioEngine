using System;
using System.Collections.Generic;

namespace ScenarioEngine.Testing
{
    public sealed class RecordingCharacterLook : CharacterLook
    {
        private static readonly string[] Poses = { "Idle", "Happy" };

        public readonly List<string> AppliedPoses = new List<string>();
        public readonly List<bool> SpeakingChanges = new List<bool>();
        public float Opacity = -1f;
        public bool ThrowsOnSetOpacity;
        public bool ThrowsCancellationOnSetOpacity;
        public Action OnOpacitySet;
        public ScenarioRunner RunnerToStopOnSetOpacity;

        public override string KindLabel => "Recording";

        public override IReadOnlyList<string> PoseNames => Poses;

        public override bool ApplyPose(string pose, bool instant)
        {
            AppliedPoses.Add(pose);
            return true;
        }

        protected override void OnSpeakingChanged(bool speaking) => SpeakingChanges.Add(speaking);

        public override void SetOpacity(float opacity)
        {
            if (ThrowsOnSetOpacity) throw new InvalidOperationException("The recording look was told to throw.");
            if (ThrowsCancellationOnSetOpacity) throw new OperationCanceledException("The recording look was told to cancel.");
            Opacity = opacity;
            OnOpacitySet?.Invoke();
            if (RunnerToStopOnSetOpacity != null) RunnerToStopOnSetOpacity.StopScenario();
        }
    }
}