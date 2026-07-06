using System;
using System.IO;
using System.Text;
using BodyBalanceSignage;
using BodyBalanceSignage.RhythmGame;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BodyBalanceSignage.RhythmGame.Editor
{
    // ステージ（床・レーン・判定ライン・ノーツプレハブ・音源・参照割り当て）を
    // エディタ上で構築するツール。パラメータを調整して何度でも作り直せる。
    public sealed class StageBuilderWindow : EditorWindow
    {
        [SerializeField] StageBuilderConfig _config = new();
        [SerializeField] float _analyzeSensitivity = 1f;
        [SerializeField] float _analyzeMinNoteGapBeats = 0.5f;
        [SerializeField] float _analyzeMinLaneChangeBeats = 1f;
        [SerializeField] bool _analyzeHolds = true;
        [SerializeField] float _analyzeHoldMinGapBeats = 1f;
        [SerializeField] bool _analyzeWalls = true;
        [SerializeField] float _analyzeWallIntervalBeats = 8f;
        [SerializeField] bool _analyzeAvoids = true;
        [SerializeField] float _analyzeTimingOffset = 0f;
        [SerializeField] int _analyzeSeed = 12345;
        [SerializeField] string _analyzeReport = "";
        Vector2 _scroll;

        [MenuItem("BodyBalanceSignage/Stage Builder")]
        static void Open() => GetWindow<StageBuilderWindow>("Stage Builder");

        [MenuItem("BodyBalanceSignage/仮ステージを構築（デフォルト設定）")]
        static void BuildDefault() => StageBuilderCore.Build(new StageBuilderConfig());

        void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.HelpBox(
                "対象シーンに Stage（床・レーン・判定ライン・レーンアンカー）を構築し、" +
                "ノーツプレハブ・譜面・音源を NodeSpawner / SoundManager / RhythmGameSettings に割り当てます。" +
                "既存の Stage は作り直されます。", MessageType.Info);

            EditorGUILayout.LabelField("対象", EditorStyles.boldLabel);
            _config.Scene = (SceneAsset)EditorGUILayout.ObjectField("シーン（未指定: SoundGame）", _config.Scene, typeof(SceneAsset), false);
            _config.ChartCsv = (TextAsset)EditorGUILayout.ObjectField("譜面CSV（未指定: SampleChart）", _config.ChartCsv, typeof(TextAsset), false);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("レイアウト", EditorStyles.boldLabel);
            _config.LaneSpacing = EditorGUILayout.FloatField("レーン間隔", _config.LaneSpacing);
            _config.StageLength = EditorGUILayout.FloatField("ステージ奥行き", _config.StageLength);
            _config.LaneWidth = EditorGUILayout.FloatField("レーン幅", _config.LaneWidth);
            _config.NoteHeight = EditorGUILayout.FloatField("ノーツ高さ", _config.NoteHeight);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("カメラ", EditorStyles.boldLabel);
            _config.CameraPosition = EditorGUILayout.Vector3Field("位置", _config.CameraPosition);
            _config.CameraEuler = EditorGUILayout.Vector3Field("回転（Euler）", _config.CameraEuler);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("配色", EditorStyles.boldLabel);
            _config.GroundColor = EditorGUILayout.ColorField("床", _config.GroundColor);
            _config.LaneSideColor = EditorGUILayout.ColorField("レーン（左右）", _config.LaneSideColor);
            _config.LaneCenterColor = EditorGUILayout.ColorField("レーン（中央）", _config.LaneCenterColor);
            _config.JudgeLineColor = EditorGUILayout.ColorField("判定ライン", _config.JudgeLineColor);
            _config.NoteColor = EditorGUILayout.ColorField("ノーツ", _config.NoteColor);
            _config.WallColor = EditorGUILayout.ColorField("ウォール", _config.WallColor);
            _config.AvoidColor = EditorGUILayout.ColorField("アボイド", _config.AvoidColor);
            _config.HoldColor = EditorGUILayout.ColorField("ホールド", _config.HoldColor);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("音源", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("未指定のものは仮の音（クリックトラック / ビープ）を WAV 生成して割り当てます。", MessageType.None);
            _config.MusicClip = (AudioClip)EditorGUILayout.ObjectField("楽曲", _config.MusicClip, typeof(AudioClip), false);
            using (new EditorGUI.DisabledScope(_config.MusicClip != null))
            {
                _config.GeneratedMusicBpm = EditorGUILayout.FloatField("生成楽曲の BPM", _config.GeneratedMusicBpm);
                _config.GeneratedMusicSeconds = EditorGUILayout.FloatField("生成楽曲の長さ（秒）", _config.GeneratedMusicSeconds);
            }
            _config.HitClip = (AudioClip)EditorGUILayout.ObjectField("ヒット SFX", _config.HitClip, typeof(AudioClip), false);
            _config.MissClip = (AudioClip)EditorGUILayout.ObjectField("ミス SFX", _config.MissClip, typeof(AudioClip), false);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("音楽解析（譜面の自動生成）", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "上の「楽曲」の AudioClip を解析し、小節ごとの曲の強度（静／普通／サビ）に合わせて、" +
                "体を左右に揺らすパターン（スウェイ / 振り子 / 階段 / バースト / ホールド）で譜面 CSV を自動生成します。" +
                "強アクセント → ウォール、サビのレーン移動後 → アボイドも配置します。", MessageType.None);
            _analyzeSensitivity = EditorGUILayout.Slider("検出感度", _analyzeSensitivity, 0.3f, 3f);
            _analyzeMinNoteGapBeats = EditorGUILayout.Slider("最小ノーツ間隔（拍）", _analyzeMinNoteGapBeats, 0.25f, 4f);
            _analyzeMinLaneChangeBeats = EditorGUILayout.Slider(
                new GUIContent("最小レーン移動間隔（拍）", "小さいほど左右の揺れが速くなる。1 拍なら毎拍スウェイできる"),
                _analyzeMinLaneChangeBeats, 0.5f, 8f);
            _analyzeHolds = EditorGUILayout.Toggle("ホールドを生成", _analyzeHolds);
            using (new EditorGUI.DisabledScope(!_analyzeHolds))
            {
                _analyzeHoldMinGapBeats = EditorGUILayout.Slider(
                    new GUIContent("ホールド化する間隔（拍）", "次の音までこの拍数以上空いた持続音をホールドにする。小さいほどホールドが増える"),
                    _analyzeHoldMinGapBeats, 0.5f, 8f);
            }
            _analyzeWalls = EditorGUILayout.Toggle("ウォールを生成", _analyzeWalls);
            using (new EditorGUI.DisabledScope(!_analyzeWalls))
            {
                _analyzeWallIntervalBeats = EditorGUILayout.Slider(
                    new GUIContent("ウォール間隔（拍）", "小さいほどウォールが増える"),
                    _analyzeWallIntervalBeats, 4f, 32f);
            }
            _analyzeAvoids = EditorGUILayout.Toggle("アボイドを生成", _analyzeAvoids);
            _analyzeTimingOffset = EditorGUILayout.Slider(
                new GUIContent("譜面タイミング補正（秒）", "生成後の譜面が音より遅いと感じたら負の値にする"),
                _analyzeTimingOffset, -0.2f, 0.2f);
            _analyzeSeed = EditorGUILayout.IntField(
                new GUIContent("パターンシード", "値を変えて再生成すると別のパターン構成になる"),
                _analyzeSeed);

            using (new EditorGUI.DisabledScope(_config.MusicClip == null))
            {
                if (GUILayout.Button(_config.MusicClip == null ? "分析（先に楽曲を指定してください）" : "分析してノーツを自動生成", GUILayout.Height(28)))
                {
                    var result = ChartAnalyzer.Analyze(_config.MusicClip, new ChartAnalyzer.Options
                    {
                        Sensitivity = _analyzeSensitivity,
                        MinNoteGapBeats = _analyzeMinNoteGapBeats,
                        MinLaneChangeBeats = _analyzeMinLaneChangeBeats,
                        GenerateHolds = _analyzeHolds,
                        HoldMinGapBeats = _analyzeHoldMinGapBeats,
                        GenerateWalls = _analyzeWalls,
                        WallIntervalBeats = _analyzeWallIntervalBeats,
                        GenerateAvoids = _analyzeAvoids,
                        TimingOffsetSec = _analyzeTimingOffset,
                        Seed = _analyzeSeed,
                    });
                    _analyzeReport = result.Report;
                    if (result.Success)
                    {
                        _config.ChartCsv = result.Chart;
                        StageBuilderCore.AssignChart(result.Chart); // 即プレイできるよう設定にも反映
                    }
                }
            }
            if (!string.IsNullOrEmpty(_analyzeReport))
                EditorGUILayout.HelpBox(_analyzeReport, MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("タイミング補正", EditorStyles.boldLabel);
            DrawTimingOffset();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("その他", EditorStyles.boldLabel);
            _config.AddMouseEmulator = EditorGUILayout.Toggle("マウスエミュレータを配置", _config.AddMouseEmulator);
            _config.MoveCamera = EditorGUILayout.Toggle("カメラを配置し直す", _config.MoveCamera);

            EditorGUILayout.Space(12);
            if (GUILayout.Button("ステージを構築", GUILayout.Height(36)))
            {
                StageBuilderCore.Build(_config);
            }

            EditorGUILayout.EndScrollView();
        }

        // RhythmGameSettings の TimingOffset を直接編集する。再生中の変更も即ゲームに反映される。
        void DrawTimingOffset()
        {
            var settings = AssetDatabase.LoadAssetAtPath<RhythmGameSettings>(StageBuilderCore.SettingsPath);
            if (settings == null)
            {
                EditorGUILayout.HelpBox($"{StageBuilderCore.SettingsPath} が見つかりません。", MessageType.Warning);
                return;
            }

            var so = new SerializedObject(settings);
            so.Update();
            var prop = so.FindProperty("_timingOffset");
            EditorGUILayout.Slider(prop, -1f, 1f,
                new GUIContent("タイミングオフセット（秒）", "正の値でノーツの到達が遅くなる。再生中にスライドしても即反映される"));

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("-10ms")) prop.floatValue -= 0.01f;
                if (GUILayout.Button("+10ms")) prop.floatValue += 0.01f;
                if (GUILayout.Button("リセット")) prop.floatValue = 0f;
            }

            if (so.ApplyModifiedProperties())
                EditorUtility.SetDirty(settings);
        }
    }

    [Serializable]
    public sealed class StageBuilderConfig
    {
        public SceneAsset Scene;
        public TextAsset ChartCsv;

        public float LaneSpacing = 1.5f;
        public float StageLength = 18f;
        public float LaneWidth = 1.35f;
        public float NoteHeight = 0.5f;

        public Vector3 CameraPosition = new(0f, 3.2f, -5.5f);
        public Vector3 CameraEuler = new(22f, 0f, 0f);

        public Color GroundColor = new(0.07f, 0.07f, 0.1f);
        public Color LaneSideColor = new(0.16f, 0.16f, 0.2f);
        public Color LaneCenterColor = new(0.22f, 0.22f, 0.28f);
        public Color JudgeLineColor = Color.white;
        public Color NoteColor = new(0.2f, 0.9f, 1f);
        public Color WallColor = new(1f, 0.25f, 0.2f);
        public Color AvoidColor = new(1f, 0.6f, 0.1f);
        public Color HoldColor = new(0.7f, 0.3f, 1f);

        public AudioClip MusicClip;
        public AudioClip HitClip;
        public AudioClip MissClip;
        public float GeneratedMusicBpm = 120f;
        public float GeneratedMusicSeconds = 48f;

        public bool AddMouseEmulator = true;
        public bool MoveCamera = true;
    }

    public static class StageBuilderCore
    {
        const string DefaultScenePath = "Assets/Scenes/SoundGame.unity";
        const string DefaultChartPath = "Assets/Chart/SampleChart.csv";
        const string PrefabDir = "Assets/Prefab";
        const string AudioDir = "Assets/Audio";
        public const string SettingsPath = "Assets/Resources/RhythmGameSettings.asset";
        const int SampleRate = 44100;

        public static void Build(StageBuilderConfig cfg)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            Directory.CreateDirectory(PrefabDir);
            Directory.CreateDirectory(AudioDir);
            AssetDatabase.Refresh();

            var notePrefab = CreateNotePrefab("NotePrefab", PrimitiveType.Cube, new Vector3(0.8f, 0.8f, 0.25f), cfg.NoteColor);
            var wallPrefab = CreateNotePrefab("WallPrefab", PrimitiveType.Cube, new Vector3(1.3f, 2.2f, 0.25f), cfg.WallColor);
            var avoidPrefab = CreateNotePrefab("AvoidPrefab", PrimitiveType.Sphere, new Vector3(0.8f, 0.8f, 0.8f), cfg.AvoidColor);
            var holdPrefab = CreateNotePrefab("HoldPrefab", PrimitiveType.Cube, new Vector3(0.8f, 0.8f, 1.5f), cfg.HoldColor);

            var music = cfg.MusicClip != null ? cfg.MusicClip
                : CreateWav("TempMusic", BuildClickTrack(cfg.GeneratedMusicBpm, cfg.GeneratedMusicSeconds));
            var hit = cfg.HitClip != null ? cfg.HitClip : CreateWav("TempHit", BuildTone(880f, 0.12f, 0.7f));
            var miss = cfg.MissClip != null ? cfg.MissClip : CreateWav("TempMiss", BuildTone(180f, 0.25f, 0.7f));

            var scenePath = cfg.Scene != null ? AssetDatabase.GetAssetPath(cfg.Scene) : DefaultScenePath;
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != scenePath)
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

            var stage = RebuildStageGeometry(cfg);
            if (cfg.MoveCamera) SetupCamera(cfg);
            AssignSpawner(stage, notePrefab, wallPrefab, avoidPrefab, holdPrefab);
            AssignSoundManager(music, hit, miss);
            AssignChartToSettings(cfg);
            if (cfg.AddMouseEmulator) SetupMouseEmulator();

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[StageBuilder] ステージの構築が完了しました。再生してマウス左ドラッグ（左右）でプレイできます。");
        }

        // ---- ステージジオメトリ ----

        static GameObject RebuildStageGeometry(StageBuilderConfig cfg)
        {
            var old = GameObject.Find("Stage");
            if (old != null) UnityEngine.Object.DestroyImmediate(old);

            var stage = new GameObject("Stage");
            float zCenter = cfg.StageLength * 0.5f - 5f;

            CreateBlock(stage.transform, "Ground",
                new Vector3(0f, -0.06f, zCenter),
                new Vector3(cfg.LaneSpacing * 2f + cfg.LaneWidth * 2f, 0.1f, cfg.StageLength),
                cfg.GroundColor);
            CreateBlock(stage.transform, "LaneStripLeft",
                new Vector3(-cfg.LaneSpacing, 0f, zCenter), new Vector3(cfg.LaneWidth, 0.02f, cfg.StageLength), cfg.LaneSideColor);
            CreateBlock(stage.transform, "LaneStripCenter",
                new Vector3(0f, 0f, zCenter), new Vector3(cfg.LaneWidth, 0.02f, cfg.StageLength), cfg.LaneCenterColor);
            CreateBlock(stage.transform, "LaneStripRight",
                new Vector3(cfg.LaneSpacing, 0f, zCenter), new Vector3(cfg.LaneWidth, 0.02f, cfg.StageLength), cfg.LaneSideColor);

            var line = CreateBlock(stage.transform, "JudgementLine",
                new Vector3(0f, 0.03f, 0f),
                new Vector3(cfg.LaneSpacing * 2f + cfg.LaneWidth * 1.3f, 0.04f, 0.12f),
                cfg.JudgeLineColor);
            var lineMat = line.GetComponent<Renderer>().sharedMaterial;
            lineMat.EnableKeyword("_EMISSION");
            lineMat.SetColor("_EmissionColor", cfg.JudgeLineColor * 1.5f);

            CreateAnchor(stage.transform, "LaneLeft", new Vector3(-cfg.LaneSpacing, cfg.NoteHeight, 0f));
            CreateAnchor(stage.transform, "LaneCenter", new Vector3(0f, cfg.NoteHeight, 0f));
            CreateAnchor(stage.transform, "LaneRight", new Vector3(cfg.LaneSpacing, cfg.NoteHeight, 0f));

            return stage;
        }

        static GameObject CreateBlock(Transform parent, string name, Vector3 pos, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = GetOrCreateMaterial($"Mat_{name}", color);
            return go;
        }

        static void CreateAnchor(Transform parent, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent);
            go.transform.localPosition = pos;
        }

        static void SetupCamera(StageBuilderConfig cfg)
        {
            var cam = Camera.main;
            if (cam == null) return;
            cam.transform.position = cfg.CameraPosition;
            cam.transform.rotation = Quaternion.Euler(cfg.CameraEuler);
        }

        // ---- プレハブ / マテリアル ----

        static GameObject CreateNotePrefab(string name, PrimitiveType type, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.localScale = scale;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = GetOrCreateMaterial($"Mat_{name}", color);

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
            UnityEngine.Object.DestroyImmediate(go);
            return prefab;
        }

        static Material GetOrCreateMaterial(string name, Color color)
        {
            var path = $"{PrefabDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            return mat;
        }

        // ---- 参照の割り当て ----

        static void AssignSpawner(GameObject stage, GameObject note, GameObject wall, GameObject avoid, GameObject hold)
        {
            var spawner = UnityEngine.Object.FindFirstObjectByType<NoteObjectSpawner>();
            if (spawner == null)
            {
                Debug.LogError("[StageBuilder] NoteObjectSpawner がシーンに見つかりません。");
                return;
            }

            var so = new SerializedObject(spawner);
            so.FindProperty("_laneLeft").objectReferenceValue = stage.transform.Find("LaneLeft");
            so.FindProperty("_laneCenter").objectReferenceValue = stage.transform.Find("LaneCenter");
            so.FindProperty("_laneRight").objectReferenceValue = stage.transform.Find("LaneRight");
            so.FindProperty("_notePrefab").objectReferenceValue = note;
            so.FindProperty("_wallPrefab").objectReferenceValue = wall;
            so.FindProperty("_avoidPrefab").objectReferenceValue = avoid;
            so.FindProperty("_holdPrefab").objectReferenceValue = hold;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void AssignSoundManager(AudioClip music, AudioClip hit, AudioClip miss)
        {
            var manager = UnityEngine.Object.FindFirstObjectByType<SoundManager>();
            if (manager == null)
            {
                Debug.LogError("[StageBuilder] SoundManager がシーンに見つかりません。");
                return;
            }

            foreach (var src in manager.GetComponents<AudioSource>())
                UnityEngine.Object.DestroyImmediate(src);

            var so = new SerializedObject(manager);
            so.FindProperty("_music").objectReferenceValue = AddSource(manager.gameObject, music);
            so.FindProperty("_hitSfx").objectReferenceValue = AddSource(manager.gameObject, hit);
            so.FindProperty("_missSfx").objectReferenceValue = AddSource(manager.gameObject, miss);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static AudioSource AddSource(GameObject go, AudioClip clip)
        {
            var src = go.AddComponent<AudioSource>();
            src.clip = clip;
            src.playOnAwake = false;
            return src;
        }

        static void AssignChartToSettings(StageBuilderConfig cfg)
        {
            var chart = cfg.ChartCsv != null ? cfg.ChartCsv : AssetDatabase.LoadAssetAtPath<TextAsset>(DefaultChartPath);
            AssignChart(chart);
        }

        public static void AssignChart(TextAsset chart)
        {
            var settings = AssetDatabase.LoadAssetAtPath<RhythmGameSettings>(SettingsPath);
            if (settings == null || chart == null)
            {
                Debug.LogError($"[StageBuilder] 設定または譜面が見つかりません: settings={settings}, chart={chart}");
                return;
            }

            var so = new SerializedObject(settings);
            so.FindProperty("_chartCsv").objectReferenceValue = chart;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
        }

        static void SetupMouseEmulator()
        {
            var old = GameObject.Find("MouseEmulator");
            if (old != null) UnityEngine.Object.DestroyImmediate(old);

            var manager = UnityEngine.Object.FindFirstObjectByType<BodyBalanceManager>();
            if (manager == null)
            {
                Debug.LogError("[StageBuilder] BodyBalanceManager がシーンに見つかりません。");
                return;
            }

            var go = new GameObject("MouseEmulator");
            var emulator = go.AddComponent<BodyBalanceManagerMouseEmulator>();
            var so = new SerializedObject(emulator);
            so.FindProperty("_bodyBalanceManager").objectReferenceValue = manager;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ---- 仮音源の生成（クリック音楽 + 判定 SFX を WAV で出力）----

        static AudioClip CreateWav(string name, float[] samples)
        {
            var path = $"{AudioDir}/{name}.wav";
            File.WriteAllBytes(path, EncodeWav(samples));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        // クリックトラック。4拍ごとにアクセント。譜面の offset と同じ時間軸で鳴る。
        static float[] BuildClickTrack(float bpm, float duration)
        {
            float beatInterval = 60f / Mathf.Max(bpm, 1f);
            var buf = new float[(int)(duration * SampleRate)];

            for (int beat = 0; beat * beatInterval < duration; beat++)
            {
                bool accent = beat % 4 == 0;
                AddTone(buf, beat * beatInterval, accent ? 1500f : 1000f, 0.05f, accent ? 0.8f : 0.45f);
            }
            return buf;
        }

        static float[] BuildTone(float freq, float duration, float amp)
        {
            var buf = new float[(int)(duration * SampleRate) + 1];
            AddTone(buf, 0f, freq, duration, amp);
            return buf;
        }

        static void AddTone(float[] buf, float startSec, float freq, float durationSec, float amp)
        {
            int start = (int)(startSec * SampleRate);
            int length = (int)(durationSec * SampleRate);
            for (int i = 0; i < length && start + i < buf.Length; i++)
            {
                float t = (float)i / SampleRate;
                float envelope = 1f - (float)i / length; // 線形減衰
                buf[start + i] += amp * envelope * Mathf.Sin(2f * Mathf.PI * freq * t);
            }
        }

        static byte[] EncodeWav(float[] samples)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            int byteCount = samples.Length * 2;
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + byteCount);
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((short)1);          // PCM
            w.Write((short)1);          // モノラル
            w.Write(SampleRate);
            w.Write(SampleRate * 2);    // バイトレート
            w.Write((short)2);          // ブロックアライン
            w.Write((short)16);         // ビット深度
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(byteCount);
            foreach (var s in samples)
                w.Write((short)(Mathf.Clamp(s, -1f, 1f) * short.MaxValue));
            return ms.ToArray();
        }
    }
}
