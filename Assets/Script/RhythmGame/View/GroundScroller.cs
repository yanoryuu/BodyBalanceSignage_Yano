using UnityEngine;

namespace BodyBalanceSignage.RhythmGame
{
    // 地面テクスチャを UV スクロールさせてノーツが奥から飛んでくる演出を作る。
    // ノーツの見かけ速度 = spawnDepth / approachSeconds (例: 10 / 2 = 5 unit/s)。
    // scrollSpeed はこの速度に合わせて調整する（テクスチャの Tiling によって変わる）。
    [RequireComponent(typeof(Renderer))]
    public sealed class GroundScroller : MonoBehaviour
    {
        [Tooltip("1秒あたりの UV スクロール量。ノーツの接近速度と合わせて調整する")]
        [SerializeField] float _scrollSpeed = 0.5f;

        Material _mat;
        float _elapsed;

        void Awake()
        {
            // sharedMaterial を汚さないようにインスタンスを取得
            _mat = GetComponent<Renderer>().material;
        }

        void Update()
        {
            _elapsed += Time.deltaTime;
            // Y方向（= ワールドZ方向へ流す）にスクロール
            _mat.mainTextureOffset = new Vector2(0f, _elapsed * _scrollSpeed);
        }

        void OnDestroy()
        {
            // 生成したインスタンスを破棄
            if (_mat != null) Destroy(_mat);
        }
    }
}
