using System;
using System.Collections.Generic;
using Stopwatch = System.Diagnostics.Stopwatch;

using UnityEngine;
using UnityEngine.InputSystem;

using AT.Block;
using AT.Camera.Core;
using AT.Gameplay.Input;

namespace AT.Player
{
    /// <summary>左クリックで選んだブロックの Pivot まで、接続グラフに沿ってプレイヤーを移動させます。</summary>
    [DisallowMultipleComponent]
    public sealed class PlayerClickMovement : MonoBehaviour
    {
        private readonly struct Waypoint
        {
            public Vector3 Position { get; }
            public WalkableSurface EnterSurface { get; }
            public float SpeedMultiplier { get; }
            public SurfacePassage Curve { get; }
            public CameraViewKey ArrivalView { get; }

            public Waypoint(Vector3 position, WalkableSurface enterSurface = null, float speedMultiplier = 1f)
            {
                Position = position;
                EnterSurface = enterSurface;
                SpeedMultiplier = speedMultiplier;
                Curve = null;
                ArrivalView = default;
            }

            public Waypoint(SurfacePassage curve, CameraViewKey arrivalView)
            {
                Position = default;
                EnterSurface = null;
                SpeedMultiplier = curve.SpeedMultiplier;
                Curve = curve;
                ArrivalView = arrivalView;
            }
        }

        [SerializeField] private BlockConnectionStage _stage;
        [SerializeField] private BlockAuthoring _startingBlock;
        [SerializeField, Min(0)] private int _startingSurfaceIndex;
        [SerializeField, Min(0.01f)] private float _moveSpeed = 2f;

        private readonly BlockPathfinder _pathfinder = new();
        private readonly List<BlockPathfinder.Step> _path = new();
        private readonly List<Waypoint> _waypoints = new();
        private GameplayInput _input;
        private ICameraRotationLock _rotationLock;
        private int _nextWaypoint;
        private int _routeGraphVersion;
        private float _curveProgress;
        private Quaternion _curveStartRotation;

        public SurfaceId? CurrentSurfaceId { get; private set; }
        public WalkableSurface CurrentSurface => _stage != null && CurrentSurfaceId.HasValue
            ? _stage.GetSurface(CurrentSurfaceId.Value) : null;
        public BlockAuthoring CurrentBlock => CurrentSurface?.Block;
        public Vector3Int UpDirection => CurrentSurface?.Normal ?? Vector3Int.up;
        public bool IsMoving => _rotationLock != null;
        public int RemainingWaypoints => IsMoving ? _waypoints.Count - _nextWaypoint : 0;
        public double LastSearchMilliseconds { get; private set; }
        public event Func<Vector2, bool> PointerPressed;
        public event Action MovementStarted;
        public event Action<bool> MovementFinished;

        private void Awake()
        {
            if (_stage == null || _startingBlock == null || _startingBlock.Pivot == null)
            {
                Debug.LogError("プレイヤーに BlockConnectionStage と開始ブロックを設定してください。", this);
                enabled = false;
                return;
            }

            _input = new GameplayInput();
            _input.Player.Move.performed += OnClick;
        }

        private void Start()
        {
            WalkableSurface surface = _stage.GetSurface(_startingBlock, _startingSurfaceIndex);
            if (surface == null || !surface.IsAvailable)
            {
                Debug.LogError("プレイヤーの開始ブロックに有効な歩行面を設定してください。", this);
                enabled = false;
                return;
            }

            CurrentSurfaceId = surface.Id;
            transform.position = surface.Anchor.position;
            transform.rotation = Quaternion.FromToRotation(transform.up, surface.Normal) * transform.rotation;
            _stage.SetPlayerUp(surface.Normal);
        }

        private void OnEnable()
        {
            _input?.Player.Enable();
        }

        private void OnDisable()
        {
            _input?.Player.Disable();
            FinishMovement();
        }

        private void OnDestroy()
        {
            if (_input != null)
            {
                _input.Player.Move.performed -= OnClick;
                _input.Dispose();
            }
        }

        private void Update()
        {
            if (!IsMoving)
            {
                return;
            }

            WalkableSurface surface = CurrentSurface;
            if (_stage == null || !_stage.TryGetView(out _, out _) || _stage.GraphVersion != _routeGraphVersion ||
                surface == null || !surface.IsAvailable)
            {
                FinishMovement();
                return;
            }

            float remainingTime = Time.deltaTime;
            while (_nextWaypoint < _waypoints.Count)
            {
                if (!TryAdvanceWaypoint(_waypoints[_nextWaypoint], ref remainingTime))
                {
                    return;
                }
                _nextWaypoint++;
            }

            FinishMovement(completed: true);
        }

