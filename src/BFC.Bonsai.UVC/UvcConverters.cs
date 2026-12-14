using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Offers the connected cameras as a drop-down in the property grid, by <see cref="UvcDeviceInfo.DisplayName"/>.
    /// Any other text is still accepted so a workflow can name a camera that is not plugged in yet.
    /// </summary>
    public class UvcDeviceNameConverter : StringConverter
    {
        readonly Func<IReadOnlyList<UvcDeviceInfo>>? list;

        /// <summary>Initializes a new instance of the <see cref="UvcDeviceNameConverter"/> class.</summary>
        public UvcDeviceNameConverter()
        {
        }

        internal UvcDeviceNameConverter(Func<IReadOnlyList<UvcDeviceInfo>> list)
        {
            this.list = list;
        }

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

        /// <inheritdoc/>
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context)
        {
            try
            {
                var devices = list != null ? list()
                    : context?.Instance is UvcCapture node ? node.Registry.Enumerate()
                    : UvcDeviceLocator.List();
                return new StandardValuesCollection(devices.Select(d => d.DisplayName).ToList());
            }
            catch (Exception)
            {
                // The property grid must never crash because device enumeration failed.
                return new StandardValuesCollection(new string[0]);
            }
        }
    }

    /// <summary>
    /// Offers the serial numbers of the connected cameras that report one as a drop-down in the property grid.
    /// Any other text is still accepted so a workflow can name a camera that is not plugged in yet.
    /// </summary>
    public class UvcSerialNumberConverter : StringConverter
    {
        readonly Func<IReadOnlyList<UvcDeviceInfo>>? list;

        /// <summary>Initializes a new instance of the <see cref="UvcSerialNumberConverter"/> class.</summary>
        public UvcSerialNumberConverter()
        {
        }

        internal UvcSerialNumberConverter(Func<IReadOnlyList<UvcDeviceInfo>> list)
        {
            this.list = list;
        }

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

        /// <inheritdoc/>
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context)
        {
            try
            {
                var devices = list != null ? list()
                    : context?.Instance is UvcCapture node ? node.Registry.Enumerate()
                    : UvcDeviceLocator.List();
                return new StandardValuesCollection(devices.Where(d => d.SerialNumber != null).Select(d => d.SerialNumber).Distinct().ToList());
            }
            catch (Exception)
            {
                // The property grid must never crash because device enumeration failed.
                return new StandardValuesCollection(new string[0]);
            }
        }
    }

    /// <summary>
    /// Caches what the property grid reads from cameras that are not streaming. Reading a camera's modes or control
    /// ranges binds its driver, which takes a few hundred milliseconds, and the grid asks for drop-down values
    /// several times per click, so uncached reads made the drop-downs crawl.
    /// </summary>
    static class CameraInfoCache
    {
        static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
        static readonly object Gate = new object();
        static readonly Dictionary<string, (DateTime Read, IReadOnlyList<VideoFormat> Value)> Modes =
            new Dictionary<string, (DateTime, IReadOnlyList<VideoFormat>)>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, (DateTime Read, IReadOnlyDictionary<string, ControlRange> Value)> Ranges =
            new Dictionary<string, (DateTime, IReadOnlyDictionary<string, ControlRange>)>(StringComparer.OrdinalIgnoreCase);

        internal static Func<string, IReadOnlyList<VideoFormat>> QueryModes { get; set; } = MediaFoundationCameraBackend.QueryModes;
        internal static Func<string, IReadOnlyDictionary<string, ControlRange>> QueryRanges { get; set; } = MediaFoundationCameraBackend.QueryRanges;

        public static IReadOnlyList<VideoFormat> GetModes(string devicePath) => Get(Modes, devicePath, QueryModes);

        public static IReadOnlyDictionary<string, ControlRange> GetRanges(string devicePath) => Get(Ranges, devicePath, QueryRanges);

        internal static void Clear()
        {
            lock (Gate) { Modes.Clear(); Ranges.Clear(); }
        }

        static T Get<T>(Dictionary<string, (DateTime Read, T Value)> cache, string devicePath, Func<string, T> query)
        {
            lock (Gate)
            {
                if (cache.TryGetValue(devicePath, out var entry) && DateTime.UtcNow - entry.Read < Lifetime) return entry.Value;
            }

            // Query outside the lock: a slow camera must not block lookups of the others. Failures are not cached,
            // so a camera plugged in later is picked up at the next request.
            var value = query(devicePath);
            lock (Gate) cache[devicePath] = (DateTime.UtcNow, value);
            return value;
        }
    }

    /// <summary>Shared camera lookups for the property grid converters.</summary>
    static class CameraModes
    {
        /// <summary>Returns the modes of the camera the node would open, or an empty list if it cannot be queried.</summary>
        internal static IReadOnlyList<VideoFormat> Query(UvcCapture? node)
        {
            try
            {
                var running = node?.Device;
                if (running != null && running.Modes.Count > 0) return running.Modes;
                var device = node?.TryResolveDevice();
                if (device != null) return CameraInfoCache.GetModes(device.DevicePath);
            }
            catch (Exception)
            {
                // The property grid must never crash because the camera cannot be queried.
            }
            return new VideoFormat[0];
        }
    }

    /// <summary>
    /// Offers every stream mode the selected camera supports as a single drop-down, e.g. "MJPG 1920x1080 @ 30 fps".
    /// Typed modes the camera does not offer are rejected with the list of valid ones.
    /// </summary>
    public class ModeConverter : StringConverter
    {
        /// <summary>Returns the drop-down entries for the camera the node would open.</summary>
        internal static IReadOnlyList<string> Supported(UvcCapture? node) =>
            StreamModes.Distinct(CameraModes.Query(node)).Select(StreamModes.Label).ToList();

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

        /// <inheritdoc/>
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) =>
            new StandardValuesCollection(Supported(context?.Instance as UvcCapture).ToList());

        /// <inheritdoc/>
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
        {
            var text = (value as string)?.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (!StreamModes.TryParse(text, out var format, out var width, out var height, out var fps))
                throw new FormatException($"'{text}' is not a mode. Use FORMAT WIDTHxHEIGHT @ FPS fps, e.g. MJPG 1920x1080 @ 30 fps.");

            if (context?.Instance is UvcCapture node)
            {
                var modes = CameraModes.Query(node);
                var error = StreamModes.CheckSize(modes, width, height, format) ?? StreamModes.CheckRate(modes, width, height, format, fps);
                if (error != null) throw new ArgumentException(error);
            }
            return StreamModes.Format(format, width, height, fps);
        }
    }

    /// <summary>
    /// Shows unset values as the camera's current value with a star, e.g. "-6*", and reads edits of that text so
    /// nothing has to be deleted first: text typed after the star is the new value, a changed value before it is the
    /// new value, and the text left as shown keeps the control unset.
    /// </summary>
    static class CameraValueText
    {
        public const char Marker = '*';

        public static string? ForUnset(ITypeDescriptorContext? context, Func<ControlRange, string?> describe)
        {
            if (!(context?.Instance is UvcCapture node) || context.PropertyDescriptor == null) return null;
            var name = context.PropertyDescriptor.Name;
            var control = CameraControls.Find(name) ?? CameraControls.FindByAutoName(name);
            if (control == null) return null;
            var range = ControlValueConverter.RangeFor(node, control.Name);
            var text = range == null ? null : describe(range);
            return text == null ? null : text + Marker;
        }

        /// <summary>
        /// Returns the text to convert, or null when the edit leaves the control unset.
        /// </summary>
        /// <param name="value">The text from the grid.</param>
        /// <param name="shown">The starred text currently shown for the unset control, or null.</param>
        public static object? Edited(object value, string? shown)
        {
            if (!(value is string text)) return value;
            text = text.Trim();
            var star = text.IndexOf(Marker);
            if (star < 0) return text;

            var after = text.Substring(star + 1).Trim();
            if (after.Length > 0) return after;

            var before = text.Substring(0, star).Trim();
            var unchanged = shown != null && string.Equals(before + Marker, shown, StringComparison.OrdinalIgnoreCase);
            return unchanged || before.Length == 0 ? null : before;
        }
    }

    /// <summary>
    /// Validates a camera control value against the range the camera reports, so out-of-range values are rejected in
    /// the property grid with the valid range instead of being silently ignored by the camera. An unset value is shown
    /// as the camera's current value with a star, e.g. "-6*".
    /// </summary>
    public class ControlValueConverter : NullableConverter
    {
        /// <summary>Initializes a new instance of the <see cref="ControlValueConverter"/> class.</summary>
        public ControlValueConverter() : base(typeof(int?))
        {
        }

        /// <inheritdoc/>
        public override object? ConvertTo(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object? value, Type destinationType)
        {
            if (value == null && destinationType == typeof(string))
            {
                var text = CameraValueText.ForUnset(context, range => range.Current?.ToString(culture));
                if (text != null) return text;
            }
            return base.ConvertTo(context, culture, value, destinationType);
        }

        /// <summary>Returns the range of a control for the node's camera, or null when unknown.</summary>
        internal static ControlRange? RangeFor(UvcCapture node, string control)
        {
            var running = node.Device?.GetRange(control);
            if (running != null) return running;
            var device = node.TryResolveDevice();
            if (device == null) return null; // camera not connected: nothing to validate against

            try
            {
                return CameraInfoCache.GetRanges(device.DevicePath).TryGetValue(control, out var range) ? range : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <inheritdoc/>
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
        {
            var edited = CameraValueText.Edited(value, CameraValueText.ForUnset(context, range => range.Current?.ToString(culture)));
            if (edited == null) return null;
            var result = base.ConvertFrom(context, culture, edited);
            if (result is int number && context?.Instance is UvcCapture node && context.PropertyDescriptor != null)
            {
                var range = RangeFor(node, context.PropertyDescriptor.Name);
                if (range != null && (number < range.Min || number > range.Max))
                    throw new ArgumentOutOfRangeException(context.PropertyDescriptor.Name, number,
                        $"{context.PropertyDescriptor.Name} must be between {range.Min} and {range.Max} (camera default {range.Default}).");
            }
            return result;
        }
    }

    /// <summary>
    /// The converter of the automatic-mode switches (AutoFocus...): an unset switch is shown as the camera's current
    /// mode with a star, e.g. "True*".
    /// </summary>
    public class AutoValueConverter : NullableConverter
    {
        /// <summary>Initializes a new instance of the <see cref="AutoValueConverter"/> class.</summary>
        public AutoValueConverter() : base(typeof(bool?))
        {
        }

        /// <inheritdoc/>
        public override object? ConvertTo(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object? value, Type destinationType)
        {
            if (value == null && destinationType == typeof(string))
            {
                var text = CameraValueText.ForUnset(context, range => range.CurrentAuto?.ToString());
                if (text != null) return text;
            }
            return base.ConvertTo(context, culture, value, destinationType);
        }

        /// <inheritdoc/>
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
        {
            var edited = CameraValueText.Edited(value, CameraValueText.ForUnset(context, range => range.CurrentAuto?.ToString()));
            return edited == null ? null : base.ConvertFrom(context, culture, edited);
        }
    }
}
