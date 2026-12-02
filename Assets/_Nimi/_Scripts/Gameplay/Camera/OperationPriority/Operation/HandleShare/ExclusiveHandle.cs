#if UNITY_EDITOR
using UnityEngine;
#endif

namespace AT.Camera.Operation
{
    public class ExclusiveHandle<TOperation, TRequester>
        where TOperation : OperationBase
        where TRequester : OperationRequester<TOperation>
    {
        private readonly ShareOperationRequester<TOperation, TRequester> _requester;

        public bool CanLock { get; protected set; } = true;
        public bool CanUnlock { get; protected set; } = true;

        internal ExclusiveHandle(ShareOperationRequester<TOperation, TRequester> requester)
        {
            _requester = requester;
        }

        public bool LockOperation()
        {
            if (!CanLock)
            {
    #if UNITY_EDITOR
                Debug.LogError("この操作ハンドルはロック済みか解放済みです。");
    #endif
                return false;
            }

            CanLock = false;
            return _requester.LockExclusiveOperation();
        }

        public bool UnlockOperation()
        {
            if (!CanUnlock)
            {
    #if UNITY_EDITOR
                Debug.LogError("解放済みの操作ハンドルは使用できません。");
    #endif
                return false;
            }

            CanLock = false;
            CanUnlock = false;
            return _requester.UnlockExclusiveOperation();
        }
    }
}
