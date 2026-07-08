using UnityEngine;

namespace BodyBalanceSignage.SandGarden
{
    // 対称モード。Cross4 は画面中心の十字で 4 等分し、鏡映で複製する（曼荼羅風の幾何学模様になる）
    public enum SandSymmetry
    {
        None,
        Cross4,
    }

    // 砂面のハイトマップを保持し、熊手ブラシのスタンプと風化（平滑化）を行う
    public sealed class SandCanvas : MonoBehaviour
    {
        [SerializeField] Renderer _surface;
        [SerializeField] Shader _stampShader;
        [SerializeField] Shader _stampSetShader;
        [SerializeField] Shader _erodeShader;
        [SerializeField, Tooltip("ハイトマップの長辺の解像度")] int _resolution = 1024;
        [SerializeField, Tooltip("砂面のワールドサイズ（ビルダーが設定）。ブラシの等方性維持に使う")]
        Vector2 _worldSize = new Vector2(10f, 17f);

        [Header("熊手ブラシ")]
        [SerializeField, Tooltip("櫛歯の本数")] int _rakeTeeth = 5;

        [Header("対称")]
        [SerializeField, Tooltip("Cross4: 中心の十字で4等分し鏡映複製（幾何学模様モード）")]
        SandSymmetry _symmetry = SandSymmetry.Cross4;

        [Header("風化")]
        [SerializeField, Tooltip("1秒あたりの平滑化率。線を柔らかくなじませる")]
        float _windSmoothing = 0.5f;
        [SerializeField, Tooltip("1秒あたりの平坦化率。0 なら砂紋は消えない")]
        float _windDecay = 0f;

        [Header("高さの範囲")]
        [SerializeField, Tooltip("彫れる深さの下限。狭いと重ね彫り（石など）が頭打ちになって見えなくなる")]
        float _minHeight = -4f;
        [SerializeField, Tooltip("土手の高さの上限")]
        float _maxHeight = 2f;

        [Header("補正")]
        [SerializeField, Tooltip("カーソルと描画位置が上下逆になるときにオン")]
        bool _flipStampY;

        RenderTexture _height, _temp;
        Material _stampMat, _stampSetMat, _erodeMat, _surfaceMat;
        Texture2D _rakeBrush, _ringBrush;

        static readonly int HeightTexId = Shader.PropertyToID("_HeightTex");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int StrengthId = Shader.PropertyToID("_Strength");
        static readonly int SmoothId = Shader.PropertyToID("_Smooth");
        static readonly int DecayId = Shader.PropertyToID("_Decay");
        static readonly int MinHeightId = Shader.PropertyToID("_MinHeight");
        static readonly int MaxHeightId = Shader.PropertyToID("_MaxHeight");
        static readonly int DepthId = Shader.PropertyToID("_Depth");
        static readonly int RimId = Shader.PropertyToID("_Rim");

        void Awake()
        {
            _height = CreateRt();
            _temp = CreateRt();
            Clear();

            // 古いシーンで参照が未設定でも動くようにフォールバック
            if (_stampSetShader == null) _stampSetShader = Shader.Find("SandGarden/StampSet");

            _stampMat = new Material(_stampShader);
            _stampSetMat = new Material(_stampSetShader);
            _erodeMat = new Material(_erodeShader);
            _rakeBrush = BuildRakeBrush(_rakeTeeth);
            _ringBrush = BuildRingBrush();

            _surfaceMat = _surface.material; // インスタンス化して RT を割り当てる
            _surfaceMat.SetTexture(HeightTexId, _height);
        }

        public Vector2 WorldSize => _worldSize;

        public SandSymmetry Symmetry
        {
            get => _symmetry;
            set => _symmetry = value;
        }

        // 砂面のアスペクトに合わせた RT（テクセルがワールドで正方形になる）
        RenderTexture CreateRt()
        {
            float aspect = _worldSize.x / Mathf.Max(_worldSize.y, 1e-4f);
            int rx = aspect >= 1f ? _resolution : Mathf.Max(64, Mathf.RoundToInt(_resolution * aspect));
            int ry = aspect >= 1f ? Mathf.Max(64, Mathf.RoundToInt(_resolution / aspect)) : _resolution;
            return new RenderTexture(rx, ry, 0, RenderTextureFormat.RHalf)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
        }

        void OnDestroy()
        {
            if (_height != null) _height.Release();
            if (_temp != null) _temp.Release();
            Destroy(_stampMat);
            Destroy(_stampSetMat);
            Destroy(_erodeMat);
            Destroy(_rakeBrush);
            Destroy(_ringBrush);
        }

        // 風化の強さを外部（Director）から切り替える
        public void SetWind(float smoothing, float decay)
        {
            _windSmoothing = smoothing;
            _windDecay = decay;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            _erodeMat.SetFloat(SmoothId, 1f - Mathf.Exp(-_windSmoothing * dt));
            _erodeMat.SetFloat(DecayId, 1f - Mathf.Exp(-_windDecay * dt));
            _erodeMat.SetFloat(MinHeightId, _minHeight);
            _erodeMat.SetFloat(MaxHeightId, _maxHeight);
            Graphics.Blit(_height, _temp, _erodeMat);
            (_height, _temp) = (_temp, _height);
            _surfaceMat.SetTexture(HeightTexId, _height);
        }

        [ContextMenu("砂をならす")]
        public void Clear()
        {
            var prev = RenderTexture.active;
            RenderTexture.active = _height;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = _temp;
            GL.Clear(false, true, Color.clear);
            RenderTexture.active = prev;
        }

