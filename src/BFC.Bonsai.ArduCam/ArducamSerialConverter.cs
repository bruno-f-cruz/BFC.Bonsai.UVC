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

        /// <summary>Throws an <see cref="ArgumentException"/> (shown by the property grid) for unsupported combinations.</summary>
        internal static void Validate(ITypeDescriptorContext? context, int? width, int? height, string? pixelFormat)
        {
            if (!(context?.Instance is ArducamCapture node)) return;
            var error = StreamModes.CheckSize(Query(node.SerialNumber), width, height, pixelFormat);
            if (error != null) throw new ArgumentException(error);
        }
    }

    /// <summary>
    /// Offers the pixel formats (FOURCC codes) the selected camera supports as a drop-down, falling back to the common
    /// ones when the camera cannot be queried. Values the camera does not support are rejected with the list of valid ones.
    /// </summary>
    public class PixelFormatConverter : StringConverter
    {
        static readonly string[] Fallback = { "MJPG", "YUY2" };

        /// <summary>Returns the pixel formats the camera with the given serial offers, or the common ones.</summary>
        internal static IReadOnlyList<string> Supported(string? serial)
        {
            var formats = CameraModes.Query(serial).Select(f => f.PixelFormat).Distinct().ToList();
            return formats.Count > 0 ? formats : Fallback;
        }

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
            var node = context?.Instance as ArducamCapture;
            CameraModes.Validate(context, node?.Settings.Get<int?>(SettingNames.Width), node?.Settings.Get<int?>(SettingNames.Height), text);
            return text;
        }
    }

    /// <summary>
    /// Offers the frame sizes the selected camera supports (for the node's pixel format) as a drop-down labelled with
    /// each mode's maximum frame rate, e.g. "1920x1080 (30 fps)". Sizes the camera does not offer are rejected.
    /// </summary>
    public class ResolutionConverter : StringConverter
    {
        internal static string Format(int width, int height) => width + "x" + height;

        /// <summary>Parses "WIDTHxHEIGHT", ignoring a trailing label such as " (30 fps)".</summary>
        internal static bool TryParse(string? text, out int width, out int height)
        {
            width = height = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var core = text!;
            var label = core.IndexOf('(');
            if (label >= 0) core = core.Substring(0, label);
            var parts = core.Trim().ToLowerInvariant().Split('x');
            return parts.Length == 2 && int.TryParse(parts[0].Trim(), out width) && int.TryParse(parts[1].Trim(), out height)
                && width > 0 && height > 0;
        }

        /// <summary>Formats a drop-down entry, e.g. "1920x1080 (30 fps)".</summary>
        internal static string Label(VideoFormat mode) =>
            mode.MaxFrameRate > 0 ? $"{Format(mode.Width, mode.Height)} ({mode.MaxFrameRate:0.#} fps)" : Format(mode.Width, mode.Height);

        /// <summary>Returns the modes for <paramref name="pixelFormat"/> (all formats when null), one per size, largest first.</summary>
        internal static IReadOnlyList<VideoFormat> SupportedModes(IReadOnlyList<VideoFormat> modes, string? pixelFormat) =>
            modes.Where(f => pixelFormat == null || string.Equals(f.PixelFormat, pixelFormat, StringComparison.OrdinalIgnoreCase))
                 .GroupBy(f => (f.Width, f.Height))
                 .Select(g => g.OrderByDescending(f => f.MaxFrameRate).First())
                 .OrderByDescending(f => (long)f.Width * f.Height)
                 .ToList();

        /// <summary>Returns the drop-down entries for the camera with the given serial.</summary>
        internal static IReadOnlyList<string> Supported(string? serial, string? pixelFormat) =>
            SupportedModes(CameraModes.Query(serial), pixelFormat).Select(Label).ToList();

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

        /// <inheritdoc/>
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context)
        {
            var node = context?.Instance as ArducamCapture;
            return new StandardValuesCollection(Supported(node?.SerialNumber, node?.PixelFormat).ToList());
        }

        /// <inheritdoc/>
        public override object? ConvertFrom(ITypeDescriptorContext? context, System.Globalization.CultureInfo? culture, object value)
        {
            var text = (value as string)?.Trim();
            if (string.IsNullOrEmpty(text)) return null;
            if (!TryParse(text, out var width, out var height))
                throw new FormatException($"'{text}' is not a resolution. Use WIDTHxHEIGHT, e.g. 1920x1080.");
            CameraModes.Validate(context, width, height, (context?.Instance as ArducamCapture)?.PixelFormat);
            return Format(width, height);
        }
    }
}
