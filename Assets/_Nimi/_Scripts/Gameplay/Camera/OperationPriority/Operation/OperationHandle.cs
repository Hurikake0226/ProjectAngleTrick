using System;

namespace AT.Camera.Operation
{
    #if UNITY_EDITOR
    using UnityEngine;
    #endif

    public class OperationHandle<TOperation> : IDisposable where TOperation : OperationBase
    {
        protected readonly TOperation _operation;
        private readonly Action _onReleased;

        public bool CanLock { get; protected set; } = true;
        public bool CanUnlock { get; protected set; } = true;

        internal OperationHandle(TOperation operation, Action onReleased)
        {
            _operation = operation;
            _onReleased = onReleased;
        }

        public virtual bool LockOperation()
        {
            if (!CanLock && !CanUnlock)
            {
    #if UNITY_EDITOR
                Debug.LogError("解放済みの操作ハンドルは使用できません。");
    #endif
                return false;
            }

            if (_operation.IsLocallyLocked)
            {
                return false;
            }

            CanLock = false;
            _operation.Lock();
            return true;
        }

        public virtual bool UnlockOperation()
        {
            if (!CanUnlock)
            {
    #if UNITY_EDITOR
                Debug.LogError("解放済みの操作ハンドルは使用できません。");
    #endif
                return false;
            }

            Release();
            return true;
        }

        public void Dispose()
        {
            if (CanUnlock)
            {
                Release();
            }
        }

        private void Release()
        {
            CanLock = false;
            CanUnlock = false;
            _operation.Unlock();
            _onReleased?.Invoke();
        }
    }
}
