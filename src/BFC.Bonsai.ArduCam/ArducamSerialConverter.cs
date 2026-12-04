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
}
