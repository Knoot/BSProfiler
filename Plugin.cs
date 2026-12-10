using System.IO;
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

        [Init]
        public void Init(IPA.Logging.Logger logger) => Log = logger;

        [OnStart]
        public void Start()
        {
            try
            {
                string root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
                Mode = CaptureSettings.Load(Path.Combine(root, "UserData", "BSProfiler"), out string source);
                ModeSource = source;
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
