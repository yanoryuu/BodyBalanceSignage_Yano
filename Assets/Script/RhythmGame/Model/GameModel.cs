using System;
using R3;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class GameModel : IDisposable
    {
        const int ScorePerfect = 100;
        const int ScoreGood = 50;

        public ReactiveProperty<int> Score { get; } = new(0);
        public ReactiveProperty<int> Combo { get; } = new(0);
        public float SongTime { get; set; }

        public void ApplyJudgement(Judgement j)
        {
            switch (j)
            {
                case Judgement.Perfect:
                    Score.Value += ScorePerfect;
                    Combo.Value++;
                    break;
                case Judgement.Good:
                    Score.Value += ScoreGood;
                    Combo.Value++;
                    break;
                case Judgement.Miss:
                    Combo.Value = 0;
                    break;
            }
        }

        public void Dispose()
        {
            Score.Dispose();
            Combo.Dispose();
        }
    }
}
