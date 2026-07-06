using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace BodyBalanceSignage.RhythmGame.Editor
{
    // 譜面 CSV を手打ちで編集するエディタ。楽曲をプレビュー再生しながら
    // シークバーでスクラブでき、再生中は A/S/D キーでリアルタイム打ち込みもできる。
    public sealed class ChartEditorWindow : EditorWindow
    {
        [Serializable]
        class Row
        {
            public int L, C, R;
            public int Get(int lane) => lane == 0 ? L : lane == 1 ? C : R;
            public void Set(int lane, int v)
            {
                if (lane == 0) L = v;
                else if (lane == 1) C = v;
                else R = v;
            }
        }

        [SerializeField] TextAsset _chartAsset;
        [SerializeField] AudioClip _clip;
        [SerializeField] float _bpm = 120f;
        [SerializeField] int _resolution = 4;
        [SerializeField] float _offset = 0f;
        [SerializeField] List<Row> _rows = new();
        [SerializeField] string _savePath = "Assets/Chart/NewChart.csv";
        [SerializeField] bool _autoScroll = true;

        int _brush; // 0=Note 1=Wall 2=Avoid 3=Hold 4=消しゴム
        int _holdPendingRow = -1;
        int _holdPendingLane = -1;

        bool _isPlaying;
        double _playAnchorEditorTime;
        float _playAnchorSongTime;
        float _pausedTime;

        Vector2 _scroll;
        const float RowH = 22f;
        const float LaneW = 72f;
        const float LabelW = 90f;

        static readonly string[] BrushNames = { "ノーツ", "ウォール", "アボイド", "ホールド", "消しゴム" };
        static readonly string[] LaneNames = { "Left", "Center", "Right" };

        float RowDur => 60f / Mathf.Max(_bpm, 1f) / Mathf.Max(_resolution, 1);
        float SongLength => _clip != null ? _clip.length : _offset + _rows.Count * RowDur;
        float CurrentTime => _isPlaying
            ? _playAnchorSongTime + (float)(EditorApplication.timeSinceStartup - _playAnchorEditorTime)
            : _pausedTime;

        [MenuItem("BodyBalanceSignage/Chart Editor")]
        static void Open() => GetWindow<ChartEditorWindow>("Chart Editor");

        void OnEnable() => EditorApplication.update += OnEditorUpdate;

        void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            StopPlayback();
        }

        void OnEditorUpdate()
        {
            if (!_isPlaying) return;
            if (CurrentTime >= SongLength)
            {
                _pausedTime = 0f;
                StopPlayback();
            }
            Repaint();
        }

        void OnGUI()
        {
            HandleLiveKeys();
            DrawFileControls();
            DrawTransport();
            DrawBrushes();
            DrawGrid();
        }

        // ---- ファイル / メタ情報 ----

        void DrawFileControls()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                _chartAsset = (TextAsset)EditorGUILayout.ObjectField("譜面CSV", _chartAsset, typeof(TextAsset), false);
                using (new EditorGUI.DisabledScope(_chartAsset == null))
                {
                    if (GUILayout.Button("読み込み", GUILayout.Width(70))) LoadFromAsset();
                }
                if (GUILayout.Button("新規", GUILayout.Width(50)))
                {
                    _rows.Clear();
                    _chartAsset = null;
                    _holdPendingRow = -1;
                }
            }

            _clip = (AudioClip)EditorGUILayout.ObjectField("楽曲", _clip, typeof(AudioClip), false);

            using (new EditorGUILayout.HorizontalScope())
            {
                _bpm = EditorGUILayout.FloatField("BPM", _bpm);
                _resolution = Mathf.Max(1, EditorGUILayout.IntField("分解能（行/拍）", _resolution));
                _offset = EditorGUILayout.FloatField("オフセット（秒）", _offset);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                _savePath = EditorGUILayout.TextField("保存先", _savePath);
                if (GUILayout.Button("保存", GUILayout.Width(70))) Save();
                if (GUILayout.Button("保存して設定に割り当て", GUILayout.Width(150)))
                {
                    var saved = Save();
                    if (saved != null) StageBuilderCore.AssignChart(saved);
                }
            }
        }

        // ---- 再生コントロール / シークバー ----

        void DrawTransport()
        {
            EditorGUILayout.Space(4);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(_clip == null))
                {
                    if (GUILayout.Button(_isPlaying ? "■ 一時停止" : "▶ 再生", GUILayout.Width(90), GUILayout.Height(24)))
                        TogglePlay();
                    if (GUILayout.Button("|◀ 先頭へ", GUILayout.Width(80), GUILayout.Height(24)))
                        Seek(0f);
                }
                _autoScroll = GUILayout.Toggle(_autoScroll, "再生位置に追従", GUILayout.Width(110));
                GUILayout.Label($"{CurrentTime:0.00} / {SongLength:0.00} 秒", EditorStyles.boldLabel);
            }

            EditorGUI.BeginChangeCheck();
            float t = EditorGUILayout.Slider("シーク", CurrentTime, 0f, SongLength);
            if (EditorGUI.EndChangeCheck())
                Seek(t);

            if (_clip == null)
                EditorGUILayout.HelpBox("楽曲を指定すると再生・シークができます。", MessageType.None);
        }

        void DrawBrushes()
        {
            EditorGUILayout.Space(4);
            _brush = GUILayout.Toolbar(_brush, BrushNames);
            string hint = _brush == 3
                ? (_holdPendingRow >= 0
                    ? $"ホールド: 始点 {LaneNames[_holdPendingLane]} 行{_holdPendingRow} — 同レーンの下の行をクリックして終点を決定"
                    : "ホールド: 始点のセルをクリック → 同レーンの終点セルをクリック")
                : "セルをクリックで配置 / もう一度クリックで削除。再生中は A / S / D キーで 左 / 中 / 右 に配置";
            EditorGUILayout.LabelField(hint, EditorStyles.miniLabel);
        }

        // ---- グリッド ----

        void DrawGrid()
        {
            EnsureRowCapacity();

            var area = GUILayoutUtility.GetRect(10, 100000, 10, 100000,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float gridW = LabelW + 3 * LaneW;
            float contentH = _rows.Count * RowH;

            float playheadY = (CurrentTime - _offset) / RowDur * RowH;
            if (_isPlaying && _autoScroll)
                _scroll.y = Mathf.Clamp(playheadY - area.height * 0.4f, 0f, Mathf.Max(0f, contentH - area.height));

            _scroll = GUI.BeginScrollView(area, _scroll, new Rect(0, 0, gridW, contentH));

            int first = Mathf.Max(0, (int)(_scroll.y / RowH) - 1);
            int last = Mathf.Min(_rows.Count - 1, (int)((_scroll.y + area.height) / RowH) + 1);

            for (int r = first; r <= last; r++)
            {
                float y = r * RowH;
                bool beatRow = r % _resolution == 0;

                if (beatRow)
                {
                    GUI.Label(new Rect(2, y, LabelW - 4, RowH),
                        $"♩{r / _resolution + 1}  {_offset + r * RowDur:0.00}s", EditorStyles.miniLabel);
                    EditorGUI.DrawRect(new Rect(0, y, gridW, 1), new Color(1f, 1f, 1f, 0.25f));
                }

                for (int lane = 0; lane < 3; lane++)
                {
                    var rect = new Rect(LabelW + lane * LaneW, y + 1, LaneW - 2, RowH - 2);
                    int v = _rows[r].Get(lane);

                    bool pending = r == _holdPendingRow && lane == _holdPendingLane;
                    GUI.backgroundColor = pending ? Color.yellow : CellColor(v, beatRow);
                    if (GUI.Button(rect, CellLabel(v)))
                        ApplyBrush(r, lane);
                }
            }
            GUI.backgroundColor = Color.white;

            // 再生ヘッド
            if (playheadY >= 0f && playheadY <= contentH)
                EditorGUI.DrawRect(new Rect(0, playheadY, gridW, 2), new Color(1f, 0.3f, 0.3f, 0.9f));

            GUI.EndScrollView();
        }

        static Color CellColor(int v, bool beatRow) => v switch
        {
            1 => new Color(0.2f, 0.9f, 1f),
            2 => new Color(1f, 0.3f, 0.25f),
            3 => new Color(1f, 0.6f, 0.1f),
            4 => new Color(0.7f, 0.3f, 1f),
            5 => new Color(0.55f, 0.35f, 0.75f),
            6 => new Color(0.7f, 0.3f, 1f),
            _ => beatRow ? new Color(0.85f, 0.85f, 0.9f) : new Color(0.7f, 0.7f, 0.75f),
        };

        static string CellLabel(int v) => v switch
        {
            1 => "●",
            2 => "WALL",
            3 => "AVOID",
            4 => "H 始",
            5 => "│",
            6 => "H 終",
            _ => "",
        };

        // ---- 編集操作 ----

        void ApplyBrush(int row, int lane)
        {
            switch (_brush)
            {
                case 0: ToggleValue(row, lane, 1); break;
                case 1: ToggleValue(row, lane, 2); break;
                case 2: ToggleValue(row, lane, 3); break;
                case 3: HoldClick(row, lane); break;
                case 4: ClearCell(row, lane); break;
            }
            Repaint();
        }

        void ToggleValue(int row, int lane, int v)
        {
            _holdPendingRow = -1;
            _rows[row].Set(lane, _rows[row].Get(lane) == v ? 0 : v);
        }

        void HoldClick(int row, int lane)
        {
            if (_holdPendingRow < 0 || _holdPendingLane != lane || row <= _holdPendingRow)
            {
                // 始点を（置き直しも含めて）設定
                _holdPendingRow = row;
                _holdPendingLane = lane;
                return;
            }

            _rows[_holdPendingRow].Set(lane, 4);
            for (int r = _holdPendingRow + 1; r < row; r++)
                _rows[r].Set(lane, 5);
            _rows[row].Set(lane, 6);
            _holdPendingRow = -1;
        }

        // ホールドの一部を消したら、つながっている 4/5/6 をまとめて消す
        void ClearCell(int row, int lane)
        {
            _holdPendingRow = -1;
            int v = _rows[row].Get(lane);
            if (v is 4 or 5 or 6)
            {
                int r = row;
                while (r >= 0 && _rows[r].Get(lane) is 4 or 5 or 6)
                {
                    int cur = _rows[r].Get(lane);
                    _rows[r].Set(lane, 0);
                    if (cur == 4) break;
                    r--;
                }
                r = row + 1;
                while (v != 6 && r < _rows.Count && _rows[r].Get(lane) is 5 or 6)
                {
                    int cur = _rows[r].Get(lane);
                    _rows[r].Set(lane, 0);
                    if (cur == 6) break;
                    r++;
                }
            }
            else
            {
                _rows[row].Set(lane, 0);
            }
        }

        // 再生中のリアルタイム打ち込み（A/S/D = 左/中/右）。テキスト入力中は無効。
        void HandleLiveKeys()
        {
            if (!_isPlaying || EditorGUIUtility.editingTextField) return;
            var e = Event.current;
            if (e.type != EventType.KeyDown) return;

            int lane = e.keyCode switch
            {
                KeyCode.A => 0,
                KeyCode.S => 1,
                KeyCode.D => 2,
                _ => -1,
            };
            if (lane < 0) return;

            int row = Mathf.RoundToInt((CurrentTime - _offset) / RowDur);
            if (row < 0) return;
            while (_rows.Count <= row) _rows.Add(new Row());
            _rows[row].Set(lane, 1);
            e.Use();
            Repaint();
        }

        void EnsureRowCapacity()
        {
            int needed = _clip != null
                ? Mathf.CeilToInt(Mathf.Max(0f, _clip.length - _offset) / RowDur)
                : _resolution * 32;
            needed += _resolution * 4; // 末尾に余白
            while (_rows.Count < needed) _rows.Add(new Row());
        }

        // ---- 再生 ----

        void TogglePlay()
        {
            if (_isPlaying)
            {
                _pausedTime = CurrentTime;
                StopPlayback();
            }
            else if (_clip != null)
            {
                StartPlaybackAt(_pausedTime);
            }
        }

        void Seek(float t)
        {
            t = Mathf.Clamp(t, 0f, SongLength);
            _pausedTime = t;
            if (_isPlaying) StartPlaybackAt(t);
        }

        void StartPlaybackAt(float t)
        {
            AudioPreview.Play(_clip, t);
            _playAnchorSongTime = t;
            _playAnchorEditorTime = EditorApplication.timeSinceStartup;
            _isPlaying = true;
        }

        void StopPlayback()
        {
            AudioPreview.Stop();
            _isPlaying = false;
        }

        // ---- 読み書き ----

        void LoadFromAsset()
        {
            _rows.Clear();
            _holdPendingRow = -1;

            foreach (var raw in _chartAsset.text.Split('\n'))
            {
                var line = raw.Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (line.StartsWith("#"))
                {
                    var kv = line.Substring(1).Trim().Split('=');
                    if (kv.Length != 2) continue;
                    switch (kv[0].Trim())
                    {
                        case "bpm": float.TryParse(kv[1].Trim(), out _bpm); break;
                        case "resolution": int.TryParse(kv[1].Trim(), out _resolution); break;
                        case "offset": float.TryParse(kv[1].Trim(), out _offset); break;
                    }
                    continue;
                }
                var cells = line.Split(',');
                var row = new Row();
                for (int lane = 0; lane < 3 && lane < cells.Length; lane++)
                {
                    if (int.TryParse(cells[lane].Trim(), out int v))
                        row.Set(lane, v);
                }
                _rows.Add(row);
            }
            _savePath = AssetDatabase.GetAssetPath(_chartAsset);
        }

        TextAsset Save()
        {
            if (string.IsNullOrEmpty(_savePath) || !_savePath.StartsWith("Assets/"))
            {
                Debug.LogError("[ChartEditor] 保存先は Assets/ 以下のパスを指定してください。");
                return null;
            }

            var sb = new StringBuilder();
            sb.AppendLine("# ChartEditor で編集");
            sb.AppendLine($"#bpm={_bpm:0.##}");
            sb.AppendLine($"#resolution={_resolution}");
            sb.AppendLine($"#offset={_offset:0.###}");

            int lastUsed = 0;
            for (int r = 0; r < _rows.Count; r++)
                if (_rows[r].L != 0 || _rows[r].C != 0 || _rows[r].R != 0) lastUsed = r;
            for (int r = 0; r <= lastUsed; r++)
                sb.AppendLine($"{_rows[r].L},{_rows[r].C},{_rows[r].R}");

            Directory.CreateDirectory(Path.GetDirectoryName(_savePath));
            File.WriteAllText(_savePath, sb.ToString(), new UTF8Encoding(false));
            AssetDatabase.ImportAsset(_savePath, ImportAssetOptions.ForceUpdate);
            _chartAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(_savePath);
            Debug.Log($"[ChartEditor] 保存しました: {_savePath}");
            return _chartAsset;
        }
    }

    // エディタ内で AudioClip をプレビュー再生する（UnityEditor.AudioUtil を利用）
    static class AudioPreview
    {
        static readonly Type Util = typeof(AudioImporter).Assembly.GetType("UnityEditor.AudioUtil");
        const BindingFlags Flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        public static void Play(AudioClip clip, float timeSec)
        {
            Stop();
            if (clip == null) return;

            int sample = Mathf.Clamp((int)(timeSec * clip.frequency), 0, Mathf.Max(0, clip.samples - 1));
            var m = Find("PlayPreviewClip") ?? Find("PlayClip");
            if (m == null)
            {
                Debug.LogError("[ChartEditor] このUnityバージョンではプレビュー再生APIが見つかりませんでした。");
                return;
            }
            m.Invoke(null, new object[] { clip, sample, false });

            // Unity 6 などでは PlayPreviewClip の開始サンプル指定が無視され、
            // 一時停止からの再開が曲頭に戻ってしまうため、再生開始後に明示的にシークする
            SetSamplePosition(clip, sample);
        }

        static void SetSamplePosition(AudioClip clip, int sample)
        {
            var m = Util?.GetMethod("SetPreviewClipSamplePosition", Flags, null, new[] { typeof(AudioClip), typeof(int) }, null)
                 ?? Util?.GetMethod("SetClipSamplePosition", Flags, null, new[] { typeof(AudioClip), typeof(int) }, null);
            m?.Invoke(null, new object[] { clip, sample });
        }

        public static void Stop()
        {
            var m = Util?.GetMethod("StopAllPreviewClips", Flags) ?? Util?.GetMethod("StopAllClips", Flags);
            m?.Invoke(null, null);
        }

        static MethodInfo Find(string name) =>
            Util?.GetMethod(name, Flags, null, new[] { typeof(AudioClip), typeof(int), typeof(bool) }, null);
    }
}
