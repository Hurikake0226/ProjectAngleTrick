using UnityEngine;

namespace AT.Camera
{
    [CreateAssetMenu(fileName = "CameraPanParameter", menuName = "Scriptable Objects/Camera/Camera Pan Parameter")]
    public sealed class CameraPanParameter : ScriptableObject
    {
        [SerializeField, Min(0f)]
        [Tooltip("基準位置から画面の左右それぞれに移動できる距離（Unity ワールド単位）")]
        private float _maxHorizontalOffset = 8f;

        [SerializeField, Min(0f)]
        [Tooltip("基準位置から画面の上下それぞれに移動できる距離（Unity ワールド単位）")]
        private float _maxVerticalOffset = 6f;

        internal Vector2 ClampOffset(Vector2 offset)
        {
            float horizontalLimit = Mathf.Max(0f, _maxHorizontalOffset);
            float verticalLimit = Mathf.Max(0f, _maxVerticalOffset);
            return new Vector2(
                Mathf.Clamp(offset.x, -horizontalLimit, horizontalLimit),
                Mathf.Clamp(offset.y, -verticalLimit, verticalLimit));
        }
    }
}
