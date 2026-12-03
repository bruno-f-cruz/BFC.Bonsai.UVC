using System.Collections.Generic;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Describes a connected Arducam UVC camera that exposes a USB serial number.
    /// </summary>
    public sealed class ArducamDeviceInfo
    {
        internal ArducamDeviceInfo(string serial, int directShowIndex, string devicePath, ushort vid, ushort pid)
        {
            Serial = serial;
            DirectShowIndex = directShowIndex;
            DevicePath = devicePath;
            Vid = vid;
            Pid = pid;
        }

        /// <summary>Gets the USB serial number burned into the camera.</summary>
        public string Serial { get; }

        /// <summary>Gets the index of the camera in the DirectShow video input device list (also the OpenCV camera index).</summary>
        public int DirectShowIndex { get; }

        /// <summary>Gets the DirectShow device moniker string.</summary>
        public string DevicePath { get; }

        /// <summary>Gets the USB vendor id.</summary>
        public ushort Vid { get; }

        /// <summary>Gets the USB product id.</summary>
        public ushort Pid { get; }
    }

    /// <summary>
    /// A DirectShow video input device together with the PnP instance id of its USB device.
    /// </summary>
    public sealed class RawVideoDevice
    {
        /// <summary>Initializes a new instance of the <see cref="RawVideoDevice"/> class.</summary>
        public RawVideoDevice(int index, string devicePath, string? usbDeviceInstanceId)
        {
            Index = index;
            DevicePath = devicePath;
            UsbDeviceInstanceId = usbDeviceInstanceId;
        }

        /// <summary>Gets the DirectShow enumeration index.</summary>
        public int Index { get; }

        /// <summary>Gets the DirectShow moniker string.</summary>
        public string DevicePath { get; }

        /// <summary>Gets the instance id of the owning USB device, e.g. USB\VID_0C45&amp;PID_6366\SN0001, or null when unknown.</summary>
        public string? UsbDeviceInstanceId { get; }
    }

    /// <summary>
    /// Enumerates DirectShow video input devices.
    /// </summary>
    public interface IDeviceEnumerator
    {
        /// <summary>Returns all video input devices in DirectShow order.</summary>
        IReadOnlyList<RawVideoDevice> Enumerate();
    }
}
