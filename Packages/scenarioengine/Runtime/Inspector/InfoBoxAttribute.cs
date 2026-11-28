using System;

using UnityEngine;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class InfoBoxAttribute : PropertyAttribute
    {
        public string Message { get; }

        public InfoBoxAttribute(string message) : base(true)
        {
            Message = message;
        }
    }
}