        // uv 位置に、dirWorld 方向（ワールド単位ベクトル）へ進む熊手をスタンプする
        // width / length / 以降のサイズはすべてワールド単位（縦長の面でも筆致が歪まない）
        public void StampRake(Vector2 uv, Vector2 dirWorld, float width, float length, float depth)
        {
            if (dirWorld.sqrMagnitude < 1e-8f) return;
            Stamp(_rakeBrush, uv, dirWorld.normalized, width, length, depth);
        }

        // 円形の凹み（石を落とした跡など）。radius はワールド単位。
        // 加算ではなく「目標の高さへの置き換え」なので、彫り込まれた場所でも絶対的な深さが出る
        public void StampDot(Vector2 uv, float radius, float depth)
        {
            _stampSetMat.SetFloat(DepthId, depth);
            _stampSetMat.SetFloat(RimId, depth * 0.2f);
            StampWith(_stampSetMat, uv, Vector2.up, radius * 2f, radius * 2f);
        }

        // 同心円の波紋 1 本（広がる波紋は Director が時間差で半径を変えて呼ぶ）。radius はワールド単位
        public void StampRing(Vector2 uv, float radius, float depth)
            => Stamp(_ringBrush, uv, Vector2.up, radius * 2f, radius * 2f, depth);

        void Stamp(Texture2D brush, Vector2 uv, Vector2 dirWorld, float width, float length, float strength)
        {
            _stampMat.SetTexture(MainTexId, brush);
            _stampMat.SetFloat(StrengthId, strength);
            StampWith(_stampMat, uv, dirWorld, width, length);
        }

        void StampWith(Material mat, Vector2 uv, Vector2 dirWorld, float width, float length)
        {
            var prev = RenderTexture.active;
            RenderTexture.active = _height;

            mat.SetPass(0);

            GL.PushMatrix();
            GL.LoadOrtho();
            GL.Begin(GL.QUADS);

            EmitQuad(uv, dirWorld, width, length);
            if (_symmetry == SandSymmetry.Cross4)
            {
                // 中心の十字で鏡映（左右・上下・点対称）
                EmitQuad(new Vector2(1f - uv.x, uv.y), new Vector2(-dirWorld.x, dirWorld.y), width, length);
                EmitQuad(new Vector2(uv.x, 1f - uv.y), new Vector2(dirWorld.x, -dirWorld.y), width, length);
                EmitQuad(new Vector2(1f - uv.x, 1f - uv.y), -dirWorld, width, length);
            }

            GL.End();
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        void EmitQuad(Vector2 uv, Vector2 dirWorld, float width, float length)
        {
            if (_flipStampY)
            {
                uv.y = 1f - uv.y;
                dirWorld.y = -dirWorld.y;
            }

            // ワールド単位で矩形を組み、UV へ変換する（面のアスペクトに依存しない）
            Vector2 t = dirWorld * (length * 0.5f);                             // 進行方向
            Vector2 s = new Vector2(-dirWorld.y, dirWorld.x) * (width * 0.5f);  // 櫛歯の並び方向
            Vector2 tu = new Vector2(t.x / _worldSize.x, t.y / _worldSize.y);
            Vector2 su = new Vector2(s.x / _worldSize.x, s.y / _worldSize.y);

            Vert(uv - tu - su, 0f, 0f);
            Vert(uv + tu - su, 0f, 1f);
            Vert(uv + tu + su, 1f, 1f);
            Vert(uv - tu + su, 1f, 0f);
        }

        static void Vert(Vector2 p, float u, float v)
        {
            GL.TexCoord2(u, v);
            GL.Vertex3(p.x, p.y, 0f);
        }

        // 櫛歯ブラシ: U 方向に「溝（負）と土手（正）」が交互に並ぶ断面
        static Texture2D BuildRakeBrush(int teeth)
        {
            const int w = 128, h = 16;
            var tex = NewBrushTex(w, h);
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float env = Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) / 0.15f); // 両端をフェード
                float profile = -Mathf.Cos(u * teeth * 2f * Mathf.PI);              // 負=溝 正=土手
                for (int y = 0; y < h; y++)
                {
                    float v = (y + 0.5f) / h;
                    float envV = Mathf.SmoothStep(0f, 1f, Mathf.Min(v, 1f - v) / 0.25f);
                    tex.SetPixel(x, y, new Color(profile * env * envV, 0f, 0f, 1f));
                }
            }
            tex.Apply();
            return tex;
        }

        // 溝の内外に土手が立つリング状ブラシ（水紋のような砂紋用）
        static Texture2D BuildRingBrush()
        {
            const int size = 64;
            var tex = NewBrushTex(size, size);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size - 0.5f;
                    float dy = (y + 0.5f) / size - 0.5f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy) * 2f; // 0=中心 1=縁

                    // 溝を細く・土手を高くして、半径が大きくなっても陰影が残るようにする
                    float groove = Mathf.Exp(-Mathf.Pow((r - 0.72f) / 0.055f, 2f));
                    float bankIn = Mathf.Exp(-Mathf.Pow((r - 0.60f) / 0.055f, 2f)) * 0.5f;
                    float bankOut = Mathf.Exp(-Mathf.Pow((r - 0.84f) / 0.055f, 2f)) * 0.5f;
                    float fade = 1f - Mathf.SmoothStep(0.92f, 1f, r);
                    tex.SetPixel(x, y, new Color((-groove + bankIn + bankOut) * fade, 0f, 0f, 1f));
                }
            }
            tex.Apply();
            return tex;
        }

        static Texture2D NewBrushTex(int w, int h) =>
            new Texture2D(w, h, TextureFormat.RFloat, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
    }
}
