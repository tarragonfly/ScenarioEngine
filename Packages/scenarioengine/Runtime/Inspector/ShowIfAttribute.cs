using System;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ShowIfAttribute : MemberConditionAttribute
    {
        public ShowIfAttribute(string member) : base(member)
        {
            order = DrawerOrder.Visibility;
        }

        public ShowIfAttribute(string member, object value) : base(member, value)
        {
            order = DrawerOrder.Visibility;
        }
    }
}