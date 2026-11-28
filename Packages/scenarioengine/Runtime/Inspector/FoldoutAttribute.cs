using System;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class FoldoutAttribute : Attribute
    {
        public string Title { get; }

        public FoldoutAttribute(string title)
        {
            Title = title;
        }
    }
}