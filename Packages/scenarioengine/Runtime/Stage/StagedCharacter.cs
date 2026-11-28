using System;

namespace ScenarioEngine
{
    [Serializable]
    public sealed class StagedCharacter
    {
        public string Id;
        public string Pose;
        public string Slot;

        public StagedCharacter Copy() => (StagedCharacter)MemberwiseClone();
    }
}