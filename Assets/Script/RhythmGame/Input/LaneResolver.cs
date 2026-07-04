using System;
using R3;
using UnityEngine;
using VContainer;

namespace BodyBalanceSignage.RhythmGame
{
    public sealed class LaneResolver : IDisposable
    {
        readonly LaneResolverSettings _settings;
        readonly ReactiveProperty<Lane> _currentLane = new(Lane.Center);
        IDisposable _subscription;

        // ヒステリシス計算用に量子化後レーンを保持
        Lane _quantized = Lane.Center;

        public ReadOnlyReactiveProperty<Lane> CurrentLane => _currentLane;

        [Inject]
        public LaneResolver(BalanceSource balanceSource, LaneResolverSettings settings)
        {
            _settings = settings;
            _subscription = balanceSource.CenterOfGravity
                .Select(Quantize)
                .DistinctUntilChanged()
                .Subscribe(lane => _currentLane.Value = lane);
        }

        // Center→Left/Right の閾値は Threshold、Left/Right→Center の閾値は Threshold-Hysteresis（戻りにくくする）
        Lane Quantize(Vector2 cog)
        {
            float x = cog.x;
            switch (_quantized)
            {
                case Lane.Center:
                    if (x < -_settings.Threshold) _quantized = Lane.Left;
                    else if (x > _settings.Threshold) _quantized = Lane.Right;
                    break;
                case Lane.Left:
                    if (x > -(_settings.Threshold - _settings.Hysteresis))
                        _quantized = Lane.Center;
                    break;
                case Lane.Right:
                    if (x < _settings.Threshold - _settings.Hysteresis)
                        _quantized = Lane.Center;
                    break;
            }
            return _quantized;
        }

        public void Dispose()
        {
            _subscription?.Dispose();
            _currentLane.Dispose();
        }
    }
}
