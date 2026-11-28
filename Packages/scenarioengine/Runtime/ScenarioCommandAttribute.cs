using System;

namespace ScenarioEngine
{
    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    public sealed class ScenarioCommandAttribute : Attribute
    {
        public string MenuPath { get; }

        public ScenarioCommandAttribute(string menuPath)
        {
            MenuPath = menuPath;
        }
    }
}