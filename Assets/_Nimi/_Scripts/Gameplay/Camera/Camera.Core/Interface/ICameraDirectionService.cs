using System;

using UnityEngine;

using UnityCamera = UnityEngine.Camera;

namespace AT.Camera.Core
{
    public interface ICameraDirectionService
    {
        UnityCamera MainCamera { get; }
        CameraDirection CurrentDirection { get; }
        CameraViewKey ViewKey { get; }
        bool IsRotating { get; }
        void SetOrbitAxis(Vector3Int playerUp);

        /// <summary>
        /// 回転開始時に目標の方角を通知します。
        /// </summary>
        event Action<CameraDirection> DirectionChangeStarted;

        /// <summary>
        /// 回転完了時に確定した方角を通知します。
        /// </summary>
        event Action<CameraDirection> DirectionChangeCompleted;

        /// <summary>
        /// 確定済みの方位を保持します。回転中や取得済みなら null を返します。
        /// holdTrackingPosition を指定した操作の間は、対象への位置追尾も一時停止します。
        /// 取得した側は、方位が不要になったら Dispose で解放します。
        /// </summary>
        ICameraRotationLock TryLockRotation(bool holdTrackingPosition = false);

        void RotateRight();
        void RotateLeft();
    }

    /// <summary>方位を占有する操作だけが、自動回転の表示と確定を行えます。</summary>
    public interface ICameraRotationLock : IDisposable
    {
        void Preview(CameraViewKey target, float progress);
        void Commit(CameraViewKey target);

        /// <summary>カーブでプレイヤーが傾く角度に合わせて、画面の上方向を更新します。</summary>
        void PreviewCurveView(Vector3 entryUp, Vector3 surfaceUp);

        /// <summary>通過後の画面の向きと、次の手動回転に使う床の上方向を確定します。</summary>
        void CommitCurveView(Vector3 floorUp);
    }
}
