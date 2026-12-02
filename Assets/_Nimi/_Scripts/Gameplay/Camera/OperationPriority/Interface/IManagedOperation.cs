using System;

namespace AT.Camera.Operation
{
    internal interface IManagedOperation
    {
        string Key { set; }
        event Action<bool, string, OperationBase> LocalLockChanged;

        void SetHierarchyLock(bool isLockedByHierarchy);
    }
}
