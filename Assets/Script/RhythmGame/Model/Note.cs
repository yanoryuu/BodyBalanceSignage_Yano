namespace BodyBalanceSignage.RhythmGame
{
    public sealed class Note
    {
        public Lane Lane { get; set; }
        public NoteType Type { get; set; }
        public float TargetTime { get; set; }
        public NoteState State { get; set; }

        public float EndTime { get; set; }
        public bool IsHolding { get; set; }
    }
}