        // 1フレームの残り時間で次の経由点まで進みます。到達したら続く点へ進めます。
        private bool TryAdvanceWaypoint(Waypoint waypoint, ref float remainingTime)
        {
            WalkableSurface arrival = waypoint.Curve?.To ?? waypoint.EnterSurface;
            if (arrival != null && !arrival.IsAvailable)
            {
                FinishMovement();
                return false;
            }

            if (waypoint.Curve != null)
            {
                return AdvanceCurve(waypoint, ref remainingTime);
            }

            if (waypoint.EnterSurface != null)
            {
                // 縁まで歩いた後、重なって見える相手の縁に足場を切り替えます。
                transform.position = waypoint.Position;
                CurrentSurfaceId = arrival.Id;
                _stage.SetPlayerUp(arrival.Normal);
                return true;
            }

            return WalkToPoint(waypoint, ref remainingTime);
        }

        private bool WalkToPoint(Waypoint waypoint, ref float remainingTime)
        {
            Vector3 offset = waypoint.Position - transform.position;
            float distance = offset.magnitude;
            float speed = Mathf.Max(0.01f, _moveSpeed * waypoint.SpeedMultiplier);
            float remainingDistance = speed * remainingTime;
            if (distance > 0f && remainingDistance > 0f)
            {
                Vector3 up = CurrentSurface.Normal;
                Vector3 heading = Vector3.ProjectOnPlane(offset, up);
                if (heading.sqrMagnitude > 0.000001f)
                {
                    transform.rotation = Quaternion.LookRotation(heading, up);
                }
            }

            if (distance > remainingDistance)
            {
                transform.position = Vector3.MoveTowards(transform.position, waypoint.Position, remainingDistance);
                return false;
            }

            transform.position = waypoint.Position;
            remainingTime = Mathf.Max(0f, remainingTime - distance / speed);
            return true;
        }

        /// <summary>クリックしたブロックに、現在の視点の接続から辿れる道があれば移動を開始します。</summary>
        public bool TryMoveTo(Vector2 screenPosition)
        {
            WalkableSurface start = CurrentSurface;
            if (!isActiveAndEnabled || IsMoving || start == null || !start.IsAvailable ||
                !_stage.TrySelectMovementTarget(screenPosition, out BlockAuthoring target, out WalkableSurface preferredSurface) ||
                _stage.ActiveGraph == null)
            {
                return false;
            }

            long searchStart = Stopwatch.GetTimestamp();
            bool found = _pathfinder.TryFind(_stage, start, target, preferredSurface, _path, out WalkableSurface destination);
            LastSearchMilliseconds = (Stopwatch.GetTimestamp() - searchStart) * 1000.0 / Stopwatch.Frequency;
            // 目的の面にすでに立っている場合、歩く処理やカメラのロックは不要です。
            if (!found || (start.Id.Equals(destination.Id) && transform.position == destination.Anchor.position))
            {
                return false;
            }

            _rotationLock = _stage.TryLockCameraRotation();
            if (_rotationLock == null)
            {
                return false;
            }

            BuildWaypoints(destination);
            _nextWaypoint = 0;
            _routeGraphVersion = _stage.GraphVersion;
            MovementStarted?.Invoke();
            return true;
        }

        // 経路探索で決まった面の順番を、プレイヤーの足元が実際に通る位置に変換します。
        private void BuildWaypoints(WalkableSurface destination)
        {
            _waypoints.Clear();
            if (_path.Count == 0)
            {
                _waypoints.Add(new Waypoint(destination.Anchor.position));
                return;
            }

            foreach (BlockPathfinder.Step step in _path)
            {
                if (step.Passage != null)
                {
                    AddPassageWaypoints(step.Passage, step.ArrivalView);
                }
                else
                {
                    AddCrossingWaypoints(step.Seam);
                }
            }
        }

        // 床 A から床 B へ渡るときは、A の縁 → B の縁 → B の立ち位置という順です。
        private void AddCrossingWaypoints(BlockConnectionGraph.Connection connection)
        {
            _waypoints.Add(new Waypoint(connection.First.Transform.position));
            _waypoints.Add(new Waypoint(connection.Second.Transform.position, connection.Second.Surface));
            _waypoints.Add(new Waypoint(connection.Second.Surface.Anchor.position));
        }

