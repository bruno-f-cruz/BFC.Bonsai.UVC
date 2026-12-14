using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// An open UVC camera. A dedicated capture thread owns the backend, emits frames and applies
    /// setting changes made through <see cref="Settings"/> from any thread.
    /// </summary>
    public sealed class UvcDevice : IDisposable
    {
        const string StreamKey = "stream";
        const int MaxConsecutiveMissingFrames = 300;

        readonly ICameraBackendFactory factory;
        readonly Subject<UvcDataFrame> frames = new Subject<UvcDataFrame>();
        readonly ConcurrentQueue<string> pending = new ConcurrentQueue<string>();
        readonly ConcurrentQueue<Action<ICameraBackend?>> actions = new ConcurrentQueue<Action<ICameraBackend?>>();
        readonly Thread thread;
        volatile bool stopRequested;
        volatile bool faulted;
        volatile bool closed;
        volatile IReadOnlyDictionary<string, ControlRange>? ranges;
        volatile IReadOnlyList<VideoFormat> modes = new VideoFormat[0];
        long frameRateBits;

        internal UvcDevice(UvcDeviceInfo info, UvcSettings settings, ICameraBackendFactory factory)
        {
            Info = info;
            Settings = settings;
            this.factory = factory;
            settings.Changed += OnSettingChanged;
            thread = new Thread(Run) { IsBackground = true, Name = "UVC " + info.DisplayName };
            thread.Start();
        }

        /// <summary>Gets the camera this device represents.</summary>
        public UvcDeviceInfo Info { get; }

        /// <summary>Gets the settings shared by the node and the visualizer.</summary>
        public UvcSettings Settings { get; }

        /// <summary>Gets the stream of captured frames and their timestamps. Each frame is owned by the subscriber.</summary>
        public IObservable<UvcDataFrame> Frames => frames;

        /// <summary>Gets a value indicating whether the capture thread stopped because of an error.</summary>
        public bool IsFaulted => faulted;

        /// <summary>Gets the stream modes the camera reports (empty until open, or when unknown).</summary>
        public IReadOnlyList<VideoFormat> Modes => modes;

        /// <summary>Gets the frame rate actually delivered by the camera, averaged over recent frames.</summary>
        public double MeasuredFrameRate => BitConverter.Int64BitsToDouble(Interlocked.Read(ref frameRateBits));

        /// <summary>Gets the device-reported range for a control, or null if unsupported or the camera is not open yet.</summary>
        public ControlRange? GetRange(string controlName)
        {
            var current = ranges;
            return current != null && current.TryGetValue(controlName, out var range) ? range : null;
        }

        /// <summary>
        /// Runs <paramref name="action"/> on the capture thread with the open camera, after the camera opened and
        /// between frames, and returns its result. Use it for anything the property table does not cover, such as
        /// vendor extension units (<see cref="ICameraBackend.GetExtensionUnitControl"/>). The task fails if the
        /// action throws, or is canceled if the camera closes first.
        /// </summary>
        public Task<T> InvokeAsync<T>(Func<ICameraBackend, T> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            actions.Enqueue(backend =>
            {
                if (backend == null) { completion.TrySetCanceled(); return; }
                try { completion.TrySetResult(action(backend)); }
                catch (Exception ex) { completion.TrySetException(ex); }
            });
            // The capture thread may have exited between the check and the enqueue; flush so nothing waits forever.
            if (closed) CancelPendingActions();
            return completion.Task;
        }

        /// <summary>Runs <paramref name="action"/> on the capture thread with the open camera (see <see cref="InvokeAsync{T}"/>).</summary>
        public Task InvokeAsync(Action<ICameraBackend> action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            return InvokeAsync<object?>(backend => { action(backend); return null; });
        }

        void CancelPendingActions()
        {
            while (actions.TryDequeue(out var pendingAction)) pendingAction(null);
        }

        void RunActions(ICameraBackend backend)
        {
            while (actions.TryDequeue(out var pendingAction)) pendingAction(backend);
        }

        void OnSettingChanged(object? sender, SettingChangedEventArgs e)
        {
            if (e.Origin != ChangeOrigin.Device) pending.Enqueue(e.Name);
        }

        void Run()
        {
            ICameraBackend? backend = null;
            try
            {
                backend = factory.Open(Info);
                ranges = backend.Ranges;
                modes = backend.Modes;
                foreach (var pair in Settings.Snapshot())
                    if (pair.Value != null) pending.Enqueue(pair.Key);

                var missing = 0;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var lastFrame = TimeSpan.Zero;
                var rate = 0.0;
                while (!stopRequested)
                {
                    Drain(backend);
                    RunActions(backend);
                    var frame = backend.QueryFrame();
                    if (frame == null)
                    {
                        if (++missing > MaxConsecutiveMissingFrames)
                            throw new InvalidOperationException($"Camera '{Info.DisplayName}' stopped delivering frames.");
                        Thread.Sleep(10);
                        continue;
                    }

                    missing = 0;
                    var now = clock.Elapsed;
                    var interval = (now - lastFrame).TotalSeconds;
                    lastFrame = now;
                    if (interval > 0)
                    {
                        rate = rate == 0 ? 1 / interval : rate * 0.9 + 0.1 / interval;
                        Interlocked.Exchange(ref frameRateBits, BitConverter.DoubleToInt64Bits(rate));
                    }
                    frames.OnNext(frame);
                }

                frames.OnCompleted();
            }
            catch (Exception ex)
            {
                faulted = true;
                frames.OnError(ex);
            }
            finally
            {
                Settings.Changed -= OnSettingChanged;
                backend?.Dispose();
                closed = true;
                CancelPendingActions();
            }
        }

        void Drain(ICameraBackend backend)
        {
            var keys = new HashSet<string>();
            while (pending.TryDequeue(out var name))
                keys.Add(KeyFor(name));
            if (keys.Count == 0) return;

            if (keys.Remove(StreamKey))
            {
                // An unsupported mode would silently stream something else, so stop with a clear error instead.
                var error = StreamModes.CheckSize(
                    backend.Modes,
                    Settings.Get<int?>(SettingNames.Width),
                    Settings.Get<int?>(SettingNames.Height),
                    Settings.Get<string?>(SettingNames.PixelFormat))
                    ?? StreamModes.CheckRate(
                        backend.Modes,
                        Settings.Get<int?>(SettingNames.Width),
                        Settings.Get<int?>(SettingNames.Height),
                        Settings.Get<string?>(SettingNames.PixelFormat),
                        Settings.Get<int?>(SettingNames.FrameRate));
                if (error != null) throw new InvalidOperationException($"Camera '{Info.DisplayName}': {error}");

                Interlocked.Exchange(ref frameRateBits, 0);
                backend.ConfigureStream(
                    Settings.Get<int?>(SettingNames.Width),
                    Settings.Get<int?>(SettingNames.Height),
                    Settings.Get<int?>(SettingNames.FrameRate),
                    Settings.Get<string?>(SettingNames.PixelFormat));

                // Re-opening the stream may reset controls, so apply every explicitly set control again.
                foreach (var control in CameraControls.All) keys.Add(control.Name);
            }

            foreach (var key in keys) ApplyControl(backend, key);
        }

        static string KeyFor(string settingName)
        {
            var owner = CameraControls.FindByAutoName(settingName);
            if (owner != null) return owner.Name;
            switch (settingName)
            {
                case SettingNames.Width:
                case SettingNames.Height:
                case SettingNames.FrameRate:
                case SettingNames.PixelFormat:
                    return StreamKey;
                default:
                    return settingName;
            }
        }

        void ApplyControl(ICameraBackend backend, string control)
        {
            if (!backend.Ranges.TryGetValue(control, out var range)) return;

            var value = Settings.Get<int?>(control);
            var autoName = CameraControls.Find(control)?.AutoName;
            var auto = autoName != null ? Settings.Get<bool?>(autoName) : null;

            try
            {
                if (auto == true) backend.SetControl(control, range.Default, true);
                else if (value.HasValue)
                {
                    // Out-of-range values are rejected by the camera, so clamp them to what it reports.
                    var clamped = Math.Max(range.Min, Math.Min(range.Max, value.Value));
                    if (clamped != value.Value)
                        Trace.TraceWarning($"Camera '{Info.DisplayName}': {control}={value.Value} is outside {range.Min}..{range.Max}; using {clamped}.");
                    backend.SetControl(control, clamped, false);
                }
                else if (auto == false) backend.SetControl(control, range.Default, false);
            }
            catch (Exception ex)
            {
                // A single control failing must not stop the video stream.
                Trace.TraceWarning($"Camera '{Info.DisplayName}': failed to set {control}: {ex.Message}");
            }
        }

        /// <summary>Stops capture and releases the camera.</summary>
        public void Dispose()
        {
            stopRequested = true;
            if (Thread.CurrentThread != thread) thread.Join(TimeSpan.FromSeconds(5));
        }
    }
}
