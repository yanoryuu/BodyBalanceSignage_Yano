namespace BodyBalanceSignage.RhythmGame
{
    public enum Lane { Left = 0, Center = 1, Right = 2 }
    public enum Judgement { Perfect, Good, Miss }
    public enum NoteType { Note, Wall, Avoid, Hold }
    public enum NoteState { Pending, InWindow, Judged }
}