        // 同じブロック内では、曲面は円弧に沿って進み、階段は各段を順に通ります。
        private void AddPassageWaypoints(SurfacePassage passage, CameraViewKey arrivalView)
        {
            if (passage.IsCurve)
            {
                _waypoints.Add(new Waypoint(passage.From.Anchor.position));
                _waypoints.Add(new Waypoint(passage, arrivalView));
                return;
            }

            foreach (Vector3 point in passage.GetWaypoints())
            {
                _waypoints.Add(new Waypoint(point, speedMultiplier: passage.SpeedMultiplier));
            }

            _waypoints.Add(new Waypoint(passage.To.Anchor.position, speedMultiplier: passage.SpeedMultiplier));
            _waypoints.Add(new Waypoint(passage.To.Anchor.position, passage.To));
        }

        /// <summary>履歴の復元時に、確定済みの足元と歩行面をまとめて更新します。</summary>
        public bool RestorePose(SurfaceId? surfaceId, Vector3 position, Quaternion rotation)
        {
            if (IsMoving || !surfaceId.HasValue || _stage.GetSurface(surfaceId.Value) is not WalkableSurface surface || !surface.IsAvailable)
            {
                return false;
            }

            CurrentSurfaceId = surface.Id;
            transform.SetPositionAndRotation(position, rotation);
            _stage.SetPlayerUp(surface.Normal);
            return true;
        }

        private bool AdvanceCurve(Waypoint waypoint, ref float remainingTime)
        {
            SurfacePassage curve = waypoint.Curve;
            if (_curveProgress == 0f)
            {
                _curveStartRotation = transform.rotation;
            }

            float duration = curve.ArcLength / Mathf.Max(0.01f, _moveSpeed * waypoint.SpeedMultiplier);
            float consume = Mathf.Min(remainingTime, duration * (1f - _curveProgress));
            _curveProgress = Mathf.Clamp01(_curveProgress + consume / duration);
            remainingTime -= consume;
            curve.SampleCurve(_curveProgress, out Vector3 position, out Quaternion rotation);
            transform.SetPositionAndRotation(position, rotation);
            _rotationLock.Preview(waypoint.ArrivalView, _curveProgress);
            if (_curveProgress < 1f && duration * (1f - _curveProgress) > 0.000001f)
            {
                return false;
            }

            // 接続先の歩行面とカメラは出口で同時に確定し、そのまま次の移動へ進みます。
            transform.position = curve.To.Anchor.position;
            CurrentSurfaceId = curve.To.Id;
            _stage.SetPlayerUp(curve.To.Normal);
            _rotationLock.Commit(waypoint.ArrivalView);
            _curveProgress = 0f;
            return true;
        }

        private void OnClick(InputAction.CallbackContext context)
        {
            if (context.control.device is Pointer pointer)
            {
                Vector2 point = pointer.position.ReadValue();
                if (PointerPressed != null)
                {
                    foreach (Func<Vector2, bool> handler in PointerPressed.GetInvocationList())
                    {
                        if (handler(point))
                        {
                            return;
                        }
                    }
                }

                TryMoveTo(point);
            }
        }

        private void FinishMovement(bool completed = false)
        {
            bool wasMoving = IsMoving;
            if (_curveProgress > 0f)
            {
                if (CurrentSurface?.Anchor is Transform anchor && anchor != null)
                {
                    transform.SetPositionAndRotation(anchor.position, _curveStartRotation);
                }

                _curveProgress = 0f;
            }

            _rotationLock?.Dispose();
            _rotationLock = null;
            _waypoints.Clear();
            if (wasMoving)
            {
                MovementFinished?.Invoke(completed);
            }
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (!IsMoving)
            {
                return;
            }

            Vector3 previous = transform.position;
            for (int i = _nextWaypoint; i < _waypoints.Count; i++)
            {
                Waypoint waypoint = _waypoints[i];
                if (waypoint.Curve != null)
                {
                    Gizmos.color = new Color(1f, 0.5f, 0f);
                    float start = i == _nextWaypoint ? _curveProgress : 0f;
                    for (int sample = 1; sample <= 12; sample++)
                    {
                        waypoint.Curve.SampleCurve(Mathf.Lerp(start, 1f, sample / 12f), out Vector3 point, out _);
                        Gizmos.DrawLine(previous, point);
                        previous = point;
                    }
                }
                else
                {
                    Gizmos.color = Color.yellow;
                    Gizmos.DrawLine(previous, waypoint.Position);
                    previous = waypoint.Position;
                }
            }
        }
#endif
    }
}
