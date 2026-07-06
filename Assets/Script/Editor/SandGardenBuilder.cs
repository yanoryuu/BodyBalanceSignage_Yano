using System.IO;
using BodyBalanceSignage.SandGarden;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BodyBalanceSignage.SandGarden.Editor
{
    // 砂紋アートのシーン（砂面・カメラ・ライト・重心入力・熊手カーソル）を自動構築する
    public static class SandGardenBuilder
    {
        const string ScenePath = "Assets/Scenes/SandGarden.unity";
        const string MatDir = "Assets/Prefab";

        [MenuItem("BodyBalanceSignage/砂紋アート シーンを構築")]
        public static void Build()
        {
            var surfaceShader = Shader.Find("SandGarden/Surface");
            var stampShader = Shader.Find("SandGarden/Stamp");
            var stampSetShader = Shader.Find("SandGarden/StampSet");
            var erodeShader = Shader.Find("SandGarden/Erode");
            if (surfaceShader == null || stampShader == null || stampSetShader == null || erodeShader == null)
            {
                Debug.LogError("[SandGarden] シェーダが見つかりません。Assets/Shader/SandGarden/ を確認してください。");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // カメラ: 縦型サイネージ（1080x1920, 9:16）向け。
            // 実行中は SandCameraRig が制御する（スケート中=一人称 / 結果・無人時=俯瞰）
            var cam = Camera.main;
            cam.transform.position = new Vector3(0f, 13.9f, 0f);
            cam.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            cam.orthographic = false;
            cam.fieldOfView = 60f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.08f, 0.10f);

            // スカイボックス: 生成した夜の枯山水パノラマ（Assets/Textures/SandGardenSky.png）。
            // 一人称視点で砂面の向こうに夜の庭が見える
            var skyTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Textures/SandGardenSky.png");
            if (skyTex != null)
            {
                var skyMat = GetOrCreateMaterial("Mat_SandGardenSky", Shader.Find("Skybox/Panoramic"));
                skyMat.SetTexture("_MainTex", skyTex);
                skyMat.SetFloat("_Exposure", 1.0f);
                RenderSettings.skybox = skyMat;
                cam.clearFlags = CameraClearFlags.Skybox;
            }
            else
            {
                Debug.LogWarning("[SandGarden] Assets/Textures/SandGardenSky.png が見つからないため、単色背景を使います。");
            }

            // ライト: 低い角度からの斜光で砂紋に陰影を出す
            var light = Object.FindFirstObjectByType<Light>();
            light.transform.rotation = Quaternion.Euler(32f, -40f, 0f);
            light.color = new Color(1f, 0.96f, 0.90f);
            light.intensity = 1.15f;

            // 砂面。標準 Plane は UV が 180° 回転して貼られるため、
            // UV(0,0)=手前左 / UV(1,1)=奥右 を保証した自前メッシュを使う。
            // 表示範囲 9x16 より一回り大きくして縁が見えないようにする
            var surfaceSize = new Vector2(10f, 17f);
            var plane = new GameObject("SandSurface", typeof(MeshFilter), typeof(MeshRenderer));
            plane.GetComponent<MeshFilter>().sharedMesh = GetOrCreateSurfaceMesh(surfaceSize.x, surfaceSize.y);

            var sandMat = GetOrCreateMaterial("Mat_SandSurface", surfaceShader);
            sandMat.SetVector("_LightDir", -light.transform.forward);
            sandMat.SetFloat("_UvAspect", surfaceSize.y / surfaceSize.x);
            plane.GetComponent<Renderer>().sharedMaterial = sandMat;

            // 熊手カーソル（ローカル X = 櫛歯の並び方向。幅は Controller の熊手幅に合わせる）
            var cursor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cursor.name = "RakeCursor";
            cursor.transform.localScale = new Vector3(0.75f, 0.08f, 0.14f);
            Object.DestroyImmediate(cursor.GetComponent<Collider>());
            var cursorMat = GetOrCreateMaterial("Mat_RakeCursor", Shader.Find("Universal Render Pipeline/Lit"));
            cursorMat.SetColor("_BaseColor", new Color(0.35f, 0.22f, 0.12f));
            cursor.GetComponent<Renderer>().sharedMaterial = cursorMat;

            // 重心入力（実機は OSC、開発中はマウス左ドラッグ）
            var managerGo = new GameObject("BodyBalanceManager");
            var manager = managerGo.AddComponent<BodyBalanceManager>();

            var emulatorGo = new GameObject("MouseEmulator");
            var emulator = emulatorGo.AddComponent<BodyBalanceManagerMouseEmulator>();
            Bind(emulator, "_bodyBalanceManager", manager);

            // 砂キャンバスとコントローラ
            var gardenGo = new GameObject("SandGarden");
            var canvas = gardenGo.AddComponent<SandCanvas>();
            Bind(canvas, "_surface", plane.GetComponent<Renderer>());
            Bind(canvas, "_stampShader", stampShader);
            Bind(canvas, "_stampSetShader", stampSetShader);
            Bind(canvas, "_erodeShader", erodeShader);
            BindVector2(canvas, "_worldSize", surfaceSize);

            var controller = gardenGo.AddComponent<SandGardenController>();
            Bind(controller, "_bodyBalanceManager", manager);
            Bind(controller, "_canvas", canvas);
            Bind(controller, "_surfaceRenderer", plane.GetComponent<Renderer>());
            Bind(controller, "_rakeCursor", cursor.transform);

            // カメラリグ（スケート中の一人称 ⇔ 俯瞰の切り替え）
            var cameraRig = cam.gameObject.AddComponent<SandCameraRig>();
            Bind(cameraRig, "_camera", cam);
            Bind(cameraRig, "_followTarget", cursor.transform);

            // 進行役（セッション進行・在/不在・静止→石の波紋・アトラクト・音）
            var scrapeClip = GetOrCreateWav("SandScrape", BuildScrapeLoop());
            var chimeClip = GetOrCreateWav("SandChime", BuildChime());

            var scrapeSource = gardenGo.AddComponent<AudioSource>();
            scrapeSource.clip = scrapeClip;
            scrapeSource.loop = true;
            scrapeSource.playOnAwake = false;

            var chimeSource = gardenGo.AddComponent<AudioSource>();
            chimeSource.clip = chimeClip;
            chimeSource.playOnAwake = false;

            var director = gardenGo.AddComponent<SandGardenDirector>();
            Bind(director, "_bodyBalanceManager", manager);
            Bind(director, "_controller", controller);
            Bind(director, "_canvas", canvas);
            Bind(director, "_cameraRig", cameraRig);
            Bind(director, "_rakeCursor", cursor);
            Bind(director, "_scrapeSource", scrapeSource);
            Bind(director, "_chimeSource", chimeSource);

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log("[SandGarden] シーンを構築しました。再生してマウス左ドラッグ（実機ではボードに乗る）で砂紋を描けます。");
        }

        static void Bind(Object target, string propertyName, Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                Debug.LogError($"[SandGarden] プロパティが見つかりません: {target.GetType().Name}.{propertyName}");
                return;
            }
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void BindVector2(Object target, string propertyName, Vector2 value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                Debug.LogError($"[SandGarden] プロパティが見つかりません: {target.GetType().Name}.{propertyName}");
                return;
            }
            prop.vector2Value = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // XZ 平面のクアッド。UV の向きをワールド座標（+X=右, +Z=奥）に一致させる
        static Mesh GetOrCreateSurfaceMesh(float width, float depth)
        {
            Directory.CreateDirectory(MatDir);
            var path = $"{MatDir}/SandSurfaceMesh.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool isNew = mesh == null;
            if (isNew) mesh = new Mesh();

            mesh.name = "SandSurfaceMesh";
            mesh.Clear();

            float hw = width * 0.5f, hd = depth * 0.5f;
            mesh.vertices = new[]
            {
                new Vector3(-hw, 0f, -hd), // 0: 手前左 (UV 0,0)
                new Vector3( hw, 0f, -hd), // 1: 手前右 (UV 1,0)
                new Vector3(-hw, 0f,  hd), // 2: 奥左   (UV 0,1)
                new Vector3( hw, 0f,  hd), // 3: 奥右   (UV 1,1)
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();

            if (isNew) AssetDatabase.CreateAsset(mesh, path);
            else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        static Material GetOrCreateMaterial(string name, Shader shader)
        {
            Directory.CreateDirectory(MatDir);
            var path = $"{MatDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
            }
            return mat;
        }

        // ---- プロシージャル音源（16bit モノラル WAV）----

        const string AudioDir = "Assets/Audio";
        const int SampleRate = 44100;

        static AudioClip GetOrCreateWav(string name, float[] samples)
        {
            var path = $"{AudioDir}/{name}.wav";
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip != null) return clip;

            Directory.CreateDirectory(AudioDir);
            File.WriteAllBytes(path, EncodeWav(samples));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            return AssetDatabase.LoadAssetAtPath<AudioClip>(path);
        }

        // 砂を掃く音: ローパスをかけたノイズをシームレスループ化
        static float[] BuildScrapeLoop()
        {
            int n = (int)(SampleRate * 1.6f);
            var buf = new float[n];
            var rnd = new System.Random(7);
            float lp = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float white = (float)(rnd.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, white, 0.18f);
                lp2 = Mathf.Lerp(lp2, lp, 0.5f);
                buf[i] = lp2 * 0.5f;
            }

            // 末尾を先頭にクロスフェードして継ぎ目を消す
            int fade = SampleRate / 10;
            for (int i = 0; i < fade; i++)
            {
                float a = (float)i / fade;
                buf[i] = buf[i] * a + buf[n - fade + i] * (1f - a);
            }
            var looped = new float[n - fade];
            System.Array.Copy(buf, looped, looped.Length);
            return looped;
        }

        // 石が落ちたときのチャイム（A5 の和音が減衰する）
        static float[] BuildChime()
        {
            int n = (int)(SampleRate * 1.4f);
            var buf = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / SampleRate;
                float env = Mathf.Exp(-t * 3.5f);
                buf[i] = (Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.50f
                        + Mathf.Sin(2f * Mathf.PI * 1318.5f * t) * 0.25f
                        + Mathf.Sin(2f * Mathf.PI * 1760f * t) * 0.15f) * env * 0.5f;
            }
            return buf;
        }

        static byte[] EncodeWav(float[] samples)
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            int byteCount = samples.Length * 2;
            w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + byteCount);
            w.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            w.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((short)1);           // PCM
            w.Write((short)1);           // モノラル
            w.Write(SampleRate);
            w.Write(SampleRate * 2);     // バイトレート
            w.Write((short)2);           // ブロックアライン
            w.Write((short)16);          // ビット深度
            w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            w.Write(byteCount);
            foreach (var s in samples)
                w.Write((short)(Mathf.Clamp(s, -1f, 1f) * short.MaxValue));
            return ms.ToArray();
        }
    }
}
