namespace ScenarioEngine
{
    public sealed class ScenarioDialogueRequest
    {
        public CharacterProfile Speaker { get; }
        public string SpeakerName { get; }
        public string Line { get; }
        public string ScenarioId { get; }
        public string LineId { get; }
        public string SourceLine { get; }

        internal ScenarioDialogueRequest(CharacterProfile speaker, string speakerName, string line, string scenarioId, string lineId,
            string sourceLine)
        {
            Speaker = speaker;
            SpeakerName = speakerName;
            Line = line;
            ScenarioId = scenarioId;
            LineId = lineId;
            SourceLine = sourceLine;
        }
    }
}
