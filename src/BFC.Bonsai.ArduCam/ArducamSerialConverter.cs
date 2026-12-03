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
}
