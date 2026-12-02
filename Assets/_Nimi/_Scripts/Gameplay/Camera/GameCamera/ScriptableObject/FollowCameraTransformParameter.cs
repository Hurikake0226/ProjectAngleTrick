using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.Serialization;

namespace AT.Camera
{
    [MovedFrom(true, sourceNamespace: "", sourceAssembly: "Assembly-CSharp")]
    [CreateAssetMenu(fileName = "FollowCameraTransformParameter", menuName = "Scriptable Objects/Camera/FollowCameraTransformParameter")]
    public class FollowCameraTransformParameter : ScriptableObject
    {
        [SerializeField]
        [FormerlySerializedAs("relativePosition")]
        private Vector3 _relativePosition = new Vector3(55f, 55f, 55f);

        // atan(1/√2) を度に直した俯角です。グリッドを斜め45度から見たとき、描画が整数の論理投影と揃います。
        [SerializeField]
        [FormerlySerializedAs("eulerX")]
        private float _pitchDegrees = 35.26439f;

        [SerializeField, Min(0f)]
        [FormerlySerializedAs("rotateDuration")]
        private float _rotateDurationSeconds = 1f;

        public Vector3 RelativePosition => _relativePosition;
        public float PitchDegrees => _pitchDegrees;
        public float RotateDurationSeconds => _rotateDurationSeconds;
    }
}
