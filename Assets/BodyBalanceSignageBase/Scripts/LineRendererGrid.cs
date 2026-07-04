using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace BodyBalanceSignage
{
    /// <summary>
    /// LineRendererを用いて、空間上にグリッド平面を描画する。
    /// XY / XZ / YZ 平面を選択可能。
    /// </summary>
    [ExecuteAlways]
    public class LineRendererGrid : MonoBehaviour
    {
        public enum GridPlane
        {
            XZ,
            XY,
            YZ
        }

        [Header("Grid")]
        public GridPlane gridPlane = GridPlane.XZ;

        [Min(1)]
        public int gridCount = 20;

        [Min(0.01f)]
        public float cellSize = 1.0f;

        [Tooltip("グリッド平面の固定軸の位置。XZならY、XYならZ、YZならXの値になります。")]
        [FormerlySerializedAs("y")]
        public float planeOffset = 0.0f;

        [Header("Line")]
        [Min(0.001f)]
        public float lineWidth = 0.02f;

        public Color lineColor = new Color(1f, 1f, 1f, 0.35f);
        public Color centerLineColor = new Color(1f, 1f, 1f, 0.8f);

        [Header("Rendering")]
        public bool useWorldSpace = false;
        public bool castShadows = false;
        public bool receiveShadows = false;

        [Header("Auto Update")]
        public bool autoRebuild = true;

        private const string LineObjectPrefix = "GridLine_";

        private Material lineMaterial;
        private bool needsRebuild;

        private void OnEnable()
        {
            RequestRebuild();
        }

        private void OnValidate()
        {
            // OnValidate内では、削除・生成・SetParentを絶対にしない
            if (!autoRebuild) return;

            RequestRebuild();
        }

        private void Update()
        {
            if (!needsRebuild) return;

            needsRebuild = false;
            RebuildGridNow();
        }

        [ContextMenu("Rebuild Grid")]
        public void RebuildGrid()
        {
            RequestRebuild();
        }

        private void RequestRebuild()
        {
            needsRebuild = true;

#if UNITY_EDITOR
            if (!Application.isPlaying)
            {
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
            }
#endif
        }

        private void RebuildGridNow()
        {
            if (!isActiveAndEnabled) return;

            ClearGrid();
            CreateMaterial();

            float halfSize = gridCount * cellSize * 0.5f;

            int index = 0;

            for (int i = 0; i <= gridCount; i++)
            {
                float p = -halfSize + i * cellSize;

                bool isCenterLine = Mathf.Approximately(p, 0.0f);
                Color color = isCenterLine ? centerLineColor : lineColor;

                // 1方向目の線
                GetLinePoints(
                    -halfSize,
                    p,
                    halfSize,
                    p,
                    out Vector3 startA,
                    out Vector3 endA
                );

                CreateLine(index++, startA, endA, color);

                // 2方向目の線
                GetLinePoints(
                    p,
                    -halfSize,
                    p,
                    halfSize,
                    out Vector3 startB,
                    out Vector3 endB
                );

                CreateLine(index++, startB, endB, color);
            }
        }

        /// <summary>
        /// 選択された平面に応じて、2D座標を3D座標に変換する。
        /// </summary>
        private void GetLinePoints(
            float a0,
            float b0,
            float a1,
            float b1,
            out Vector3 start,
            out Vector3 end
        )
        {
            switch (gridPlane)
            {
                case GridPlane.XY:
                    // Zを固定し、X/Y平面に描く
                    start = new Vector3(a0, b0, planeOffset);
                    end = new Vector3(a1, b1, planeOffset);
                    break;

                case GridPlane.YZ:
                    // Xを固定し、Y/Z平面に描く
                    start = new Vector3(planeOffset, a0, b0);
                    end = new Vector3(planeOffset, a1, b1);
                    break;

                case GridPlane.XZ:
                default:
                    // Yを固定し、X/Z平面に描く
                    start = new Vector3(a0, planeOffset, b0);
                    end = new Vector3(a1, planeOffset, b1);
                    break;
            }
        }

        private void CreateLine(int index, Vector3 start, Vector3 end, Color color)
        {
            GameObject lineObject = new GameObject(LineObjectPrefix + index.ToString("000"));
            lineObject.transform.SetParent(transform, false);

            LineRenderer lr = lineObject.AddComponent<LineRenderer>();

            lr.useWorldSpace = useWorldSpace;
            lr.positionCount = 2;

            lr.SetPosition(0, start);
            lr.SetPosition(1, end);

            lr.startWidth = lineWidth;
            lr.endWidth = lineWidth;

            lr.startColor = color;
            lr.endColor = color;

            lr.material = lineMaterial;

            lr.numCapVertices = 0;
            lr.numCornerVertices = 0;

            lr.shadowCastingMode = castShadows
                ? ShadowCastingMode.On
                : ShadowCastingMode.Off;

            lr.receiveShadows = receiveShadows;

            lr.sortingOrder = 0;
        }

        private void CreateMaterial()
        {
            if (lineMaterial != null) return;

            Shader shader = Shader.Find("Sprites/Default");

            if (shader == null)
            {
                shader = Shader.Find("Unlit/Color");
            }

            lineMaterial = new Material(shader);
            lineMaterial.name = "LineRendererGridMaterial";
            lineMaterial.hideFlags = HideFlags.HideAndDontSave;

            if (lineMaterial.HasProperty("_Color"))
            {
                lineMaterial.SetColor("_Color", Color.white);
            }
        }

        private void ClearGrid()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);

                if (!child.name.StartsWith(LineObjectPrefix)) continue;

                if (Application.isPlaying)
                {
                    Destroy(child.gameObject);
                }
                else
                {
#if UNITY_EDITOR
                    DestroyImmediate(child.gameObject);
#else
                    Destroy(child.gameObject);
#endif
                }
            }
        }
    }
}