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

        [Header("Timing")]
        [Tooltip("譜面全体のタイミング補正（秒）。正の値でノーツの到達が遅くなる。再生中も変更が即反映される")]
        [SerializeField] float _timingOffset = 0f;

        public TextAsset ChartCsv => _chartCsv;
        public float TimingOffset => _timingOffset;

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
