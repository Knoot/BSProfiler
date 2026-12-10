using System.IO;
using System.Collections.Generic;
using IPA;
using UnityEngine;

namespace BSProfiler
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public sealed class Plugin
    {
        internal static IPA.Logging.Logger? Log { get; private set; }
        private GameObject? _owner;
        internal static CaptureMode Mode { get; private set; } = CaptureMode.Passive;
        internal static string ModeSource { get; private set; } = "default";
        internal static HashSet<string>? TargetedAssemblies { get; private set; }
        internal static bool TargetedMemory { get; private set; }
        internal static bool TargetedRetention { get; private set; }

        [Init]
        public void Init(IPA.Logging.Logger logger) => Log = logger;

        [OnStart]
        public void Start()
        {
            try
            {
                string root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
                string directory = Path.Combine(root, "UserData", "BSProfiler");
                Mode = CaptureSettings.Load(directory, out string source);
                ModeSource = source;
                if (Mode == CaptureMode.Targeted)
                {
                    TargetedAssemblies = CaptureSettings.LoadTargetedAssemblies(directory);
                    TargetedMemory = File.Exists(Path.Combine(directory, "targeted-memory.enabled"));
                    TargetedRetention = File.Exists(Path.Combine(directory, "targeted-retention.enabled"));
                }
            }
            catch (System.Exception ex)
            {
                Log?.Error("BSProfiler configuration error; capture disabled: " + ex.Message);
                Mode = CaptureMode.Disabled;
                return;
            }
            Log?.Info("BSProfiler mode: " + Mode + " (" + ModeSource + ")");
            if (Mode == CaptureMode.Disabled) return;

            _owner = new GameObject("BSProfiler");
            Object.DontDestroyOnLoad(_owner);
            _owner.AddComponent<ProfilerBehaviour>();
        }

        [OnExit]
        public void Stop()
        {
            if (_owner != null)
            {
                _owner.GetComponent<ProfilerBehaviour>()?.StopCapture(true);
                Object.Destroy(_owner);
                _owner = null;
            }
        }
    }
}
