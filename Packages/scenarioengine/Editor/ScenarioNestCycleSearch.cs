using System;
using System.Collections.Generic;
using System.Linq;

namespace ScenarioEngine.Editor
{
    internal sealed class ScenarioNestCycle
    {
        public string NestingId;
        public string NestedId;
        public string Path;
    }

    internal sealed class ScenarioNestCycleSearch
    {
        private const int NotReached = -1;

        private readonly Dictionary<string, List<ScenarioReference>> _edges;
        private readonly List<string> _ids = new List<string>();
        private readonly Dictionary<string, int> _visitOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _earliestReachable = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _cycleGroups = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<int, int[]> _targetsInGroup = new Dictionary<int, int[]>();
        private readonly Stack<string> _ungrouped = new Stack<string>();
        private int _groupCount;

        public ScenarioNestCycleSearch(Dictionary<string, List<ScenarioReference>> edges) => _edges = edges;

        public List<ScenarioNestCycle> FindCycles()
        {
            foreach (string id in _edges.Keys)
                if (!_visitOrder.ContainsKey(id)) GroupScenariosThatReachEachOther(id);

            List<ScenarioNestCycle> cycles = new List<ScenarioNestCycle>();
            HashSet<string> reportedPaths = new HashSet<string>(StringComparer.Ordinal);
            IEnumerable<IGrouping<string, ScenarioReference>> nestsInCycles = _edges.Values.SelectMany(targets => targets)
                .Where(reference => reference.EdgeKind == "nest" && StaysInGroup(reference))
                .GroupBy(reference => reference.TargetId);
            foreach (IGrouping<string, ScenarioReference> nests in nestsInCycles)
            {
                int[] reachedFrom = FindShortestPathsInGroup(nests.Key);
                foreach (ScenarioReference reference in nests)
                {
                    string path = DescribeCycle(reachedFrom, reference.SourceId);
                    if (reportedPaths.Add(path))
                        cycles.Add(new ScenarioNestCycle { NestingId = reference.SourceId, NestedId = reference.TargetId, Path = path });
                }
            }

            return cycles;
        }

        private void GroupScenariosThatReachEachOther(string id)
        {
            int order = _visitOrder.Count;
            int earliest = order;
            _visitOrder.Add(id, order);
            _ids.Add(id);
            _ungrouped.Push(id);
            if (_edges.TryGetValue(id, out List<ScenarioReference> targets))
            {
                foreach (ScenarioReference reference in targets)
                {
                    string targetId = reference.TargetId;
                    if (!_visitOrder.ContainsKey(targetId)) GroupScenariosThatReachEachOther(targetId);
                    if (_cycleGroups.ContainsKey(targetId)) continue;
                    if (!_earliestReachable.TryGetValue(targetId, out int targetEarliest)) targetEarliest = _visitOrder[targetId];
                    earliest = Math.Min(earliest, targetEarliest);
                }
            }

            _earliestReachable.Add(id, earliest);
            if (earliest != order) return;
            string member;
            do
            {
                member = _ungrouped.Pop();
                _cycleGroups.Add(member, _groupCount);
            }
            while (member != id);
            _groupCount++;
        }

        private bool StaysInGroup(ScenarioReference reference) => _cycleGroups[reference.SourceId] == _cycleGroups[reference.TargetId];

        private int[] FindShortestPathsInGroup(string startId)
        {
            int[] reachedFrom = new int[_ids.Count];
            Array.Fill(reachedFrom, NotReached);
            int start = _visitOrder[startId];
            reachedFrom[start] = start;
            Queue<int> pending = new Queue<int>();
            pending.Enqueue(start);
            while (pending.Count > 0)
            {
                int scenario = pending.Dequeue();
                foreach (int target in FindTargetsInGroup(scenario))
                {
                    if (reachedFrom[target] != NotReached) continue;
                    reachedFrom[target] = scenario;
                    pending.Enqueue(target);
                }
            }

            return reachedFrom;
        }

        private int[] FindTargetsInGroup(int scenario)
        {
            if (_targetsInGroup.TryGetValue(scenario, out int[] targets)) return targets;
            targets = _edges[_ids[scenario]].Where(StaysInGroup).Select(reference => _visitOrder[reference.TargetId]).Distinct().ToArray();
            _targetsInGroup.Add(scenario, targets);
            return targets;
        }

        private string DescribeCycle(int[] reachedFrom, string nestingId)
        {
            List<string> ids = new List<string> { nestingId };
            for (int scenario = _visitOrder[nestingId]; reachedFrom[scenario] != scenario; scenario = reachedFrom[scenario])
                ids.Add(_ids[reachedFrom[scenario]]);
            ids.Reverse();
            int first = 0;
            for (int index = 1; index < ids.Count; index++)
                if (string.CompareOrdinal(ids[index], ids[first]) < 0) first = index;

            List<string> path = new List<string>(ids.Count + 1);
            for (int step = 0; step <= ids.Count; step++) path.Add(ids[(first + step) % ids.Count]);
            return string.Join(" -> ", path);
        }
    }
}
