using System;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class RowAttribute : Attribute
    {
        public string Name { get; }
        public float Width { get; set; }
        public float LabelWidth { get; set; }

        public RowAttribute(string name)
        {
            Name = name;
        }
    }
}