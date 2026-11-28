using System;

using UnityEngine;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ReadOnlyAttribute : PropertyAttribute
    {
        public ReadOnlyAttribute() : base(true)
        {
            order = DrawerOrder.ReadOnly;
        }
    }
}