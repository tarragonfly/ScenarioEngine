namespace ScenarioEngine
{
    // Hands a command what the game needs it to have right before the runner executes it, in every
    // execution mode (normal, fast-forward, restore, resume, preview setup). The game registers one as a
    // global service, which keeps the engine free of game types and keeps commands free of service lookups.
    public interface ICommandPreparer
    {
        void PrepareCommand(CommandBase command);
    }
}