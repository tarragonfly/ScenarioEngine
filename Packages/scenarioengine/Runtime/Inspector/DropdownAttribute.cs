using System;

using UnityEngine;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class DropdownAttribute : PropertyAttribute
    {
        public string ChoicesMember { get; }
        public bool AllowTyping { get; set; }

        public DropdownAttribute(string choicesMember)
        {
            ChoicesMember = choicesMember;
        }
    }
}