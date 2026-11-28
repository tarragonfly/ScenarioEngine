using System;

namespace ScenarioEngine.Inspector
{
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class ErrorIfAttribute : MemberConditionAttribute
    {
        public string Message { get; }

        public ErrorIfAttribute(string member, string message) : base(member)
        {
            Message = message;
            order = DrawerOrder.Error;
        }

        public ErrorIfAttribute(string member, object value, string message) : base(member, value)
        {
            Message = message;
            order = DrawerOrder.Error;
        }
    }
}