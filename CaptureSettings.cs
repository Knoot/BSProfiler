using System;
using System.IO;
using System.Collections.Generic;

namespace BSProfiler
{
    internal enum CaptureMode { Disabled, Passive, Memory, Full, Targeted }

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

            if (string.Equals(value, "Targeted", StringComparison.OrdinalIgnoreCase)) return CaptureMode.Targeted;

            // Invalid explicit settings never fall back to Full.
            throw new InvalidDataException("mode.txt must contain Disabled, Passive, Memory, Targeted or Full.");
        }

        public static HashSet<string> LoadTargetedAssemblies(string directory)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in File.ReadAllLines(Path.Combine(directory, "callback-assemblies.txt")))
            {
                string name = line.Trim();
                if (name.Length != 0 && !name.StartsWith("#", StringComparison.Ordinal)) names.Add(name);
            }
            if (names.Count == 0)
                throw new InvalidDataException("Targeted requires a nonempty callback-assemblies.txt (assembly simple names, one per line).");
            return names;
        }

        private static CaptureMode Legacy(string directory, out string source)
        {
            bool full = File.Exists(Path.Combine(directory, "full-callbacks.enabled"));
            source = full ? "legacy full-callbacks.enabled" : "default";
            return full ? CaptureMode.Full : CaptureMode.Passive;
        }
    }
}
