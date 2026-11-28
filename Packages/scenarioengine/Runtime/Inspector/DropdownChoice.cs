namespace ScenarioEngine.Inspector
{
    public readonly struct DropdownChoice
    {
        public string MenuPath { get; }
        public string Value { get; }

        public DropdownChoice(string menuPath, string value)
        {
            MenuPath = menuPath;
            Value = value;
        }
    }
}