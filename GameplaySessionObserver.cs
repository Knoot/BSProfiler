using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BSProfiler
{
    // Observe game-owned lifecycle events without Harmony, input simulation or
    // retaining beatmap data. Only StandardLevel transitions are supported.
    internal sealed class GameplaySessionObserver : IDisposable
    {
        private const BindingFlags PublicInstance = BindingFlags.Public | BindingFlags.Instance;
        private static readonly string[] ModifierNames = {
            "energyType", "noFailOn0Energy", "instaFail", "failOnSaberClash", "enabledObstacleType",
            "fastNotes", "strictAngles", "disappearingArrows", "ghostNotes", "noBombs", "songSpeed",
            "noArrows", "proMode", "zenMode", "smallCubes", "songSpeedMul"
        };
        private readonly CaptureWriter _writer;
        private readonly long _startTicks;
        private readonly Type _managerType, _transitionType, _resultType;
        private readonly EventInfo _early, _finished;
        private readonly Delegate _onEarly, _onFinished;
        private Object? _manager;
        private object? _transition;
        private int _attempt, _lookupCount;
        private double _nextLookupMs;
        private bool _disposed, _failed;
        public string Status { get; private set; } = "waiting for MainMenu";

        private GameplaySessionObserver(CaptureWriter writer, long startTicks, Assembly flow, Assembly main, Assembly gameplay)
        {
            _writer = writer;
            _startTicks = startTicks;
            _managerType = flow.GetType("GameScenesManager", true)!;
            _transitionType = main.GetType("StandardLevelScenesTransitionSetupDataSO", true)!;
            _resultType = gameplay.GetType("LevelCompletionResults", true)!;
            _early = Event(_managerType, "installEarlyBindingsEvent");
            _finished = Event(_transitionType, "didFinishEvent");
            var earlyArgs = _early.EventHandlerType!.GetGenericArguments();
            if (earlyArgs.Length != 2 || _early.EventHandlerType != typeof(Action<,>).MakeGenericType(earlyArgs) ||
                !earlyArgs[0].IsAssignableFrom(_transitionType) ||
                earlyArgs[1].FullName != "Zenject.DiContainer")
                throw new InvalidOperationException("Unexpected installEarlyBindingsEvent signature");
            if (_finished.EventHandlerType != typeof(Action<,>).MakeGenericType(_transitionType, _resultType))
                throw new InvalidOperationException("Unexpected didFinishEvent signature");
            _onEarly = Delegate.CreateDelegate(_early.EventHandlerType!, this,
                GetType().GetMethod(nameof(OnEarly), BindingFlags.NonPublic | BindingFlags.Instance)!);
            _onFinished = Delegate.CreateDelegate(_finished.EventHandlerType!, this,
                GetType().GetMethod(nameof(OnFinished), BindingFlags.NonPublic | BindingFlags.Instance)!);
        }

        public static GameplaySessionObserver? Create(CaptureWriter writer, long startTicks)
        {
            try
            {
                Assembly flow = Loaded("BGLib.AppFlow"), main = Loaded("Main"), gameplay = Loaded("GameplayCore");
                Assembly models = Loaded("DataModels");
                bool v1408 = Mvid(flow, "4f6fb029-28f6-4678-a799-a574c7d0ce84") &&
                    Mvid(main, "3ace1df4-b4db-4a17-8cbb-e245b3cb2bd5") &&
                    Mvid(gameplay, "dca50899-aeee-42f7-8a74-f979aab91b2c") &&
                    Mvid(models, "cc87092e-551a-4a63-8da0-701ba7a2d080");
                bool v1441 = Mvid(flow, "03eeeeb2-b56b-4336-b941-20fdad3611f3") &&
                    Mvid(main, "e87bc217-74e4-4b9c-ac2f-7be831f50823") &&
                    Mvid(gameplay, "25fd3808-cf66-403c-b7f2-26ad55270864") &&
                    Mvid(models, "d60bab9d-5ff1-4804-9425-fc466aaa2c8b");
                if (!v1408 && !v1441) throw new NotSupportedException("Unverified gameplay assembly MVIDs");
                return new GameplaySessionObserver(writer, startTicks, flow, main, gameplay);
            }
            catch (Exception ex)
            {
                writer.Event((Stopwatch.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency,
                    "gameplay-observer-unavailable", ex.GetType().Name + ": " + ex.Message);
                return null;
            }
        }

        private static Assembly Loaded(string name)
        {
            Assembly? match = null;
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                if (a.GetName().Name == name)
                {
                    if (match != null) throw new InvalidOperationException("Ambiguous assembly: " + name);
                    match = a;
                }
            return match ?? throw new InvalidOperationException("Assembly not loaded: " + name);
        }
        private static bool Mvid(Assembly a, string id) => a.ManifestModule.ModuleVersionId == new Guid(id);
        private static EventInfo Event(Type type, string name) => type.GetEvent(name, PublicInstance)
            ?? throw new MissingMemberException(type.Name, name);
        private static object? Prop(object obj, string name) => (obj.GetType().GetProperty(name, PublicInstance)
            ?? throw new MissingMemberException(obj.GetType().Name, name)).GetValue(obj);
        private static object? Field(object obj, string name) => (obj.GetType().GetField(name, PublicInstance)
            ?? throw new MissingFieldException(obj.GetType().Name, name)).GetValue(obj);

        public void Tick(double elapsedMs, string scene)
        {
            if (_disposed || _failed || _manager != null || scene != "MainMenu" || elapsedMs < _nextLookupMs) return;
            _nextLookupMs = elapsedMs + 1000;
            try
            {
                // Bounded startup discovery; never search scene objects during gameplay.
                if (++_lookupCount > 30) throw new InvalidOperationException("GameScenesManager not found in MainMenu");
                Object[] managers = Object.FindObjectsOfType(_managerType);
                if (managers.Length == 0) return;
                if (managers.Length != 1) throw new InvalidOperationException("Ambiguous GameScenesManager");
                if (!ReferenceEquals(_manager, null)) _early.RemoveEventHandler(_manager, _onEarly);
                _manager = managers[0];
                _early.AddEventHandler(_manager, _onEarly);
                _lookupCount = 0;
                Status = "attached (standard transition observer)";
                _writer.Event(Now(), "gameplay-observer-attached", Status);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void OnEarly(object setup, object container)
        {
            if (_disposed || _failed || !_transitionType.IsInstanceOfType(setup)) return;
            double observed = Now();
            try
            {
                if (_transition != null)
                {
                    // An unmatched result must remain unknown, even if the next key is identical.
                    Emit("gameplay-attempt-incomplete", observed, NewDetail().Add("reason", "next-standard-binding-before-result"));
                    DetachResult();
                }
                ++_attempt;
                var detail = NewDetail();
                object key = Prop(setup, "beatmapKey") ?? throw new InvalidOperationException("Missing beatmapKey");
                object level = Prop(setup, "beatmapLevel") ?? throw new InvalidOperationException("Missing beatmapLevel");
                object characteristic = Field(key, "beatmapCharacteristic") ?? throw new InvalidOperationException("Missing characteristic");
                string? levelId = Field(key, "levelId") as string;
                detail.Add("levelId", levelId).Add("characteristic", Prop(characteristic, "serializedName"))
                    .Add("difficulty", Field(key, "difficulty")).Add("songName", Field(level, "songName"))
                    .Add("songSubName", Field(level, "songSubName")).Add("songAuthorName", Field(level, "songAuthorName"))
                    .Add("songDuration", Field(level, "songDuration")).Add("gameMode", Prop(setup, "gameMode"));
                // Preserve exact IDs; extract a hash only for a plain, valid custom_level_ SHA-1.
                if (levelId != null && levelId.StartsWith("custom_level_", StringComparison.OrdinalIgnoreCase) &&
                    levelId.Length == 53 && IsHex(levelId.Substring(13))) detail.Add("hash", levelId.Substring(13));
                else detail.Add("hash", null);
                var mappers = Field(level, "allMappers") as string[];
                detail.Add("allMappers", mappers == null ? null : string.Join(" | ", mappers));
                object? modifiers = Prop(setup, "gameplayModifiers");
                detail.Add("modifiersPresent", modifiers != null);
                foreach (string name in ModifierNames) detail.Add("modifier." + name, modifiers == null ? null : Prop(modifiers, name));
                object? practice = Prop(setup, "practiceSettings");
                detail.Add("practice", practice != null);
                foreach (string name in new[] { "startSongTime", "songSpeedMul", "startInAdvanceAndClearNotes" })
                    detail.Add("practice." + name, practice == null ? null : Prop(practice, name));
                detail.Add("usingOverrideEnvironment", Prop(setup, "usingOverrideEnvironment"));
                detail.Add("usingOverrideColorScheme", Prop(setup, "usingOverrideColorScheme"));
                // Asset name is a label, not a stable environment identifier.
                detail.Add("targetEnvironmentAsset", (Prop(setup, "targetEnvironmentInfo") as Object)?.name);
                detail.Add("originalEnvironmentAsset", (Prop(setup, "originalEnvironmentInfo") as Object)?.name);
                _transition = setup;
                _finished.AddEventHandler(setup, _onFinished);
                Emit("gameplay-attempt-binding", observed, detail);
            }
            catch (Exception ex) { Fail(ex); }
        }

        private void OnFinished(object setup, object results)
        {
            if (_disposed || _failed || !ReferenceEquals(setup, _transition)) return;
            double observed = Now();
            try
            {
                if (!_resultType.IsInstanceOfType(results)) throw new InvalidOperationException("Missing level completion results");
                var detail = NewDetail().Add("endState", Field(results, "levelEndStateType"))
                    .Add("endAction", Field(results, "levelEndAction")).Add("endSongTime", Field(results, "endSongTime"))
                    .Add("invalidated", Field(results, "invalidated"));
                Emit("gameplay-attempt-result", observed, detail);
                DetachResult();
            }
            catch (Exception ex) { Fail(ex); }
        }

        private static bool IsHex(string value)
        {
            foreach (char c in value) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }
        private double Now() => (Stopwatch.GetTimestamp() - _startTicks) * 1000.0 / Stopwatch.Frequency;
        private Detail NewDetail() => new Detail().Add("schema", 1).Add("attempt", _attempt).Add("frame", Time.frameCount);
        private void Emit(string kind, double elapsed, Detail detail) => _writer.Event(elapsed, kind, detail.Finish());
        private void DetachResult()
        {
            if (_transition == null) return;
            _finished.RemoveEventHandler(_transition, _onFinished);
            _transition = null;
        }
        private void Fail(Exception ex)
        {
            _failed = true;
            Status = "failed: " + ex.GetType().Name + ": " + ex.Message;
            _writer.Event(Now(), "gameplay-observer-failed", NewDetail().Add("error", Status).Finish());
            DetachSafely();
        }
        private void DetachSafely()
        {
            try { DetachResult(); }
            catch (Exception ex) { _writer.Event(Now(), "gameplay-observer-detach-error", ex.Message); }
            try { if (!ReferenceEquals(_manager, null)) _early.RemoveEventHandler(_manager, _onEarly); }
            catch (Exception ex) { _writer.Event(Now(), "gameplay-observer-detach-error", ex.Message); }
            _transition = null;
            _manager = null;
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_transition != null) Emit("gameplay-attempt-incomplete", Now(), NewDetail().Add("reason", "capture-stopped-before-result"));
            DetachSafely();
        }

        // Small, flat JSON payload. Every non-null scalar is an invariant string.
        // No arbitrary object traversal or additional JSON-library dependency.
        private sealed class Detail
        {
            private readonly StringBuilder _text = new StringBuilder("{");
            public Detail Add(string key, object? value)
            {
                if (_text.Length > 1) _text.Append(',');
                Quote(key); _text.Append(':');
                if (value == null) _text.Append("null");
                else Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? "");
                return this;
            }
            private void Quote(string value)
            {
                _text.Append('"');
                foreach (char c in value)
                {
                    if (c == '"' || c == '\\') _text.Append('\\').Append(c);
                    else if (c < 32 || char.IsSurrogate(c)) _text.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                    else _text.Append(c);
                }
                _text.Append('"');
            }
            public string Finish() => _text.Append('}').ToString();
        }
    }
}
