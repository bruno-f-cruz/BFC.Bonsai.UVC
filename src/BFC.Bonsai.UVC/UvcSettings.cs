using System;
using System.Collections.Generic;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Identifies who changed a setting, so listeners can ignore their own changes and avoid feedback loops.
    /// </summary>
    public enum ChangeOrigin
    {
        /// <summary>The change came from a node property (workflow or property grid).</summary>
        Node,

        /// <summary>The change came from the visualizer user interface.</summary>
        Ui,

        /// <summary>The change was read back from the camera.</summary>
        Device
    }

    /// <summary>
    /// Names of all camera settings held by <see cref="UvcSettings"/>.
    /// Control values are raw UVC units; <c>null</c> means "leave the camera value untouched".
    /// </summary>
    public static class SettingNames
    {
        /// <summary>Manual focus value (int).</summary>
        public const string Focus = nameof(Focus);
        /// <summary>Continuous autofocus (bool).</summary>
        public const string AutoFocus = nameof(AutoFocus);
        /// <summary>Manual exposure value, log2 seconds (int).</summary>
        public const string Exposure = nameof(Exposure);
        /// <summary>Automatic exposure (bool).</summary>
        public const string AutoExposure = nameof(AutoExposure);
        /// <summary>Gain (int).</summary>
        public const string Gain = nameof(Gain);
        /// <summary>White balance temperature in Kelvin (int).</summary>
        public const string WhiteBalance = nameof(WhiteBalance);
        /// <summary>Automatic white balance (bool).</summary>
        public const string AutoWhiteBalance = nameof(AutoWhiteBalance);
        /// <summary>Brightness (int).</summary>
        public const string Brightness = nameof(Brightness);
        /// <summary>Contrast (int).</summary>
        public const string Contrast = nameof(Contrast);
        /// <summary>Hue (int).</summary>
        public const string Hue = nameof(Hue);
        /// <summary>Saturation (int).</summary>
        public const string Saturation = nameof(Saturation);
        /// <summary>Sharpness (int).</summary>
        public const string Sharpness = nameof(Sharpness);
        /// <summary>Gamma (int).</summary>
        public const string Gamma = nameof(Gamma);
        /// <summary>Backlight compensation (int).</summary>
        public const string BacklightCompensation = nameof(BacklightCompensation);
        /// <summary>Iris (aperture) value (int).</summary>
        public const string Iris = nameof(Iris);
        /// <summary>Power line frequency for anti-flicker: 0 disabled, 1 is 50 Hz, 2 is 60 Hz, 3 automatic (int).</summary>
        public const string PowerLineFrequency = nameof(PowerLineFrequency);
        /// <summary>Color enable: 0 is monochrome, 1 is color (int).</summary>
        public const string ColorEnable = nameof(ColorEnable);
        /// <summary>Optical or digital zoom (int).</summary>
        public const string Zoom = nameof(Zoom);
        /// <summary>Pan (int).</summary>
        public const string Pan = nameof(Pan);
        /// <summary>Tilt (int).</summary>
        public const string Tilt = nameof(Tilt);
        /// <summary>Roll (int).</summary>
        public const string Roll = nameof(Roll);
        /// <summary>Frame width in pixels (int).</summary>
        public const string Width = nameof(Width);
        /// <summary>Frame height in pixels (int).</summary>
        public const string Height = nameof(Height);
        /// <summary>Frame rate in frames per second (int).</summary>
        public const string FrameRate = nameof(FrameRate);
        /// <summary>Pixel format FOURCC such as MJPG or YUY2 (string).</summary>
        public const string PixelFormat = nameof(PixelFormat);
    }

    /// <summary>
    /// Provides data for the <see cref="UvcSettings.Changed"/> event.
    /// </summary>
    public sealed class SettingChangedEventArgs : EventArgs
    {
        internal SettingChangedEventArgs(string name, object? value, ChangeOrigin origin)
        {
            Name = name;
            Value = value;
            Origin = origin;
        }

        /// <summary>Gets the name of the setting that changed (see <see cref="SettingNames"/>).</summary>
        public string Name { get; }

        /// <summary>Gets the new value, or null when the setting was reset to unset.</summary>
        public object? Value { get; }

        /// <summary>Gets who made the change.</summary>
        public ChangeOrigin Origin { get; }
    }

    /// <summary>
    /// A thread-safe store of camera settings shared by the node, the visualizer and the device.
    /// Events are raised outside the internal lock, so handlers may read or write settings freely.
    /// </summary>
    public sealed class UvcSettings
    {
        static readonly Dictionary<string, Type> ValueTypes = BuildValueTypes();

        static Dictionary<string, Type> BuildValueTypes()
        {
            // Every control in the table is an int with an optional bool auto flag; the stream settings follow.
            var types = new Dictionary<string, Type>();
            foreach (var control in CameraControls.All)
            {
                types[control.Name] = typeof(int);
                if (control.AutoName != null) types[control.AutoName] = typeof(bool);
            }
            types[SettingNames.Width] = typeof(int);
            types[SettingNames.Height] = typeof(int);
            types[SettingNames.FrameRate] = typeof(int);
            types[SettingNames.PixelFormat] = typeof(string);
            return types;
        }

        readonly object gate = new object();
        readonly Dictionary<string, object?> values = new Dictionary<string, object?>();

        /// <summary>Initializes a new instance of the <see cref="UvcSettings"/> class with every setting unset.</summary>
        public UvcSettings()
        {
            foreach (var name in ValueTypes.Keys)
                values[name] = null;
        }

        /// <summary>Gets the names of all known settings.</summary>
        public static IReadOnlyCollection<string> Names => ValueTypes.Keys;

        /// <summary>Occurs after a setting value actually changed.</summary>
        public event EventHandler<SettingChangedEventArgs>? Changed;

        /// <summary>Gets the current value of a setting (default when unset).</summary>
        public T Get<T>(string name)
        {
            lock (gate)
            {
                CheckName(name);
                var value = values[name];
                return value == null ? default! : (T)value;
            }
        }

        /// <summary>
        /// Sets a setting. Setting the value it already has does nothing and raises no event;
        /// passing null resets it to unset.
        /// </summary>
        public void Set(string name, object? value, ChangeOrigin origin)
        {
            lock (gate)
            {
                var type = CheckName(name);
                if (value != null && value.GetType() != type)
                    throw new ArgumentException($"Setting '{name}' expects {type.Name} but got {value.GetType().Name}.", nameof(value));
                if (Equals(values[name], value)) return;
                values[name] = value;
            }

            Changed?.Invoke(this, new SettingChangedEventArgs(name, value, origin));
        }

        /// <summary>Returns a copy of all current values keyed by setting name.</summary>
        public IReadOnlyDictionary<string, object?> Snapshot()
        {
            lock (gate)
                return new Dictionary<string, object?>(values);
        }

        static Type CheckName(string name)
        {
            if (name == null || !ValueTypes.TryGetValue(name, out var type))
                throw new ArgumentException($"Unknown setting '{name}'.", nameof(name));
            return type;
        }
    }
}
