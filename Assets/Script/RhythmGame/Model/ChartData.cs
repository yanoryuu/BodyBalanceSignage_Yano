using System.Collections.Generic;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class ChartData
    {
        public float Bpm { get; }
        public int Resolution { get; }
        public float Offset { get; }
        public IReadOnlyList<Note> Notes { get; }

        public ChartData(float bpm, int resolution, float offset, IReadOnlyList<Note> notes)
        {
            Bpm = bpm;
            Resolution = resolution;
            Offset = offset;
            Notes = notes;
        }
    }
}
