using System;
using R3;
using UnityEngine;
using VContainer;
using VContainer.Unity;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class BalanceSource : IStartable, IDisposable
    {
        readonly BodyBalanceManager _manager;
        readonly ReactiveProperty<Vector2> _cog = new(Vector2.zero);
        IDisposable _loop;

        public ReadOnlyReactiveProperty<Vector2> CenterOfGravity => _cog;

        [Inject]
        public BalanceSource(BodyBalanceManager manager) => _manager = manager;

        public void Start() =>
            _loop = Observable.EveryUpdate()
                .Select(_ => _manager.CenterOfGravity)
                .DistinctUntilChanged()
                .Subscribe(v => _cog.Value = v);

        public void Dispose()
        {
            _loop?.Dispose();
            _cog.Dispose();
        }
    }
}
