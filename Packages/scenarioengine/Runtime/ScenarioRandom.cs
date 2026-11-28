namespace ScenarioEngine
{
    /// <summary>
    /// Random numbers for scenario random(): the same seed gives the same sequence in the editor and in
    /// players, and <see cref="State"/> is saved with the run so a loaded game continues the same sequence.
    /// Mulberry32 rather than System.Random or UnityEngine.Random, whose sequences are not guaranteed across
    /// platforms or versions and whose state cannot be saved.
    /// </summary>
    public sealed class ScenarioRandom
    {
        public uint State { get; set; }

        public ScenarioRandom(uint state)
        {
            State = state;
        }

        public uint NextUInt()
        {
            unchecked
            {
                State += 0x6D2B79F5u;
                uint mixed = State;
                mixed = (mixed ^ (mixed >> 15)) * (mixed | 1u);
                mixed ^= mixed + ((mixed ^ (mixed >> 7)) * (mixed | 61u));
                return mixed ^ (mixed >> 14);
            }
        }

        /// <summary>A whole number from <paramref name="min"/> to <paramref name="max"/>, both included. Requires min &lt;= max.</summary>
        public int NextInt(int min, int max)
        {
            ulong range = (ulong)((long)max - min + 1);
            return (int)(min + (long)((NextUInt() * range) >> 32));
        }

        /// <summary>A number from <paramref name="min"/> up to <paramref name="max"/>. Requires min &lt;= max.</summary>
        public float NextFloat(float min, float max)
        {
            double fraction = NextUInt() / 4294967296.0;
            return (float)(min + (fraction * ((double)max - min)));
        }
    }
}