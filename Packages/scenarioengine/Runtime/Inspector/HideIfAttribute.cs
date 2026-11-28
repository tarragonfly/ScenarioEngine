using System;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class HideIfAttribute : MemberConditionAttribute
    {
        public HideIfAttribute(string member) : base(member)
        {
            order = DrawerOrder.Visibility;
        }

        public HideIfAttribute(string member, object value) : base(member, value)
        {
            order = DrawerOrder.Visibility;
        }
    }
}