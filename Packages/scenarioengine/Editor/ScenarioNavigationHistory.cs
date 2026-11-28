using System;
using System.Collections.Generic;

namespace ScenarioEngine.Editor
{
    /// <summary>
    /// Exact place in a scenario used by navigation history and deep links. Carries asset
    /// identity alongside the scenario ID so duplicate IDs stay distinct and history
    /// survives renames.
    /// </summary>
    internal sealed class ScenarioNavigationLocation : IEquatable<ScenarioNavigationLocation>
    {
        public readonly string ScenarioId;
        public readonly string AssetGuid;
        public readonly string AssetPath;
        public readonly int CommandIndex;
        public readonly int Line;
        public readonly int Column;

        /// <summary>Read-only so a location can never change after it is recorded or compared.</summary>
        public ScenarioNavigationLocation(string scenarioId, int commandIndex = -1, int line = 0, int column = 0,
            string assetGuid = null, string assetPath = null)
        {
            ScenarioId = scenarioId;
            CommandIndex = commandIndex;
            Line = line;
            Column = column;
            AssetGuid = assetGuid;
            AssetPath = assetPath;
        }

        public static ScenarioNavigationLocation ForCommand(string scenarioId, int commandIndex)
        {
            return new ScenarioNavigationLocation(scenarioId, commandIndex);
        }

        public static ScenarioNavigationLocation ForText(string scenarioId, int line, int column)
        {
            return new ScenarioNavigationLocation(scenarioId, line: line, column: column);
        }

        public bool Equals(ScenarioNavigationLocation other)
        {
            if (other is null) return false;
            return string.Equals(ScenarioId, other.ScenarioId, StringComparison.Ordinal) &&
                   string.Equals(AssetGuid, other.AssetGuid, StringComparison.Ordinal) &&
                   string.Equals(AssetPath, other.AssetPath, StringComparison.Ordinal) &&
                   CommandIndex == other.CommandIndex && Line == other.Line && Column == other.Column;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as ScenarioNavigationLocation);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = ScenarioId?.GetHashCode() ?? 0;
                hash = (hash * 397) ^ (AssetGuid?.GetHashCode() ?? 0);
                hash = (hash * 397) ^ (AssetPath?.GetHashCode() ?? 0);
                hash = (hash * 397) ^ CommandIndex;
                hash = (hash * 397) ^ Line;
                hash = (hash * 397) ^ Column;
                return hash;
            }
        }
    }

    /// <summary>
    /// Back and Forward history for the Scenario Editor window. Lookups never mutate the stacks;
    /// history commits only after the caller reports a successful navigation.
    /// </summary>
    internal sealed class ScenarioNavigationHistory
    {
        private readonly List<ScenarioNavigationLocation> _back = new List<ScenarioNavigationLocation>();
        private readonly List<ScenarioNavigationLocation> _forward = new List<ScenarioNavigationLocation>();

        public ScenarioNavigationLocation Current { get; private set; }

        public bool CanGoBack => _back.Count > 0;

        public bool CanGoForward => _forward.Count > 0;

        public int BackCount => _back.Count;

        public int ForwardCount => _forward.Count;

        public void Record(ScenarioNavigationLocation location)
        {
            RecordWithPrevious(Current, location);
        }

        public void RecordWithPrevious(ScenarioNavigationLocation previous, ScenarioNavigationLocation location)
        {
            if (location == null || string.IsNullOrEmpty(location.ScenarioId)) return;
            if (Current != null && Current.Equals(location)) return;
            if (previous != null && previous.Equals(location)) return;
            if (previous != null) _back.Add(previous);
            _forward.Clear();
            Current = location;
        }

        /// <summary>Returns the Back destination without changing history.</summary>
        public bool PeekBack(out ScenarioNavigationLocation location)
        {
            location = _back.Count == 0 ? null : _back[_back.Count - 1];
            return location != null;
        }

        /// <summary>Returns the Forward destination without changing history.</summary>
        public bool PeekForward(out ScenarioNavigationLocation location)
        {
            location = _forward.Count == 0 ? null : _forward[_forward.Count - 1];
            return location != null;
        }

        /// <summary>
        /// Commits a successful Back navigation. The departure is captured before opening the
        /// destination so Back restores the exact location the user left from.
        /// </summary>
        public void CommitBack(ScenarioNavigationLocation departure, ScenarioNavigationLocation destination)
        {
            if (_back.Count == 0 || destination == null) return;
            ScenarioNavigationLocation leaving = departure ?? Current;
            if (leaving != null && !leaving.Equals(destination)) _forward.Add(leaving);
            _back.RemoveAt(_back.Count - 1);
            Current = destination;
        }

        /// <summary>Commits a successful Forward navigation.</summary>
        public void CommitForward(ScenarioNavigationLocation departure, ScenarioNavigationLocation destination)
        {
            if (_forward.Count == 0 || destination == null) return;
            ScenarioNavigationLocation leaving = departure ?? Current;
            if (leaving != null && !leaving.Equals(destination)) _back.Add(leaving);
            _forward.RemoveAt(_forward.Count - 1);
            Current = destination;
        }

        public bool TryGoBack(out ScenarioNavigationLocation location)
        {
            location = null;
            if (!PeekBack(out ScenarioNavigationLocation destination)) return false;
            CommitBack(Current, destination);
            location = Current;
            return true;
        }

        public bool TryGoForward(out ScenarioNavigationLocation location)
        {
            location = null;
            if (!PeekForward(out ScenarioNavigationLocation destination)) return false;
            CommitForward(Current, destination);
            location = Current;
            return true;
        }

        public void Clear()
        {
            _back.Clear();
            _forward.Clear();
            Current = null;
        }
    }
}