using System;

namespace AT.Camera.Operation
{
    public class OperationReader<TOperation> : IDisposable where TOperation : OperationBase
    {
        internal TOperation Operation { get; }
        public OperationState State => Operation.State;
        public bool IsLocked => Operation.IsLocked;
        public bool IsLocallyLocked => Operation.IsLocallyLocked;
        public bool IsLockedByHierarchy => Operation.IsLockedByHierarchy;
        public event Action<OperationState> StateChanged;

        public OperationReader(TOperation operation)
        {
            Operation = operation;
            Operation.StateChanged += OnStateChanged;
        }

        void IDisposable.Dispose()
        {
            Operation.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged(OperationState state)
        {
            StateChanged?.Invoke(state);
        }
    }
}
