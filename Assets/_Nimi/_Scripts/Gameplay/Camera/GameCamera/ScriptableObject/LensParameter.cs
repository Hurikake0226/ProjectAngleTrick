using UnityEngine;
using UnityEngine.Scripting.APIUpdating;
using UnityEngine.Serialization;

using Alchemy.Inspector;

namespace AT.Camera
{
    [MovedFrom(true, sourceNamespace: "", sourceAssembly: "Assembly-CSharp")]
    [CreateAssetMenu(fileName = "LensSetting", menuName = "Scriptable Objects/LensSetting")]
    public class LensParameter : ScriptableObject
    {
        [SerializeField, ReadOnly]
        [FormerlySerializedAs("zoomCurve")]
        private AnimationCurve _zoomCurve;

        [SerializeField, Min(1), Tooltip("ズームの最大段階"), OnValueChanged(nameof(RebuildZoomCurve))]
        [FormerlySerializedAs("maxZoomStep")]
        private int _maxZoomStep = 10;

        [SerializeField, Tooltip("ズーム時の最小サイズ"), BoxGroup("Lens Size"), OnValueChanged(nameof(RebuildZoomCurve))]
        [FormerlySerializedAs("minLens")]
        private float _minLens = 4f;

        [SerializeField, Tooltip("ズーム時の最大サイズ"), BoxGroup("Lens Size"), OnValueChanged(nameof(RebuildZoomCurve))]
        [FormerlySerializedAs("maxLens")]
        private float _maxLens = 12f;

        [SerializeField, Tooltip("初期レンズサイズ"), BoxGroup("Default Lens"), OnValueChanged(nameof(RebuildZoomCurve))]
        [FormerlySerializedAs("defaultLens")]
        private float _defaultLens = 7f;

        [SerializeField, Min(0), Tooltip("ズームの初期段階"), BoxGroup("Default Lens"), OnValueChanged(nameof(RebuildZoomCurve))]
        [FormerlySerializedAs("defaultLensStep")]
        private int _defaultLensStep = 5;

        public float MinLens => _minLens;
        public float DefaultLens => _defaultLens;
        public float MaxLens => _maxLens;
        public int MaxZoomStep => Mathf.Max(1, _maxZoomStep);
        public int DefaultLensStep => Mathf.Clamp(_defaultLensStep, 0, MaxZoomStep);
        public AnimationCurve ZoomCurve => _zoomCurve;

        public float GetLensSize(int zoomStep)
        {
            float normalizedStep = (float)zoomStep / MaxZoomStep;
            return _zoomCurve != null && _zoomCurve.length > 0
                ? _zoomCurve.Evaluate(normalizedStep)
                : Mathf.Lerp(_minLens, _maxLens, normalizedStep);
        }

        private void RebuildZoomCurve()
        {
            float defaultTime = (float)DefaultLensStep / MaxZoomStep;
            _zoomCurve = new AnimationCurve();
            _zoomCurve.AddKey(0f, defaultTime == 0f ? _defaultLens : _minLens);
            _zoomCurve.AddKey(1f, defaultTime == 1f ? _defaultLens : _maxLens);

            if (defaultTime > 0f && defaultTime < 1f)
            {
                _zoomCurve.AddKey(defaultTime, _defaultLens);
            }
        }
    }
}
