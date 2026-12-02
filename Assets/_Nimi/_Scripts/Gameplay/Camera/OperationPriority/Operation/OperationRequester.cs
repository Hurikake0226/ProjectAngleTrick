namespace AT.Camera.Operation
{
    public class OperationRequester<TOperation> : OperationReader<TOperation> where TOperation : OperationBase
    {
        private OperationHandle<TOperation> _operationHandle;

        public bool IsOperationHandleAvailable => _operationHandle == null;
        public bool CanAcquireOperationHandle => IsOperationHandleAvailable && !IsLocked;

        public OperationRequester(TOperation operation) : base(operation)
        {
        }

        public bool TryGetOperationHandle(out OperationHandle<TOperation> handle)
        {
            if (!CanAcquireOperationHandle)
            {
                handle = null;
                return false;
            }

            _operationHandle = new OperationHandle<TOperation>(Operation, OnHandleReleased);
            handle = _operationHandle;
            return true;
        }

        private void OnHandleReleased()
        {
            _operationHandle = null;
        }
    }
}
