using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Offers the serial numbers of the connected Arducam cameras as a drop-down in the property grid.
    /// Any other text is still accepted so a workflow can name a camera that is not plugged in yet.
    /// </summary>
    public class ArducamSerialConverter : StringConverter
    {
        readonly Func<IReadOnlyList<ArducamDeviceInfo>> list;

        /// <summary>Initializes a new instance of the <see cref="ArducamSerialConverter"/> class.</summary>
        public ArducamSerialConverter() : this(ArducamDeviceLocator.List)
        {
        }

        internal ArducamSerialConverter(Func<IReadOnlyList<ArducamDeviceInfo>> list)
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
                return new StandardValuesCollection(list().Select(d => d.Serial).ToList());
            }
            catch (Exception)
            {
                // The property grid must never crash because device enumeration failed.
                return new StandardValuesCollection(new string[0]);
            }
        }
    }

    /// <summary>Shared camera mode lookups for the stream converters.</summary>
    static class CameraModes
    {
        /// <summary>Returns the modes of the camera with the given serial, or an empty list if it cannot be queried.</summary>
        internal static IReadOnlyList<VideoFormat> Query(string? serial)
        {
            try
            {
                if (!string.IsNullOrEmpty(serial))
                    return DirectShowFormats.Query(ArducamDeviceLocator.Find(serial!).DevicePath);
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
        /// <summary>Returns the drop-down entries for the camera with the given serial.</summary>
        internal static IReadOnlyList<string> Supported(string? serial) =>
            StreamModes.Distinct(CameraModes.Query(serial)).Select(StreamModes.Label).ToList();

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

        /// <inheritdoc/>
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) =>
            new StandardValuesCollection(Supported((context?.Instance as ArducamCapture)?.SerialNumber).ToList());

        /// <inheritdoc/>
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
        {
            var text = (value as string)?.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (!StreamModes.TryParse(text, out var format, out var width, out var height, out var fps))
                throw new FormatException($"'{text}' is not a mode. Use FORMAT WIDTHxHEIGHT @ FPS fps, e.g. MJPG 1920x1080 @ 30 fps.");

            if (context?.Instance is ArducamCapture node)
            {
                var error = StreamModes.CheckSize(CameraModes.Query(node.SerialNumber), width, height, format);
                if (error != null) throw new ArgumentException(error);
            }
            return StreamModes.Format(format, width, height, fps);
        }
    }

    /// <summary>
    /// Validates a camera control value against the range the camera reports, so out-of-range values are rejected in
    /// the property grid with the valid range instead of being silently ignored by the camera.
    /// </summary>
    public class ControlValueConverter : NullableConverter
    {
        static readonly object Gate = new object();
        static readonly Dictionary<string, (DateTime Read, IReadOnlyDictionary<string, ControlRange> Ranges)> Cache =
            new Dictionary<string, (DateTime, IReadOnlyDictionary<string, ControlRange>)>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Initializes a new instance of the <see cref="ControlValueConverter"/> class.</summary>
        public ControlValueConverter() : base(typeof(int?))
        {
        }

        /// <summary>Returns the range of a control for the node's camera, or null when unknown.</summary>
        internal static ControlRange? RangeFor(ArducamCapture node, string control)
        {
            var running = node.Device?.GetRange(control);
            if (running != null) return running;
            if (string.IsNullOrEmpty(node.SerialNumber)) return null;

            lock (Gate)
            {
                if (!Cache.TryGetValue(node.SerialNumber!, out var entry) || DateTime.UtcNow - entry.Read > TimeSpan.FromSeconds(30))
                {
                    try
                    {
                        entry = (DateTime.UtcNow, DirectShowCameraBackend.ReadRanges(ArducamDeviceLocator.Find(node.SerialNumber!).DevicePath));
                    }
                    catch (Exception)
                    {
                        return null; // camera not connected: nothing to validate against
                    }
                    Cache[node.SerialNumber!] = entry;
                }
                return entry.Ranges.TryGetValue(control, out var range) ? range : null;
            }
        }

        /// <inheritdoc/>
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
        {
            var result = base.ConvertFrom(context, culture, value);
            if (result is int number && context?.Instance is ArducamCapture node && context.PropertyDescriptor != null)
            {
                var range = RangeFor(node, context.PropertyDescriptor.Name);
                if (range != null && (number < range.Min || number > range.Max))
                    throw new ArgumentOutOfRangeException(context.PropertyDescriptor.Name, number,
                        $"{context.PropertyDescriptor.Name} must be between {range.Min} and {range.Max} (camera default {range.Default}).");
            }
            return result;
        }
    }
}
