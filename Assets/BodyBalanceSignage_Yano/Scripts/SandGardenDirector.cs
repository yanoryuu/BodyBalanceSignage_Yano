using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace BodyBalanceSignage.SandGarden
{
    // 体験全体の進行役。
    // - 在/不在の判定（重心値の変化が途絶えたら不在）
    // - 静止 → 石が落ちて同心円の波紋
    // - 無人時: 風化を強めて庭をリセットしつつ、「風」が薄い砂紋を描くアトラクト演出
    // - 砂を掃く音とチャイム
    public sealed class SandGardenDirector : MonoBehaviour
    {
        [SerializeField] BodyBalanceManager _bodyBalanceManager;
        [SerializeField] SandGardenController _controller;
        [SerializeField] SandCanvas _canvas;
        [SerializeField] SandCameraRig _cameraRig;
        [SerializeField] GameObject _rakeCursor;
        [SerializeField] AudioSource _scrapeSource;
        [SerializeField] AudioSource _chimeSource;

        [Header("セッション進行")]
        [SerializeField, Tooltip("1セッション（スケートで描く時間）の秒数")]
        float _sessionSeconds = 15f;
        [SerializeField, Tooltip("結果（俯瞰でのおひろめ）を表示する秒数")]
        float _resultSeconds = 8f;
        [SerializeField, Tooltip("結果表示のあと砂をならして次のセッションを始める")]
        bool _clearAfterResult = true;
        [SerializeField] string _resultText = "できあがり！";
        [SerializeField, Tooltip("スケート中に残り秒数を表示する")]
        bool _showSessionTimer = true;

        [Header("在/不在")]
        [SerializeField, Tooltip("重心がこの秒数変化しなければ不在とみなす")]
        float _absenceTimeout = 4f;
        [SerializeField, Tooltip("不在になってからアトラクト演出を始めるまでの秒数")]
        float _attractDelay = 8f;

        [Header("風化")]
        [SerializeField, Tooltip("プレイ中の平滑化率/秒")] float _activeSmoothing = 0.5f;
        [SerializeField, Tooltip("プレイ中の平坦化率/秒")] float _activeDecay = 0f;
        [SerializeField, Tooltip("無人時の平滑化率/秒")] float _idleSmoothing = 1.2f;
        [SerializeField, Tooltip("無人時の平坦化率/秒（庭が消えていく速さ）")] float _idleDecay = 0.06f;

        [Header("停止判定（スケートを止めると石が落ちる）")]
        [SerializeField, Tooltip("停止とみなすまでの秒数")]
        float _stillTime = 1.2f;
        [SerializeField, Tooltip("これ未満の傾きを「停止」とみなす（実機は体の揺れがあるので小さくしすぎない）")]
        float _minLean = 0.08f;
        [SerializeField, Tooltip("チャージゲージをカーソル付近に表示する")]
        bool _showStillnessGauge = true;

        [Header("石の波紋（サイズはワールド単位）")]
        [SerializeField, Tooltip("石の凹みの半径")] float _stoneRadius = 0.4f;
        [SerializeField, Tooltip("石の凹みの彫り強さ")] float _stoneDepth = 2.5f;
        [SerializeField, Tooltip("波紋の本数")] int _rippleCount = 4;
        [SerializeField, Tooltip("最初の波紋の半径")] float _rippleStartRadius = 0.55f;
        [SerializeField, Tooltip("最後の波紋の半径")] float _rippleEndRadius = 1.5f;
        [SerializeField, Tooltip("波紋が広がりきるまでの秒数")] float _rippleDuration = 0.85f;
        [SerializeField, Tooltip("最初の波紋の彫り強さ")] float _rippleDepthStart = 1.0f;
        [SerializeField, Tooltip("最後の波紋の彫り強さ（外側ほど浅い）")] float _rippleDepthEnd = 0.3f;

        [Header("アトラクト")]
        [SerializeField, Tooltip("風の軌跡の速さ")] float _attractWander = 0.06f;
        [SerializeField, Tooltip("風の熊手の幅（ワールド単位）")] float _attractWidth = 0.45f;
        [SerializeField, Tooltip("風の砂紋の彫り強さ")] float _attractDepth = 0.12f;
        [SerializeField, Tooltip("無人時に石を落とす間隔（秒）。0 以下で無効")]
        float _attractStoneInterval = 15f;
        [SerializeField] string _inviteText = "ボードに乗って、砂に模様を描いてみよう";

        enum Phase { Attract, Skating, Result }

        struct RingEvent
        {
            public float Time;
            public Vector2 Uv;
            public float Radius;
            public float Depth;
        }

        readonly List<RingEvent> _pendingRings = new List<RingEvent>();

        Vector2 _lastCog;
        float _lastActivityTime;
        float _stillSince = -1f;
        bool _stillArmed;
        bool _wasStopped;
        Vector2 _attractLast = new Vector2(0.5f, 0.5f);
        float _nextAttractStone;
        bool _wasPresent;
        Phase _phase = Phase.Attract;
        float _phaseEnd;
        GUIStyle _inviteStyle;
        GUIStyle _timerStyle;
        GUIStyle _resultStyle;

        public bool IsPresent => Time.time - _lastActivityTime < _absenceTimeout;

        // 静止チャージの進行度 0..1（ゲージ表示・デバッグ用）
        public float StillnessProgress { get; private set; }

        void Start()
        {
            // 起動直後は「不在」から始める（最初の入力でセッション開始）。
            // ちょうど不在になった直後の扱いにして、風の演出は _attractDelay 秒後から始まるようにする
            _lastActivityTime = Time.time - _absenceTimeout;
            _nextAttractStone = Time.time + _attractDelay + _attractStoneInterval;

            if (_scrapeSource != null)
            {
                _scrapeSource.loop = true;
                _scrapeSource.volume = 0f;
                _scrapeSource.Play();
            }
        }

        void Update()
        {
            var cog = _bodyBalanceManager != null ? _bodyBalanceManager.CenterOfGravity : Vector2.zero;

            // --- 在/不在: 値が動いていれば人が乗っている（人は必ず微細に揺れる）---
            if ((cog - _lastCog).sqrMagnitude > 0.005f * 0.005f)
                _lastActivityTime = Time.time;
            _lastCog = cog;

            bool present = IsPresent;
            if (present != _wasPresent)
            {
                _wasPresent = present;
                if (present) StartSession();
                else EnterAttract();
            }

            bool skating = present && _phase == Phase.Skating;
            if (_controller != null) _controller.DrawingEnabled = skating;
            if (_rakeCursor != null && _rakeCursor.activeSelf != skating) _rakeCursor.SetActive(skating);

            if (_canvas != null)
                _canvas.SetWind(
                    present ? _activeSmoothing : _idleSmoothing,
                    present ? _activeDecay : _idleDecay);

            if (skating)
            {
                if (Time.time >= _phaseEnd)
                {
                    EnterResult();
                }
                else
                {
                    UpdateStillness(cog);
                    UpdateScrapeSound();
                }
            }
            else
            {
                StillnessProgress = 0f;
                FadeScrapeSound();
            }

            // 結果表示が終わったら、まだ乗っていれば次のセッション、いなければアトラクトへ
            if (_phase == Phase.Result && Time.time >= _phaseEnd)
            {
                if (_clearAfterResult && _canvas != null) _canvas.Clear();
                if (present) StartSession();
                else EnterAttract();
            }

            if (!present && Time.time - _lastActivityTime > _absenceTimeout + _attractDelay)
                UpdateAttract();

            // デバッグ: スペースキーでカーソル位置に石を落とす（検知と演出の切り分け用）
            if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
                DropStoneAtCursor();

            FlushRings();
        }

        [ContextMenu("石を落とす（テスト）")]
        void DropStoneAtCursor()
            => DropStone(_controller != null ? _controller.CurrentUv : new Vector2(0.5f, 0.5f));

        // ---- フェーズ遷移 ----

        void StartSession()
        {
            _phase = Phase.Skating;
            _phaseEnd = Time.time + _sessionSeconds;
            _pendingRings.Clear(); // 予約済みの波紋がまっさらな砂に飛び火しないように
            _stillArmed = false;   // 乗った直後の直立で石が落ちないよう、一度滑ってから
            _stillSince = -1f;
            if (_canvas != null) _canvas.Clear(); // まっさらな砂からスタート
            if (_controller != null) _controller.ResetPose(); // 中央・上向きから滑り出す
            if (_cameraRig != null) _cameraRig.SetView(SandCameraRig.View.FirstPerson);
        }

        void EnterResult()
        {
            _phase = Phase.Result;
            _phaseEnd = Time.time + _resultSeconds;
            if (_cameraRig != null) _cameraRig.SetView(SandCameraRig.View.Overhead);
            if (_chimeSource != null && _chimeSource.clip != null)
                _chimeSource.PlayOneShot(_chimeSource.clip);
        }

        void EnterAttract()
        {
            _phase = Phase.Attract;
            if (_cameraRig != null) _cameraRig.SetView(SandCameraRig.View.Overhead);
            _attractLast = _controller != null ? _controller.CurrentUv : new Vector2(0.5f, 0.5f);
            _nextAttractStone = Time.time + _attractDelay + _attractStoneInterval;
        }

        // ---- 静止検知 ----

        // スケート操作では「傾けない＝その場で停止」。止まったまま _stillTime 経つと石が落ちる
        void UpdateStillness(Vector2 cog)
        {
            // 停止/滑走の判定にヒステリシスを持たせる（境界での揺れによるチャタリング防止）
            float threshold = _wasStopped ? _minLean * 1.5f : _minLean;
            bool stopped = cog.magnitude < threshold;
            _wasStopped = stopped;

            if (!stopped)
            {
                _stillArmed = true; // 一度滑ってから再チャージ
                _stillSince = -1f;
                StillnessProgress = 0f;
                return;
            }

            if (!_stillArmed)
            {
                StillnessProgress = 0f;
                return;
            }

            if (_stillSince < 0f) _stillSince = Time.time;

            StillnessProgress = Mathf.Clamp01((Time.time - _stillSince) / _stillTime);
            if (StillnessProgress >= 1f)
            {
                DropStone(_controller != null ? _controller.CurrentUv : new Vector2(0.5f, 0.5f));
                _stillArmed = false;
                _stillSince = -1f;
                StillnessProgress = 0f;
            }
        }

        // ---- 石の波紋 ----

        public void DropStone(Vector2 uv, float volume = 1f)
        {
            if (_canvas == null) return;

            _canvas.StampDot(uv, _stoneRadius, _stoneDepth);

            float now = Time.time;
            int count = Mathf.Max(1, _rippleCount);
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 1f : (float)i / (count - 1);
                _pendingRings.Add(new RingEvent
                {
                    Time = now + _rippleDuration * ((i + 1f) / count),
                    Uv = uv,
                    Radius = Mathf.Lerp(_rippleStartRadius, _rippleEndRadius, t),
                    Depth = Mathf.Lerp(_rippleDepthStart, _rippleDepthEnd, t),
                });
            }

            if (_chimeSource != null && _chimeSource.clip != null)
                _chimeSource.PlayOneShot(_chimeSource.clip, volume);
        }

        void FlushRings()
        {
            for (int i = _pendingRings.Count - 1; i >= 0; i--)
            {
                if (Time.time < _pendingRings[i].Time) continue;
                var e = _pendingRings[i];
                _canvas.StampRing(e.Uv, e.Radius, e.Depth);
                _pendingRings.RemoveAt(i);
            }
        }

        // ---- 音 ----

        void UpdateScrapeSound()
        {
            if (_scrapeSource == null || _controller == null) return;
            float level = _controller.StrokeLevel;
            _scrapeSource.volume = Mathf.Lerp(_scrapeSource.volume, level * 0.6f, Time.deltaTime * 8f);
            _scrapeSource.pitch = 0.85f + level * 0.35f;
        }

        void FadeScrapeSound()
        {
            if (_scrapeSource == null) return;
            _scrapeSource.volume = Mathf.Lerp(_scrapeSource.volume, 0f, Time.deltaTime * 6f);
        }

        // ---- アトラクト（無人時に風が砂紋を描く）----

        void UpdateAttract()
        {
            float t = Time.time * _attractWander;
            var uv = new Vector2(
                0.5f + (Mathf.PerlinNoise(t, 3.7f) - 0.5f) * 0.75f,
                0.5f + (Mathf.PerlinNoise(17.3f, t) - 0.5f) * 0.75f);

            // 距離計算はワールド単位（縦長の面でも筆致が均一になるように）
            var ws = _canvas.WorldSize;
            var targetW = Vector2.Scale(uv, ws);
            var lastW = Vector2.Scale(_attractLast, ws);
            var delta = targetW - lastW;
            float dist = delta.magnitude;
            const float spacing = 0.045f;
            if (dist >= spacing)
            {
                var dir = delta / dist;
                int steps = Mathf.Min(Mathf.FloorToInt(dist / spacing), 16);
                for (int i = 1; i <= steps; i++)
                {
                    var pw = lastW + dir * (spacing * i);
                    _canvas.StampRake(new Vector2(pw.x / ws.x, pw.y / ws.y), dir, _attractWidth, spacing * 2.2f, _attractDepth);
                }
                var endW = lastW + dir * (spacing * steps);
                _attractLast = new Vector2(endW.x / ws.x, endW.y / ws.y);
            }

            if (_attractStoneInterval > 0f && Time.time >= _nextAttractStone)
            {
                _nextAttractStone = Time.time + _attractStoneInterval;
                DropStone(new Vector2(Random.Range(0.25f, 0.75f), Random.Range(0.25f, 0.75f)), 0.35f);
            }
        }

        // ---- 誘い文句（無人時のみ）----

        void OnGUI()
        {
            DrawStillnessGauge();
            DrawSessionUi();

            if (IsPresent || string.IsNullOrEmpty(_inviteText)) return;

            if (_inviteStyle == null)
            {
                _inviteStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                };
            }
            _inviteStyle.fontSize = Mathf.Max(18, Screen.height / 20);

            float pulse = 0.6f + 0.3f * Mathf.Sin(Time.time * 2f);
            _inviteStyle.normal.textColor = new Color(1f, 1f, 1f, pulse);
            GUI.Label(new Rect(0f, Screen.height * 0.82f, Screen.width, Screen.height * 0.2f),
                _inviteText, _inviteStyle);
        }

        // スケート中の残り時間と、結果表示のテキスト
        void DrawSessionUi()
        {
            if (_phase == Phase.Skating && _showSessionTimer)
            {
                if (_timerStyle == null)
                {
                    _timerStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontStyle = FontStyle.Bold,
                    };
                }
                _timerStyle.fontSize = Mathf.Max(16, Screen.height / 32);
                _timerStyle.normal.textColor = new Color(1f, 1f, 1f, 0.75f);

                int remain = Mathf.Max(0, Mathf.CeilToInt(_phaseEnd - Time.time));
                GUI.Label(new Rect(0f, Screen.height * 0.03f, Screen.width, Screen.height * 0.06f),
                    $"のこり {remain} 秒", _timerStyle);
            }
            else if (_phase == Phase.Result && !string.IsNullOrEmpty(_resultText))
            {
                if (_resultStyle == null)
                {
                    _resultStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        fontStyle = FontStyle.Bold,
                    };
                }
                _resultStyle.fontSize = Mathf.Max(24, Screen.height / 14);
                float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 3f);
                _resultStyle.normal.textColor = new Color(1f, 1f, 1f, pulse);
                GUI.Label(new Rect(0f, Screen.height * 0.06f, Screen.width, Screen.height * 0.12f),
                    _resultText, _resultStyle);
            }
        }

        // 静止チャージの進行ゲージ（カーソルの少し下に表示）
        void DrawStillnessGauge()
        {
            if (!_showStillnessGauge || StillnessProgress < 0.05f) return;
            if (_rakeCursor == null || Camera.main == null) return;

            var sp = Camera.main.WorldToScreenPoint(_rakeCursor.transform.position);
            const float w = 90f, h = 8f;
            var back = new Rect(sp.x - w * 0.5f, Screen.height - sp.y + 28f, w, h);

            var prevColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.4f);
            GUI.DrawTexture(back, Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.9f);
            GUI.DrawTexture(new Rect(back.x, back.y, back.width * StillnessProgress, back.height),
                Texture2D.whiteTexture);
            GUI.color = prevColor;
        }
    }
}
