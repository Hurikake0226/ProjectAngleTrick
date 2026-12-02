namespace AT.Camera.Operation
{
    public class ShareOperationRequester<TOperation, TRequester>
        where TOperation : OperationBase
        where TRequester : OperationRequester<TOperation>
    {
        private OperationHandle<TOperation> _operationHandle;
        private ExclusiveHandle<TOperation, TRequester> _exclusiveHandle;
        private ShareHandle<TOperation, TRequester> _shareHandle;

        public TRequester Requester { get; }
        public bool IsInExclusiveUse { get; protected set; }
        public bool IsInSharedUse { get; protected set; }
        public bool CanExecuteExclusively => !Requester.IsLockedByHierarchy;
        public bool CanExecuteInSharedMode => !Requester.IsLockedByHierarchy && !IsInExclusiveUse;

        public ShareOperationRequester(TRequester requester)
        {
            Requester = requester;
        }

        public bool TryGetExclusiveOperationHandle(out ExclusiveHandle<TOperation, TRequester> exclusiveHandle)
        {
            if (!CanExecuteExclusively || _exclusiveHandle != null ||
                (_operationHandle == null && !Requester.TryGetOperationHandle(out _operationHandle)))
            {
                exclusiveHandle = null;
                return false;
            }

            _exclusiveHandle = new ExclusiveHandle<TOperation, TRequester>(this);
            exclusiveHandle = _exclusiveHandle;
            return true;
        }

        public bool TryGetShareOperationHandle(out ShareHandle<TOperation, TRequester> shareHandle)
        {
            if (_shareHandle != null || _exclusiveHandle != null ||
                (_operationHandle == null && !Requester.TryGetOperationHandle(out _operationHandle)))
            {
                shareHandle = null;
                return false;
            }

            _shareHandle = new ShareHandle<TOperation, TRequester>(this);
            shareHandle = _shareHandle;
            return true;
        }

        internal bool LockExclusiveOperation()
        {
            if (_exclusiveHandle == null || IsInExclusiveUse)
            {
                return false;
            }

            IsInExclusiveUse = true;
            UpdateOperationLock();
            return true;
        }

        internal bool UnlockExclusiveOperation()
        {
            IsInExclusiveUse = false;
            _exclusiveHandle = null;
            UpdateOperationLock();
            return true;
        }

        internal bool LockSharedOperation()
        {
            if ((_shareHandle != null && IsInSharedUse) || IsInExclusiveUse)
            {
                return false;
            }

            IsInSharedUse = true;
            UpdateOperationLock();
            return true;
        }

        internal bool UnlockSharedOperation()
        {
            IsInSharedUse = false;
            _shareHandle = null;
            UpdateOperationLock();
            return true;
        }

        private void UpdateOperationLock()
        {
            if (_operationHandle == null)
            {
                return;
            }

            if (_exclusiveHandle == null && _shareHandle == null)
            {
                _operationHandle.Dispose();
                _operationHandle = null;
            }
            else if (Requester.State == OperationState.None)
            {
                _operationHandle.LockOperation();
            }
        }
    }
}
