using System.Collections.Generic;

namespace AT.Camera.Operation
{
    public class OperationManager
    {
        private readonly Dictionary<string, List<OperationBase>> _operationsByKey;

        public OperationManager(Dictionary<string, List<OperationBase>> operationsByKey)
        {
            _operationsByKey = operationsByKey;

            foreach (KeyValuePair<string, List<OperationBase>> entry in _operationsByKey)
            {
                foreach (IManagedOperation operation in entry.Value)
                {
                    operation.Key = entry.Key;
                    operation.LocalLockChanged += OnLocalLockChanged;
                }
            }
        }

        private void OnLocalLockChanged(bool isLocallyLocked, string key, OperationBase changedOperation)
        {
            List<OperationBase> operations = _operationsByKey[key];
            bool isBeforeChangedOperation = true;
            bool isLockedByHierarchy = true;

            foreach (OperationBase operation in operations)
            {
                if (isBeforeChangedOperation)
                {
                    if (operation != changedOperation)
                    {
                        continue;
                    }

                    isBeforeChangedOperation = false;
                    if (isLocallyLocked)
                    {
                        continue;
                    }
                }

                if (!isLocallyLocked && isLockedByHierarchy)
                {
                    if (operation.IsLockedByHierarchy)
                    {
                        continue;
                    }

                    isLockedByHierarchy = false;
                }

                ((IManagedOperation)operation).SetHierarchyLock(isLocallyLocked);
            }
        }
    }
}
