using R3;

namespace BodyBalanceSignage.RhythmGame
{
    public interface IGameView
    {
        void Bind(ReadOnlyReactiveProperty<int> score, ReadOnlyReactiveProperty<int> combo);
    }
}
