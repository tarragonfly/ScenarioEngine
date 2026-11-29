using System;
using System.Collections.Generic;
using System.Globalization;

namespace ScenarioEngine
{
    internal readonly struct ReleaseVersion : IComparable<ReleaseVersion>
    {
        private readonly int[] _numbers;

        private ReleaseVersion(int[] numbers)
        {
            _numbers = numbers;
        }

        public static bool TryParse(string text, out ReleaseVersion version)
        {
            version = default;
            if (string.IsNullOrWhiteSpace(text)) return false;

            string[] parts = text.Trim().Split('.');
            List<int> numbers = new List<int>(parts.Length);
            foreach (string part in parts)
            {
                if (part.Length == 0 || !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                    return false;
                numbers.Add(number);
            }

            while (numbers.Count > 1 && numbers[numbers.Count - 1] == 0) numbers.RemoveAt(numbers.Count - 1);
            version = new ReleaseVersion(numbers.ToArray());
            return true;
        }

        public int CompareTo(ReleaseVersion other)
        {
            int[] mine = _numbers ?? Array.Empty<int>();
            int[] theirs = other._numbers ?? Array.Empty<int>();
            for (int index = 0; index < Math.Max(mine.Length, theirs.Length); index++)
            {
                int difference = (index < mine.Length ? mine[index] : 0).CompareTo(index < theirs.Length ? theirs[index] : 0);
                if (difference != 0) return difference;
            }

            return 0;
        }

        public static bool operator <(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) < 0;
        public static bool operator >(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) > 0;
        public static bool operator <=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) <= 0;
        public static bool operator >=(ReleaseVersion left, ReleaseVersion right) => left.CompareTo(right) >= 0;

        public static string NotAReleaseVersionMessage(string label, string text) =>
            $"{label} '{text}' isn't a release version. Use numbers separated by dots, like 1.4.2.";
    }
}
