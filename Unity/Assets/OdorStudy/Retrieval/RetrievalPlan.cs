using System;

namespace OdorStudy.Retrieval
{
    internal readonly struct RetrievalTrial
    {
        internal readonly int Number;
        internal readonly bool ToneRight;
        internal readonly bool StarRight;
        internal readonly int Pulse;
        internal readonly double PlannedActiveSeconds;

        internal RetrievalTrial(int number, bool toneRight, bool starRight, int pulse, double plannedActiveSeconds)
        {
            Number = number;
            ToneRight = toneRight;
            StarRight = starRight;
            Pulse = pulse;
            PlannedActiveSeconds = plannedActiveSeconds;
        }
    }

    internal sealed class RetrievalPlan
    {
        internal int Seed { get; }
        internal int TrialCount => Trials.Length;
        internal int PulseCount => 6;
        internal double TrialSeconds => 4d;
        internal double StarDelaySeconds => 1.5d;
        internal double PulseSeconds => 3d;
        internal RetrievalTrial[] Trials { get; }

        private RetrievalPlan(int seed)
        {
            Seed = seed;
            const int count = 300;
            int[] sides = ShuffledSides(count, new Random(Seed));
            int[] pulses = PlacePulses(count, PulseCount, new Random(Seed ^ 0x184f34df));
            Trials = new RetrievalTrial[count];
            for (int i = 0; i < count; i++)
            {
                int pair = sides[i];
                Trials[i] = new RetrievalTrial(i + 1, (pair & 2) != 0, (pair & 1) != 0,
                    pulses[i], i * TrialSeconds);
            }
        }

        internal static RetrievalPlan Create(string participantId)
        {
            if (string.IsNullOrWhiteSpace(participantId))
                throw new ArgumentException("A participant ID is required for the retrieval schedule.", nameof(participantId));

            // FNV-1a keeps the participant-derived seed stable across launches and machines.
            uint hash = 2166136261u;
            foreach (char character in participantId.Trim().ToUpperInvariant())
                hash = unchecked((hash ^ character) * 16777619u);

            return new RetrievalPlan((int)(hash & int.MaxValue));
        }

        private static int[] ShuffledSides(int count, Random random)
        {
            var pairs = new int[count];
            for (int i = 0; i < pairs.Length; i++)
                pairs[i] = i % 4;

            for (int i = pairs.Length - 1; i > 0; i--)
            {
                int other = random.Next(i + 1);
                int swap = pairs[i];
                pairs[i] = pairs[other];
                pairs[other] = swap;
            }

            return pairs;
        }

        private static int[] PlacePulses(int count, int pulseCount, Random random)
        {
            var pulses = new int[count];
            int index = 30;
            for (int pulse = 1; pulse <= pulseCount; pulse++)
            {
                pulses[index] = pulse;
                index += random.Next(30, 46);
            }

            return pulses;
        }
    }
}
