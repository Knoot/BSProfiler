using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEngine.XR;

namespace BSProfiler
{
    // Opt-in, main-thread input observation. Never consumes or simulates input.
    internal sealed class ManualStutterMarker
    {
        private readonly XRNode _hand;
        private readonly InputFeatureUsage<bool> _button;
        private readonly int _windowMs;
        private readonly string _binding;
        private InputDevice _device;
        private double _nextLookupMs;
        private enum InputState { Unknown, OutsideGameCore, DisplayNotRunning, DeviceUnavailable, FeatureUnavailable, Ready, Failed }
        private InputState _state;
        private bool _armed;
        private bool _pressed;
        private double _firstMs = -1;
        private int _firstFrame;
        private bool _failed;

        private ManualStutterMarker(XRNode hand, InputFeatureUsage<bool> button, int windowMs, string binding)
        {
            _hand = hand;
            _button = button;
            _windowMs = windowMs;
            _binding = binding;
        }

        public static ManualStutterMarker? Load(string directory, out string status)
        {
            try
            {
                string path = Path.Combine(directory, "manual-stutter-marker.txt");
                status = "disabled (no manual-stutter-marker.txt)";
                if (!File.Exists(path)) return null;
                string[] parts = File.ReadAllText(path).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || parts.Length > 3)
                    throw new FormatException("expected: left|right button [window_ms]");
                XRNode hand;
                switch (parts[0].ToLowerInvariant())
                {
                    case "left": hand = XRNode.LeftHand; break;
                    case "right": hand = XRNode.RightHand; break;
                    default: throw new FormatException("expected left or right hand");
                }
                InputFeatureUsage<bool> button;
                switch (parts[1].ToLowerInvariant())
                {
                    case "primarybutton": button = CommonUsages.primaryButton; break;
                    case "secondarybutton": button = CommonUsages.secondaryButton; break;
                    case "primary2daxisclick": button = CommonUsages.primary2DAxisClick; break;
                    case "secondary2daxisclick": button = CommonUsages.secondary2DAxisClick; break;
                    default: throw new FormatException("unsupported button; use primaryButton, secondaryButton, primary2DAxisClick or secondary2DAxisClick");
                }
                int windowMs = 450;
                if (parts.Length == 3 && (!int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out windowMs) || windowMs < 150 || windowMs > 1000))
                    throw new FormatException("window_ms must be an integer from 150 to 1000");
                string binding = hand + "/" + button.name;
                status = binding + "; window_ms=" + windowMs.ToString(CultureInfo.InvariantCulture);
                return new ManualStutterMarker(hand, button, windowMs, binding);
            }
            catch (Exception ex)
            {
                status = "disabled (configuration error: " + ex.Message + ")";
                Plugin.Log?.Warn("BSProfiler manual stutter input: " + status);
                return null;
            }
        }

        public void Reset()
        {
            _armed = false;
            _pressed = false;
            _firstMs = -1;
        }

        private void ReportState(CaptureWriter writer, double nowMs, InputState state)
        {
            if (_state == state) return;
            _state = state;
            writer.Event(nowMs, "manual-stutter-input", _binding + "; state=" + state +
                "; available=" + (state == InputState.Ready));
        }

        public void Tick(CaptureWriter writer, long startTicks, int frame, string scene, bool displayRunning)
        {
            if (_failed) return;
            double nowMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
            // Desktop mirror focus is not VR input focus. Never use Application.isFocused here.
            if (scene != "GameCore" || !displayRunning)
            {
                Reset();
                ReportState(writer, nowMs, scene != "GameCore" ? InputState.OutsideGameCore : InputState.DisplayNotRunning);
                return;
            }
            try
            {
                if (!_device.isValid && nowMs >= _nextLookupMs)
                {
                    Reset();
                    _nextLookupMs = nowMs + 1000;
                    _device = InputDevices.GetDeviceAtXRNode(_hand);
                }
                bool down = false;
                bool deviceValid = _device.isValid;
                bool available = deviceValid && _device.TryGetFeatureValue(_button, out down);
                // Time of the sampled state, not the physical button event.
                nowMs = (Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
                ReportState(writer, nowMs, available ? InputState.Ready :
                    deviceValid ? InputState.FeatureUnavailable : InputState.DeviceUnavailable);
                if (!available)
                {
                    Reset();
                    return;
                }
                if (_firstMs >= 0 && nowMs - _firstMs > _windowMs) _firstMs = -1;
                if (!down)
                {
                    _armed = true;
                    _pressed = false;
                    return;
                }
                if (!_armed || _pressed) return;
                _pressed = true;
                if (_firstMs < 0)
                {
                    _firstMs = nowMs;
                    _firstFrame = frame;
                    return;
                }
                double firstMs = _firstMs;
                _firstMs = -1;
                writer.Event(nowMs, "manual-stutter-marker", "source=xr-double-click; binding=" + _binding +
                    "; scene=" + scene + "; first_elapsed_ms=" + CaptureWriter.Number(firstMs) +
                    "; first_frame=" + _firstFrame + "; second_frame=" + frame +
                    "; click_interval_ms=" + CaptureWriter.Number(nowMs - firstMs));
            }
            catch (Exception ex)
            {
                _failed = true;
                Reset();
                ReportState(writer, nowMs, InputState.Failed);
                writer.Event(nowMs, "manual-stutter-input", _binding + "; disabled after input error: " + ex.GetType().Name);
            }
        }
    }
}
