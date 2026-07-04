using UnityEngine;

namespace BodyBalanceSignage.RhythmGame
{
    [CreateAssetMenu(
        fileName = "RhythmGameSettings",
        menuName = "BodyBalanceSignage/Rhythm Game Settings")]
    public sealed class RhythmGameSettings : ScriptableObject
    {
        [SerializeField] TextAsset _chartCsv;

        [Header("Lane Resolver")]
        [SerializeField] float _laneThreshold = 0.3f;
        [SerializeField] float _laneHysteresis = 0.1f;

        [Header("Judgement")]
        [SerializeField] float _perfectWindow = 0.05f;
        [SerializeField] float _goodWindow = 0.15f;

        public TextAsset ChartCsv => _chartCsv;

        public LaneResolverSettings LaneResolverSettings => new()
        {
            Threshold = _laneThreshold,
            Hysteresis = _laneHysteresis,
        };

        public JudgementSettings JudgementSettings => new()
        {
            PerfectWindow = _perfectWindow,
            GoodWindow = _goodWindow,
        };
    }
}
