using TMPro;
using UnityEngine;

namespace BodyBalanceSignage
{
    /// <summary>
    /// カメラの位置（X, Y, Z）によって、マテリアルのカラー、また、テキストのカラーを変更する
    /// </summary>
    [ExecuteAlways]
    public class ColorByCameraAxis : MonoBehaviour
    {
        public enum CameraAxis
        {
            X,
            Y,
            Z
        }

        [Header("Reference Camera")]
        [SerializeField] private Camera targetCamera;

        [Header("Camera Axis")]
        [SerializeField] private CameraAxis cameraAxis = CameraAxis.Z;

        [Header("Camera Axis Range")]
        [SerializeField] private float cameraValueAtColorA = -10f;
        [SerializeField] private float cameraValueAtColorB = 10f;

        [Header("Color Range")]
        [SerializeField] private Color colorA = Color.white;
        [SerializeField] private Color colorB = new Color(1f, 1f, 1f, 0f);

        [Header("Targets")]
        [SerializeField] private bool controlTextMeshPro = true;
        [SerializeField] private TMP_Text targetText;

        [SerializeField] private bool controlRenderers = false;
        [SerializeField] private Renderer[] targetRenderers;

        [Header("Material Property Names")]
        [SerializeField] private string urpColorPropertyName = "_BaseColor";
        [SerializeField] private string standardColorPropertyName = "_Color";

        [Header("Options")]
        [SerializeField] private bool clamp01 = true;

        private MaterialPropertyBlock propertyBlock;

        private void Reset()
        {
            targetCamera = Camera.main;
            targetText = GetComponent<TMP_Text>();
            targetRenderers = GetComponentsInChildren<Renderer>();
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
            if (propertyBlock == null)
            {
                propertyBlock = new MaterialPropertyBlock();
            }
        }

        private void Update()
        {
            if (targetCamera == null)
            {
                return;
            }

            float cameraValue = GetCameraAxisValue();

            float t = GetNormalizedValue(cameraValue);

            Color currentColor;

            if (clamp01)
            {
                currentColor = Color.Lerp(colorA, colorB, t);
            }
            else
            {
                currentColor = Color.LerpUnclamped(colorA, colorB, t);
            }

            if (controlTextMeshPro)
            {
                ApplyTextColor(currentColor);
            }

            if (controlRenderers)
            {
                ApplyRendererColor(currentColor);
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

        private float GetNormalizedValue(float cameraValue)
        {
            if (clamp01)
            {
                return Mathf.InverseLerp(
                    cameraValueAtColorA,
                    cameraValueAtColorB,
                    cameraValue
                );
            }

            float range = cameraValueAtColorB - cameraValueAtColorA;

            if (Mathf.Approximately(range, 0f))
            {
                return 0f;
            }

            return (cameraValue - cameraValueAtColorA) / range;
        }

        private void ApplyTextColor(Color color)
        {
            if (targetText == null)
            {
                return;
            }

            targetText.color = color;
        }

        private void ApplyRendererColor(Color color)
        {
            if (targetRenderers == null)
            {
                return;
            }

            foreach (Renderer renderer in targetRenderers)
            {
                if (renderer == null)
                {
                    continue;
                }

                Material sharedMaterial = renderer.sharedMaterial;

                if (sharedMaterial == null)
                {
                    continue;
                }

                if (propertyBlock == null)
                {
                    propertyBlock = new MaterialPropertyBlock();
                }

                renderer.GetPropertyBlock(propertyBlock);

                bool hasColorProperty = false;

                if (sharedMaterial.HasProperty(urpColorPropertyName))
                {
                    propertyBlock.SetColor(urpColorPropertyName, color);
                    hasColorProperty = true;
                }

                if (sharedMaterial.HasProperty(standardColorPropertyName))
                {
                    propertyBlock.SetColor(standardColorPropertyName, color);
                    hasColorProperty = true;
                }

                if (hasColorProperty)
                {
                    renderer.SetPropertyBlock(propertyBlock);
                }
            }
        }

        private void OnDestroy()
        {
            if (propertyBlock != null)
            {
                propertyBlock.Clear();
                propertyBlock = null;
            }
        }
    }
}