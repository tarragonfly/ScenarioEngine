using System;

namespace ScenarioEngine
{
    /// <summary>
    /// Overrides the named-argument key used when parsing a field from a .scn text file.
    /// Applied to public fields on a CommandBase subclass that has [ScenarioKeyword].
    /// 
    /// Example: A field named TrackName with [ScenarioKeywordAlias("track")] will match
    /// @anim track:Idle instead of requiring @anim trackname:Idle.
    /// 
    /// Also controls positional ordering via Order (lower values are matched first).
    /// Fields without this attribute are not representable in text.
    /// </summary>
    [AttributeUsage(AttributeTargets.Field, Inherited = false, AllowMultiple = false)]
    public sealed class ScenarioKeywordAliasAttribute : Attribute
    {
        public string Alias { get; }
        public int Order { get; set; } = int.MaxValue;
        public string[] AcceptedAliases { get; set; } = Array.Empty<string>();
        public bool Required { get; set; }
        public bool Quote { get; set; }

        public ScenarioKeywordAliasAttribute(string alias)
        {
            Alias = alias;
        }
    }
}