using UnityEngine;

namespace ScenarioEngine.Inspector
{
    public abstract class MemberConditionAttribute : PropertyAttribute
    {
        public string Member { get; }
        public object Value { get; }
        public bool ComparesValue { get; }

        protected MemberConditionAttribute(string member) : base(true)
        {
            Member = member;
        }

        protected MemberConditionAttribute(string member, object value) : base(true)
        {
            Member = member;
            Value = value;
            ComparesValue = true;
        }
    }
}