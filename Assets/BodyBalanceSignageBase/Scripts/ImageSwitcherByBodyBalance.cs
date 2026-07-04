using UnityEngine;

namespace BodyBalanceSignage
{
    /// <summary>
    /// 身体の傾き（左右）で、によって、表示する連番画像のインデックスを切り替える
    /// </summary>
    public class ImageSwitcherByBodyBalance : MonoBehaviour
    {
        /// <summary>
        /// 操作に用いる身体の傾きの方向
        /// </summary>
        public enum BodyBalanceAxis
        {
            /// <summary>
            /// 前後
            /// </summary>
            FrontAndRear,
            /// <summary>
            /// 左右
            /// </summary>
            LeftAndRight,
        }

        [SerializeField]
        PhotoManager _photoManager;

        [SerializeField]
        BodyBalanceManager _bodyBalanceManager;

        public BodyBalanceAxis _bodyBalanceAxis = BodyBalanceAxis.LeftAndRight;

        public float SlideSpeed = 1.0f;

        float _indexValue = 0.0f;

        void Update()
        {
            if (_photoManager != null && _bodyBalanceManager != null)
            {
                // 左右
                if (_bodyBalanceAxis == BodyBalanceAxis.LeftAndRight)
                {
                    _indexValue += Time.deltaTime * SlideSpeed * _bodyBalanceManager.CenterOfGravity.x;
                }
                // 前後
                else
                {
                    _indexValue += Time.deltaTime * SlideSpeed * _bodyBalanceManager.CenterOfGravity.y;
                }
            }
            _photoManager.IndexValue = _indexValue;
        }
    }
}