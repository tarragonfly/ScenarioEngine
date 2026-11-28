namespace ScenarioEngine
{
    /// <summary>One answer for a check that fails: the reason goes out and the caller returns false.</summary>
    public static class ScenarioCheck
    {
        public static bool Fail(out string error, string message)
        {
            error = message;
            return false;
        }
    }
}