namespace ScenarioEngine.Editor
{
    // Answers to the close, missing-file, conflict and recovery prompts that ScenarioEditorWindow shows.
    internal enum ScenarioBufferCloseChoice
    {
        Save,
        Discard,
        Cancel,
    }

    internal enum ScenarioBufferMissingChoice
    {
        SaveAs,
        Discard,
        Cancel,
    }

    internal enum ScenarioBufferConflictChoice
    {
        OverwriteDisk,
        ReloadDisk,
        Cancel,
    }

    internal enum ScenarioRecoveryDivergenceChoice
    {
        RestoreOverChangedFile,
        DiscardRecovery,
        Cancel,
    }
}