using UnityEngine;

namespace BodyBalanceSignage
{
    /// <summary>
    /// アニメーションの再生タイムラインを、カメラの位置で操作する。
    /// カメラの X / Y / Z 位置を MotionTime へ直接対応させる。
    /// </summary>
    public class ControlAnimTimeByCameraAxis : MonoBehaviour
    {
        public enum CameraAxis
        {
            X,
            Y,
            Z
        }

        public enum OutOfRangeMode
        {
            /// <summary>
            /// 範囲外では、最初または最後の状態を表示し続ける
            /// </summary>
            Clamp,

            /// <summary>
            /// 範囲外では Renderer を非表示にする
            /// </summary>
            Hide,

            /// <summary>
            /// 範囲外でも MotionTime をループさせる
            /// </summary>
            Loop
        }

        [Header("Animator")]
        [SerializeField]
        private Animator _animator;

        [SerializeField]
        private string _motionTimeParameterName = "MotionTime";

        [Header("Camera")]
        [SerializeField]
        private Camera _targetCamera;

        [SerializeField]
        private CameraAxis _cameraAxis = CameraAxis.Z;

        [Header("Camera Axis Range")]
        [Tooltip("MotionTime = 0.0 になるカメラ位置")]
        [SerializeField]
        private float _cameraValueAtStart = -10.0f;

        [Tooltip("MotionTime = 1.0 になるカメラ位置")]
        [SerializeField]
        private float _cameraValueAtEnd = 10.0f;

        [Header("Out Of Range")]
        [SerializeField]
        private OutOfRangeMode _outOfRangeMode = OutOfRangeMode.Clamp;

        [Header("Hide Mode Targets")]
        [Tooltip("Hide モード時に非表示にする Renderer。未設定なら子階層から自動取得します。")]
        [SerializeField]
        private Renderer[] _targetRenderers;

        [Header("Options")]
        [Tooltip("MotionTime の最大値。1.0で先頭に戻ってしまう場合は 0.999 などにしてください。")]
        [SerializeField]
        private float _maxMotionTime = 1.0f;

        [Header("Debug")]
        [SerializeField, Range(0.0f, 1.0f)]
        private float _motionTime = 0.0f;

        public float MotionTime => _motionTime;

        private void Reset()
        {
            _animator = GetComponent<Animator>();
            _targetCamera = Camera.main;
            _targetRenderers = GetComponentsInChildren<Renderer>();
        }

        private void Awake()
        {
            Initialize();
        }

        private void OnEnable()
        {
            Initialize();
        }

        private void Initialize()
        {
            if (_animator == null)
            {
                _animator = GetComponent<Animator>();
            }

            if (_targetCamera == null)
            {
                _targetCamera = Camera.main;
            }

            if (_targetRenderers == null || _targetRenderers.Length == 0)
            {
                _targetRenderers = GetComponentsInChildren<Renderer>();
            }
        }

        private void Update()
        {
            if (_animator == null)
            {
                return;
            }

            if (_targetCamera == null)
            {
                return;
            }

            float cameraValue = GetCameraAxisValue();

            float range = _cameraValueAtEnd - _cameraValueAtStart;

            if (Mathf.Approximately(range, 0.0f))
            {
                SetVisible(true);
                ApplyMotionTime(0.0f);
                return;
            }

            float rawT = (cameraValue - _cameraValueAtStart) / range;

            bool isOutOfRange = rawT < 0.0f || rawT > 1.0f;

            switch (_outOfRangeMode)
            {
                case OutOfRangeMode.Clamp:
                    SetVisible(true);
                    ApplyMotionTime(Mathf.Clamp01(rawT));
                    break;

                case OutOfRangeMode.Hide:
                    if (isOutOfRange)
                    {
                        SetVisible(false);
                    }
                    else
                    {
                        SetVisible(true);
                        ApplyMotionTime(rawT);
                    }
                    break;

                case OutOfRangeMode.Loop:
                    SetVisible(true);
                    ApplyMotionTime(Mathf.Repeat(rawT, 1.0f));
                    break;
            }
        }

        private float GetCameraAxisValue()
        {
            Vector3 cameraPosition = _targetCamera.transform.position;

            switch (_cameraAxis)
            {
                case CameraAxis.X:
                    return cameraPosition.x;

                case CameraAxis.Y:
                    return cameraPosition.y;

                case CameraAxis.Z:
                default:
                    return cameraPosition.z;
            }
        }

        private void ApplyMotionTime(float t)
        {
            t = Mathf.Clamp01(t);

            float max = Mathf.Clamp01(_maxMotionTime);

            _motionTime = Mathf.Lerp(0.0f, max, t);

            _animator.SetFloat(_motionTimeParameterName, _motionTime);
        }

        private void SetVisible(bool visible)
        {
            if (_targetRenderers == null)
            {
                return;
            }

            foreach (Renderer renderer in _targetRenderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                if (renderer.enabled != visible)
                {
                    renderer.enabled = visible;
                }
            }
        }
    }
}