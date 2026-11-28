using System;

using UnityEngine;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HideLabelAttribute : PropertyAttribute
    {
        public HideLabelAttribute() : base(true)
        {
            order = DrawerOrder.Label;
        }
    }
}