using System;

using UnityEngine;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class LabelAttribute : PropertyAttribute
    {
        public string Text { get; }

        public LabelAttribute(string text) : base(true)
        {
            Text = text;
            order = DrawerOrder.Label;
        }
    }
}