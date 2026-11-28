using System;

namespace ScenarioEngine
{
    public sealed class StageTransition
    {
        public string CharacterId { get; }
        public StagedCharacter Before { get; }
        public StagedCharacter After { get; }

        public bool Enters => Before == null && After != null;
        public bool Exits => Before != null && After == null;
        public bool Moves => Before != null && After != null && !string.Equals(Before.Slot, After.Slot, StringComparison.OrdinalIgnoreCase);
        public bool ChangesPose => After != null && !string.IsNullOrEmpty(After.Pose) &&
                                   (Before == null || !string.Equals(Before.Pose, After.Pose, StringComparison.Ordinal));
        public bool ChangesNothing => !Enters && !Exits && !Moves && !ChangesPose;

        public StageTransition(string characterId, StagedCharacter before, StagedCharacter after)
        {
            CharacterId = characterId;
            Before = before;
            After = after;
        }
    }
}