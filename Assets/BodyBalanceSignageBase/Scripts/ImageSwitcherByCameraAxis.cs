using UnityEngine;

namespace BodyBalanceSignage
{
    /// <summary>
    /// カメラの位置（X or Y or Z）によって、表示する連番画像のインデックスを切り替える
    /// </summary>
    public class ImageSwitcherByCameraAxis : MonoBehaviour
    {
        /// <summary>
        /// カメラの軸
        /// </summary>
        public enum CameraAxis
        {
            X,
            Y,
            Z
        }

        public enum OutOfRangeMode
        {
            /// <summary>
            /// 範囲外では、最初または最後の画像を表示し続ける
            /// </summary>
            Clamp,

            /// <summary>
            /// 範囲外では画像を表示しない
            /// </summary>
            Hide,

            /// <summary>
            /// 範囲外ではインデックスをループさせる
            /// </summary>
            Loop
        }

        /// <summary>
        /// 基準となるカメラの参照
        /// </summary>
        [Header("Reference Camera")]
        [SerializeField] private Camera targetCamera;
        /// <summary>
        /// 基準となるカメラの移動軸
        /// </summary>
        [Header("Camera Axis")]
        [SerializeField] private CameraAxis cameraAxis = CameraAxis.Z;
        /// <summary>
        /// 描画する画像を割り当てるレンダラーの参照
        /// </summary>
        [Header("Target Renderer")]
        [SerializeField] private Renderer targetRenderer;
        /// <summary>
        /// 連番画像のリスト
        /// </summary>
        [Header("Textures")]
        [SerializeField] private Texture2D[] textureArray;
        /// <summary>
        /// 変化を開始する位置
        /// </summary>
        [Header("Camera Axis Range")]
        [SerializeField] private float cameraValueAtFirst = -10f;
        /// <summary>
        /// 変化を終了する位置
        /// </summary>
        [SerializeField] private float cameraValueAtLast = 10f;
        /// <summary>
        /// 範囲外にあるときの挙動
        /// </summary>
        [Header("Out Of Range Mode")]
        [SerializeField] private OutOfRangeMode outOfRangeMode = OutOfRangeMode.Clamp;
        /// <summary>
        /// マテリアルの差し替えるテクスチャの変数名
        /// </summary>
        [Header("Material Property")]
        [SerializeField] private string texturePropertyName = "_BaseMap";
        /// <summary>
        /// デバッグの為にコンソールにログを出力するかどうか
        /// </summary>
        [Header("Debug")]
        [SerializeField] private bool showDebugLog = false;

        /// <summary>
        /// マテリアルプロパティブロック
        /// </summary>
        private MaterialPropertyBlock mpb;
        /// <summary>
        /// 連番画像のインデックス
        /// </summary>
        private int currentIndex = -1;
        /// <summary>
        /// 連番画像のインデックス
        /// </summary>
        public int CurrentIndex => currentIndex;

        private void Reset()
        {
            targetCamera = Camera.main;
            targetRenderer = GetComponent<Renderer>();
        }

        private void Awake()
        {
            if (targetRenderer == null)
            {
                targetRenderer = GetComponent<Renderer>();
            }

            mpb = new MaterialPropertyBlock();
        }

        private void Update()
        {
            if (targetCamera == null)
            {
                return;
            }

            if (targetRenderer == null)
            {
                return;
            }

            if (textureArray == null || textureArray.Length == 0)
            {
                SetVisible(false);
                return;
            }

            float range = cameraValueAtLast - cameraValueAtFirst;

            if (Mathf.Approximately(range, 0f))
            {
                SetVisible(true);
                ApplyTexture(0);
                return;
            }

            float cameraValue = GetCameraAxisValue();
            float rawT = (cameraValue - cameraValueAtFirst) / range;

            bool isOutOfRange = rawT < 0f || rawT > 1f;

            switch (outOfRangeMode)
            {
                case OutOfRangeMode.Clamp:
                    SetVisible(true);
                    ApplyTexture(NormalizedToIndex(Mathf.Clamp01(rawT)));
                    break;

                case OutOfRangeMode.Hide:
                    if (isOutOfRange)
                    {
                        SetVisible(false);
                    }
                    else
                    {
                        SetVisible(true);
                        ApplyTexture(NormalizedToIndex(rawT));
                    }
                    break;

                case OutOfRangeMode.Loop:
                    SetVisible(true);
                    ApplyTexture(LoopToIndex(rawT));
                    break;
            }
        }

        private void OnDestroy()
        {
            if (mpb != null)
            {
                mpb.Clear();
                mpb = null;
            }
        }

        private float GetCameraAxisValue()
        {
            Vector3 cameraPosition = targetCamera.transform.position;

            switch (cameraAxis)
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

        private int NormalizedToIndex(float t)
        {
            int length = textureArray.Length;

            int index = Mathf.FloorToInt(t * length);

            // t == 1.0 の時に index == length になるのを防ぐ
            index = Mathf.Clamp(index, 0, length - 1);

            return index;
        }

        private int LoopToIndex(float rawT)
        {
            int length = textureArray.Length;

            int rawIndex = Mathf.FloorToInt(rawT * length);

            return PositiveMod(rawIndex, length);
        }

        private void ApplyTexture(int index)
        {
            if (textureArray == null || textureArray.Length == 0)
            {
                return;
            }

            if (targetRenderer == null)
            {
                return;
            }

            index = Mathf.Clamp(index, 0, textureArray.Length - 1);

            if (currentIndex == index)
            {
                return;
            }

            currentIndex = index;

            if (mpb == null)
            {
                mpb = new MaterialPropertyBlock();
            }

            targetRenderer.GetPropertyBlock(mpb);
            mpb.SetTexture(texturePropertyName, textureArray[index]);
            targetRenderer.SetPropertyBlock(mpb);

            if (showDebugLog)
            {
                Debug.Log($"SlidePhotoIndexByCameraAxis : index = {currentIndex}");
            }
        }

        private void SetVisible(bool visible)
        {
            if (targetRenderer == null)
            {
                return;
            }

            if (targetRenderer.enabled != visible)
            {
                targetRenderer.enabled = visible;
            }
        }

        private int PositiveMod(int value, int length)
        {
            return ((value % length) + length) % length;
        }
    }
}