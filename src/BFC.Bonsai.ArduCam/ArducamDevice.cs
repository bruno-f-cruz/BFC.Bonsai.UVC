using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using OpenCV.Net;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// An open Arducam camera. A dedicated capture thread owns the backend, emits frames and applies
    /// setting changes made through <see cref="Settings"/> from any thread.
    /// </summary>
    public sealed class ArducamDevice : IDisposable
    {
        static readonly string[] ControlNames =
        {
            SettingNames.Focus, SettingNames.Exposure, SettingNames.Gain, SettingNames.WhiteBalance,
            SettingNames.Brightness, SettingNames.Contrast, SettingNames.Hue, SettingNames.Saturation,
            SettingNames.Sharpness, SettingNames.Gamma, SettingNames.BacklightCompensation,
        };

        static readonly Dictionary<string, string> AutoFlagFor = new Dictionary<string, string>
        {
            [SettingNames.Focus] = SettingNames.AutoFocus,
            [SettingNames.Exposure] = SettingNames.AutoExposure,
            [SettingNames.WhiteBalance] = SettingNames.AutoWhiteBalance,
        };

        const string StreamKey = "stream";
        const int MaxConsecutiveMissingFrames = 300;

        readonly ICameraBackendFactory factory;
        readonly Subject<IplImage> frames = new Subject<IplImage>();
        readonly ConcurrentQueue<string> pending = new ConcurrentQueue<string>();
        readonly Thread thread;
        volatile bool stopRequested;
        volatile bool faulted;
        volatile IReadOnlyDictionary<string, ControlRange>? ranges;
        volatile IReadOnlyList<VideoFormat> modes = new VideoFormat[0];
        long frameRateBits;

        internal ArducamDevice(ArducamDeviceInfo info, ArducamSettings settings, ICameraBackendFactory factory)
        {
            Info = info;
            Settings = settings;
            this.factory = factory;
            settings.Changed += OnSettingChanged;
            thread = new Thread(Run) { IsBackground = true, Name = "Arducam " + info.Serial };
            thread.Start();
        }

        /// <summary>Gets the camera this device represents.</summary>
        public ArducamDeviceInfo Info { get; }

        /// <summary>Gets the settings shared by the node and the visualizer.</summary>
        public ArducamSettings Settings { get; }

        /// <summary>Gets the stream of captured frames. Each frame is a copy owned by the subscriber.</summary>
        public IObservable<IplImage> Frames => frames;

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
                    var frame = backend.QueryFrame();
                    if (frame == null)
                    {
                        if (++missing > MaxConsecutiveMissingFrames)
                            throw new InvalidOperationException($"Camera '{Info.Serial}' stopped delivering frames.");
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
                    frames.OnNext(frame.Clone());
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
                    Settings.Get<string?>(SettingNames.PixelFormat));
                if (error != null) throw new InvalidOperationException($"Camera '{Info.Serial}': {error}");

                Interlocked.Exchange(ref frameRateBits, 0);
                backend.ConfigureStream(
                    Settings.Get<int?>(SettingNames.Width),
                    Settings.Get<int?>(SettingNames.Height),
                    Settings.Get<int?>(SettingNames.FrameRate),
                    Settings.Get<string?>(SettingNames.PixelFormat));

                // Re-opening the stream may reset controls, so apply every explicitly set control again.
                foreach (var control in ControlNames) keys.Add(control);
            }

            foreach (var key in keys) ApplyControl(backend, key);
        }

        static string KeyFor(string settingName)
        {
            foreach (var pair in AutoFlagFor)
                if (settingName == pair.Value) return pair.Key;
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
            var auto = AutoFlagFor.TryGetValue(control, out var flag) ? Settings.Get<bool?>(flag) : null;

            try
            {
                if (auto == true) backend.SetControl(control, range.Default, true);
                else if (value.HasValue)
                {
                    // Out-of-range values are rejected by the camera, so clamp them to what it reports.
                    var clamped = Math.Max(range.Min, Math.Min(range.Max, value.Value));
                    if (clamped != value.Value)
                        Trace.TraceWarning($"Arducam '{Info.Serial}': {control}={value.Value} is outside {range.Min}..{range.Max}; using {clamped}.");
                    backend.SetControl(control, clamped, false);
                }
                else if (auto == false) backend.SetControl(control, range.Default, false);
            }
            catch (Exception ex)
            {
                // A single control failing must not stop the video stream.
                Trace.TraceWarning($"Arducam '{Info.Serial}': failed to set {control}: {ex.Message}");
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
