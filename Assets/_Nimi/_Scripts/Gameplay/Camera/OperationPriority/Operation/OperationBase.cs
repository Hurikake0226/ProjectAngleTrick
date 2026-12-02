using System;

namespace AT.Camera.Operation
{
    public abstract class OperationBase : IManagedOperation
    {
        private string _key;
        private bool _isLocallyLocked;

        public string Key => _key;
        internal OperationState State { get; private set; }
        internal bool IsLockedByHierarchy { get; private set; }
        internal bool IsLocallyLocked => _isLocallyLocked;
        internal bool IsLocked => _isLocallyLocked || IsLockedByHierarchy;
        internal event Action<OperationState> StateChanged;
        private event Action<bool, string, OperationBase> LocalLockChanged;

        string IManagedOperation.Key { set => _key = value; }

        event Action<bool, string, OperationBase> IManagedOperation.LocalLockChanged
        {
            add { LocalLockChanged += value; }
            remove { LocalLockChanged -= value; }
        }

        void IManagedOperation.SetHierarchyLock(bool isLockedByHierarchy)
        {
            OperationState previousState = State;
            IsLockedByHierarchy = isLockedByHierarchy;
            UpdateState();
            if (previousState != State)
            {
                StateChanged?.Invoke(State);
            }
        }

        internal void Lock()
        {
            _isLocallyLocked = true;
            UpdateState();
            StateChanged?.Invoke(State);
            LocalLockChanged?.Invoke(true, _key, this);
        }

        internal void Unlock()
        {
            _isLocallyLocked = false;
            UpdateState();
            StateChanged?.Invoke(State);
            LocalLockChanged?.Invoke(false, _key, this);
        }

        private void UpdateState()
        {
            State = (_isLocallyLocked, IsLockedByHierarchy) switch
            {
                (true, true) => OperationState.LocalAndHierarchyLock,
                (true, false) => OperationState.LocalLock,
                (false, true) => OperationState.HierarchyLock,
                _ => OperationState.None
            };
        }
    }
}
