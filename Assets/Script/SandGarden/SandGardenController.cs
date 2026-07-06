using UnityEngine;

namespace BodyBalanceSignage.SandGarden
{
    // スケート型の操舵で熊手を滑らせ、軌跡に沿って砂紋をスタンプする。
    // 一人称カメラに合わせて常に「自分の向き」基準: 前傾（y）＝進む / 左右の傾き（x）＝曲がる
    public sealed class SandGardenController : MonoBehaviour
    {
        [SerializeField] BodyBalanceManager _bodyBalanceManager;
        [SerializeField] SandCanvas _canvas;
        [SerializeField] Renderer _surfaceRenderer; // UV→ワールド変換に使う
        [SerializeField] Transform _rakeCursor;

        [Header("スケート操作（一人称・進行方向基準）")]
        [SerializeField, Tooltip("前後（Y軸）を反転する")]
        bool _invertY;
        [SerializeField, Tooltip("前傾最大時の滑走速度（ワールド単位/秒）")]
        float _maxSpeed = 6f;
        [SerializeField, Tooltip("左右の傾き最大時の旋回速度（度/秒）")]
        float _turnSpeed = 160f;
        [SerializeField, Tooltip("これ未満の傾きは無視する（ドリフト防止）")]
        float _deadZone = 0.06f;
        [SerializeField, Tooltip("入力の追従速さ。大きいほど機敏")]
        float _inputLerp = 6f;
        [SerializeField, Tooltip("後傾でバックできるようにする")]
        bool _allowBackward;

        [Header("描画（サイズ・速度はワールド単位）")]
        [SerializeField, Tooltip("熊手の幅")] float _rakeWidth = 0.7f;
        [SerializeField, Tooltip("スタンプ間隔")] float _stampSpacing = 0.045f;
        [SerializeField, Tooltip("ゆっくり動いたときの彫り強さ")] float _depthSlow = 0.5f;
        [SerializeField, Tooltip("速く動いたときの彫り強さ")] float _depthFast = 0.15f;
        [SerializeField, Tooltip("この速度（/秒）で彫りが最も浅くなる")] float _fastSpeed = 8f;

        Vector2 _pos = new Vector2(0.5f, 0.5f); // UV
        Vector2 _posW;                          // ワールド
        float _headingDeg;                      // 進行方位（0 = 画面上方向）
        Vector2 _cogSmooth;
        Vector2 _lastStamp;

        // Director から制御・参照するための公開状態
        public bool DrawingEnabled { get; set; } = true;
        public Vector2 CurrentUv => _pos;
        public float StrokeLevel { get; private set; } // 0..1 掃いている強さ（音などに使う）

        void Start()
        {
            ResetPose();
        }

        // セッション開始時などに中央・上向きへ戻す
        public void ResetPose()
        {
            var worldSize = _canvas != null ? _canvas.WorldSize : Vector2.one;
            _posW = worldSize * 0.5f;
            _headingDeg = 0f;
            _cogSmooth = Vector2.zero;
            _pos = new Vector2(0.5f, 0.5f);
            _lastStamp = _pos;
            ApplyCursor(_pos, Vector2.up);
        }

        void Update()
        {
            var raw = _bodyBalanceManager != null ? _bodyBalanceManager.CenterOfGravity : Vector2.zero;
            if (_invertY) raw.y = -raw.y;
            raw = ApplyDeadZone(raw);

            float dt = Mathf.Max(Time.deltaTime, 1e-5f);
            _cogSmooth = Vector2.Lerp(_cogSmooth, raw, 1f - Mathf.Exp(-_inputLerp * dt));

            var worldSize = _canvas.WorldSize;
            var prevW = _posW;

            if (DrawingEnabled)
            {
                // 操舵: x で旋回、y の前傾で進む（常に自分の向き基準）
                _headingDeg += _cogSmooth.x * _turnSpeed * dt;
                float forward = _allowBackward
                    ? Mathf.Clamp(_cogSmooth.y, -0.5f, 1f)
                    : Mathf.Max(0f, _cogSmooth.y);
                _posW += HeadingDir() * (forward * _maxSpeed * dt);

                // 砂面の端では滑らせて止める
                float margin = _rakeWidth * 0.5f;
                _posW.x = Mathf.Clamp(_posW.x, margin, worldSize.x - margin);
                _posW.y = Mathf.Clamp(_posW.y, margin, worldSize.y - margin);
            }
            else
            {
                _posW = Vector2.Scale(_pos, worldSize); // 位置は凍結
            }

            _pos = ToUv(_posW, worldSize);

            float speed = (_posW - prevW).magnitude / dt;
            float depth = Mathf.Lerp(_depthSlow, _depthFast, Mathf.Clamp01(speed / _fastSpeed));
            StrokeLevel = DrawingEnabled ? Mathf.Clamp01(speed / _fastSpeed) : 0f;

            // 前回スタンプ位置から一定間隔で埋めながら押す（速度やフレームレートに濃さが依存しないように）
            var lastW = Vector2.Scale(_lastStamp, worldSize);
            var delta = _posW - lastW;
            float dist = delta.magnitude;
            if (DrawingEnabled && dist >= _stampSpacing)
            {
                var dir = delta / dist;
                int steps = Mathf.Min(Mathf.FloorToInt(dist / _stampSpacing), 64);
                for (int i = 1; i <= steps; i++)
                {
                    var pw = lastW + dir * (_stampSpacing * i);
                    _canvas.StampRake(ToUv(pw, worldSize), dir, _rakeWidth, _stampSpacing * 2.2f, depth);
                }
                _lastStamp = ToUv(lastW + dir * (_stampSpacing * steps), worldSize);
            }
            else if (!DrawingEnabled)
            {
                _lastStamp = _pos; // 再開時に線が飛ばないように追従だけさせる
            }

            // カーソルは常に進行方位を向く（その場旋回でもカメラが回る）
            ApplyCursor(_pos, HeadingDir());
        }

        Vector2 HeadingDir() =>
            new Vector2(Mathf.Sin(_headingDeg * Mathf.Deg2Rad), Mathf.Cos(_headingDeg * Mathf.Deg2Rad));

        // 中心付近の微小な傾きを無視し、それ以上は滑らかに 0..1 へ再マップする
        Vector2 ApplyDeadZone(Vector2 v)
        {
            float m = v.magnitude;
            if (m < _deadZone) return Vector2.zero;
            return v / m * Mathf.Clamp01((m - _deadZone) / (1f - _deadZone));
        }

        static Vector2 ToUv(Vector2 world, Vector2 worldSize) =>
            new Vector2(world.x / worldSize.x, world.y / worldSize.y);

        void ApplyCursor(Vector2 uv, Vector2 dir)
        {
            if (_rakeCursor == null || _surfaceRenderer == null) return;

            var b = _surfaceRenderer.bounds;
            _rakeCursor.position = new Vector3(
                Mathf.Lerp(b.min.x, b.max.x, uv.x),
                b.max.y + 0.05f,
                Mathf.Lerp(b.min.z, b.max.z, uv.y));

            if (dir.sqrMagnitude > 1e-6f)
            {
                // カーソルのローカル X（櫛歯の並び）が進行方向と直交するように回す
                float angle = Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg;
                _rakeCursor.rotation = Quaternion.Euler(0f, angle, 0f);
            }
        }
    }
}
