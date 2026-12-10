using System;
using System.Reflection;

namespace BSProfiler
{
    // Runtime allocation capability probe; independent of Harmony instrumentation.
    internal static class AllocationDiagnostics
    {
        private static string _allocationCounterStatus = "Not initialized";
        private static readonly Func<long>? AllocationCounter = CreateAllocationCounter();

        public static bool AllocationCounterAvailable => AllocationCounter != null;
        public static string AllocationCounterStatus => _allocationCounterStatus;
        public static long AllocatedBytes() => AllocationCounter == null ? -1 : AllocationCounter();

        private static Func<long>? CreateAllocationCounter()
        {
            try
            {
                MethodInfo? method = typeof(GC).GetMethod("GetAllocatedBytesForCurrentThread", Type.EmptyTypes);
                if (method == null)
                {
                    _allocationCounterStatus = "API absent";
                    return null;
                }
                var counter = (Func<long>)Delegate.CreateDelegate(typeof(Func<long>), method);
                long before = counter();
                byte[] probe = new byte[4096];
                long after = counter();
                GC.KeepAlive(probe);
                if (after - before < probe.Length)
                {
                    _allocationCounterStatus = "API did not count a 4096-byte startup allocation; readings unavailable";
                    return null;
                }
                _allocationCounterStatus = "Startup allocation observed";
                return counter;
            }
            catch (Exception ex)
            {
                _allocationCounterStatus = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }
    }
}
