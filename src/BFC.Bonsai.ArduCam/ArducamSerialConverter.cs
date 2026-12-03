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

    /// <summary>
    /// Offers the pixel formats (FOURCC codes) the selected camera supports as a drop-down, falling back to the common
    /// ones when the camera cannot be queried. Any four-character code is still accepted.
    /// </summary>
    public class PixelFormatConverter : StringConverter
    {
        static readonly string[] Fallback = { "MJPG", "YUY2" };

        /// <summary>Returns the pixel formats the camera with the given serial offers, or the common ones.</summary>
        internal static IReadOnlyList<string> Supported(string? serial)
        {
            try
            {
                if (!string.IsNullOrEmpty(serial))
                {
                    var formats = DirectShowFormats.Query(ArducamDeviceLocator.Find(serial!).DevicePath)
                        .Select(f => f.PixelFormat).Distinct().ToList();
                    if (formats.Count > 0) return formats;
                }
            }
            catch (Exception)
            {
                // Fall through: the property grid must never crash because the camera cannot be queried.
            }
            return Fallback;
        }

        /// <inheritdoc/>
        public override bool GetStandardValuesSupported(ITypeDescriptorContext? context) => true;

        /// <inheritdoc/>
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext? context) => false;

        /// <inheritdoc/>
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext? context) =>
            new StandardValuesCollection(Supported((context?.Instance as ArducamCapture)?.SerialNumber).ToList());
    }

    /// <summary>
    /// Offers the frame sizes the selected camera supports (for the node's pixel format) as a "WIDTHxHEIGHT" drop-down.
    /// </summary>
    public class ResolutionConverter : StringConverter
    {
        internal static string Format(int width, int height) => width + "x" + height;

        internal static bool TryParse(string? text, out int width, out int height)
        {
            width = height = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var parts = text!.Trim().ToLowerInvariant().Split('x');
            return parts.Length == 2 && int.TryParse(parts[0].Trim(), out width) && int.TryParse(parts[1].Trim(), out height)
                && width > 0 && height > 0;
        }

        /// <summary>Returns the sizes the camera offers for <paramref name="pixelFormat"/> (all formats when null), largest first.</summary>
        internal static IReadOnlyList<string> Supported(string? serial, string? pixelFormat)
        {
            try
            {
                if (!string.IsNullOrEmpty(serial))
                {
                    return DirectShowFormats.Query(ArducamDeviceLocator.Find(serial!).DevicePath)
                        .Where(f => pixelFormat == null || f.PixelFormat == pixelFormat)
                        .Select(f => (f.Width, f.Height))
                        .Distinct()
                        .OrderByDescending(s => (long)s.Width * s.Height)
                        .Select(s => Format(s.Width, s.Height))
                        .ToList();
                }
            }
            catch (Exception)
            {
                // The property grid must never crash because the camera cannot be queried.
            }
            return new string[0];
        }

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
    }
}
