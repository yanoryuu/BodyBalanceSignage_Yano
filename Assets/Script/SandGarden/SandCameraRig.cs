using UnityEngine;

namespace BodyBalanceSignage.SandGarden
{
    // カメラ演出。スケート中は熊手を追う一人称視点、結果表示・アトラクトでは真上からの俯瞰。
    // ビューの切り替えは補間で滑らかに繋ぐ（結果表示への引きの絵がそのまま「おひろめ」演出になる）
    public sealed class SandCameraRig : MonoBehaviour
    {
        public enum View { Overhead, FirstPerson }

        [SerializeField] Camera _camera;
        [SerializeField] Transform _followTarget;

        [Header("一人称（スケート中）")]
        [SerializeField, Tooltip("目の高さ")] float _eyeHeight = 1.5f;
        [SerializeField, Tooltip("熊手からの後退距離")] float _backDistance = 2.4f;
        [SerializeField, Tooltip("注視点の前方距離")] float _lookAhead = 2.6f;

        [Header("俯瞰（結果表示 / アトラクト）")]
        [SerializeField, Tooltip("画面の縦に収めるワールド幅（9:16 画面なら横はこの 9/16 になる）")]
        float _overheadViewHeight = 16f;

        [Header("共通")]
        [SerializeField] float _fieldOfView = 60f;
        [SerializeField, Tooltip("カメラ位置の追従速さ")] float _moveLerp = 3f;
        [SerializeField, Tooltip("視線方向の追従速さ")] float _turnLerp = 4f;

        View _view = View.Overhead;
        Vector3 _dir = Vector3.forward;

        public void SetView(View view) => _view = view;

        void Start()
        {
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return;

            _camera.orthographic = false;
            _camera.fieldOfView = _fieldOfView;
            ApplyPose(OverheadPosition(), OverheadRotation(), 1f, 1f); // 初期は俯瞰にスナップ
        }

        void LateUpdate()
        {
            if (_camera == null) return;

            Vector3 pos;
            Quaternion rot;
            if (_view == View.FirstPerson && _followTarget != null)
            {
                // 熊手の向き（＝進行方向）を滑らかに追いかける
                var fwd = _followTarget.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude > 1e-4f)
                    _dir = Vector3.Slerp(_dir, fwd.normalized, 1f - Mathf.Exp(-_turnLerp * Time.deltaTime));

                var anchor = _followTarget.position;
                pos = anchor - _dir * _backDistance + Vector3.up * _eyeHeight;
                var aim = anchor + _dir * _lookAhead;
                rot = Quaternion.LookRotation(aim - pos, Vector3.up);
            }
            else
            {
                pos = OverheadPosition();
                rot = OverheadRotation();
            }

            ApplyPose(pos, rot,
                1f - Mathf.Exp(-_moveLerp * Time.deltaTime),
                1f - Mathf.Exp(-_turnLerp * Time.deltaTime));
        }

        void ApplyPose(Vector3 pos, Quaternion rot, float posK, float rotK)
        {
            var t = _camera.transform;
            t.position = Vector3.Lerp(t.position, pos, posK);
            t.rotation = Quaternion.Slerp(t.rotation, rot, rotK);
        }

        // 透視投影で縦 _overheadViewHeight を収める高さ
        Vector3 OverheadPosition()
        {
            float h = _overheadViewHeight * 0.5f / Mathf.Tan(_fieldOfView * 0.5f * Mathf.Deg2Rad);
            return new Vector3(0f, h, 0f);
        }

        static Quaternion OverheadRotation() => Quaternion.Euler(90f, 0f, 0f);
    }
}
