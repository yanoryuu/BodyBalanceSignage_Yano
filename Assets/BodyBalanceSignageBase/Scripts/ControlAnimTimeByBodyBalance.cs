using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace BodyBalanceSignage
{
    /// <summary>
    /// アニメーションの再生タイムラインを、身体の傾きで操作する
    /// </summary>
    public class ControlAnimTimeByBodyBalance : MonoBehaviour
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

        public Animator _animator;

        [SerializeField]
        BodyBalanceManager _bodyBalanceManager;

        public BodyBalanceAxis _bodyBalanceAxis = BodyBalanceAxis.LeftAndRight;

        public float PlayBackSpeed = 0.0f;

        float _motionTime = 0.0f;

        void Update()
        {
            if (_animator != null)
            {
                // 左右
                if (_bodyBalanceAxis == BodyBalanceAxis.LeftAndRight)
                {
                    _motionTime += PlayBackSpeed * _bodyBalanceManager.CenterOfGravity.x;
                }
                // 前後
                else
                {
                    _motionTime += PlayBackSpeed * _bodyBalanceManager.CenterOfGravity.y;
                }

                _motionTime = _motionTime % 1.0f;
                if (_motionTime < 0.0f)
                {
                    _motionTime = 1.0f - abs(_motionTime);
                }

                _animator.SetFloat("MotionTime", _motionTime);
                
            }
        }
    }
}