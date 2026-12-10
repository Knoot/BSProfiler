using System;
using System.IO;

namespace BSProfiler
{
    internal enum CaptureMode { Disabled, Passive, Memory, Full }

    internal static class CaptureSettings
    {
        // Read once before creating the persistent Unity object. No live mode changes.
        public static CaptureMode Load(string directory, out string source)
        {
            string value;
            try { value = File.ReadAllText(Path.Combine(directory, "mode.txt")).Trim(); }
            catch (FileNotFoundException) { return Legacy(directory, out source); }
            catch (DirectoryNotFoundException) { return Legacy(directory, out source); }

            source = "mode.txt";
            if (string.Equals(value, "Disabled", StringComparison.OrdinalIgnoreCase)) return CaptureMode.Disabled;
            if (string.Equals(value, "Passive", StringComparison.OrdinalIgnoreCase)) return CaptureMode.Passive;
            if (string.Equals(value, "Memory", StringComparison.OrdinalIgnoreCase)) return CaptureMode.Memory;
            if (string.Equals(value, "Full", StringComparison.OrdinalIgnoreCase)) return CaptureMode.Full;

            // Targeted is not implemented yet. Invalid explicit settings never fall back to Full.
            throw new InvalidDataException("mode.txt must contain Disabled, Passive, Memory or Full. Targeted is not implemented.");
        }

        private static CaptureMode Legacy(string directory, out string source)
        {
            bool full = File.Exists(Path.Combine(directory, "full-callbacks.enabled"));
            source = full ? "legacy full-callbacks.enabled" : "default";
            return full ? CaptureMode.Full : CaptureMode.Passive;
        }
    }
}
