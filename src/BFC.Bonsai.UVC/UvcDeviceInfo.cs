using System.Collections.Generic;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Describes a connected video capture device.
    /// </summary>
    public sealed class UvcDeviceInfo
    {
        internal UvcDeviceInfo(
            string name,
            string displayName,
            int index,
            string devicePath,
            string? usbInstanceId,
            string? serialNumber,
            ushort vid,
            ushort pid)
        {
            Name = name;
            DisplayName = displayName;
            Index = index;
            DevicePath = devicePath;
            UsbInstanceId = usbInstanceId;
            SerialNumber = serialNumber;
            Vid = vid;
            Pid = pid;
        }

        /// <summary>Gets the friendly name Windows reports for the camera, e.g. "Arducam USB Camera".</summary>
        public string Name { get; }

        /// <summary>
        /// Gets the name that tells the camera apart from the others connected: <see cref="Name"/>, followed by
        /// " #2", " #3"... when several cameras share it (numbered in the order Windows lists them).
        /// </summary>
        public string DisplayName { get; }

        /// <summary>Gets the position of the camera in the list of video capture devices.</summary>
        public int Index { get; }

        /// <summary>Gets the device's symbolic link (\\?\usb#vid_...#{...}\global). It is unique among the connected devices.</summary>
        public string DevicePath { get; }

        /// <summary>
        /// Gets the instance id of the owning USB device, e.g. USB\VID_0C45&amp;PID_6366\SN0001, or null when the
        /// camera is not a USB device (or its id could not be resolved).
        /// </summary>
        public string? UsbInstanceId { get; }

        /// <summary>
        /// Gets the USB serial number the camera reports, or null when it has none (Windows then makes up an id that
        /// depends on the USB port, which is not returned here).
        /// </summary>
        public string? SerialNumber { get; }

        /// <summary>Gets the USB vendor id, or 0 when unknown.</summary>
        public ushort Vid { get; }

        /// <summary>Gets the USB product id, or 0 when unknown.</summary>
        public ushort Pid { get; }

        /// <inheritdoc/>
        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// A video capture device together with the PnP instance id of its USB device.
    /// </summary>
    public sealed class RawVideoDevice
    {
        /// <summary>Initializes a new instance of the <see cref="RawVideoDevice"/> class.</summary>
        public RawVideoDevice(int index, string devicePath, string? usbDeviceInstanceId, string? friendlyName = null)
        {
            Index = index;
            DevicePath = devicePath;
            UsbDeviceInstanceId = usbDeviceInstanceId;
            FriendlyName = friendlyName;
        }

        /// <summary>Gets the enumeration index.</summary>
        public int Index { get; }

        /// <summary>Gets the device's symbolic link.</summary>
        public string DevicePath { get; }

        /// <summary>Gets the instance id of the owning USB device, e.g. USB\VID_0C45&amp;PID_6366\SN0001, or null when unknown.</summary>
        public string? UsbDeviceInstanceId { get; }

        /// <summary>Gets the friendly name of the device, or null when unknown.</summary>
        public string? FriendlyName { get; }
    }

    /// <summary>
    /// Enumerates video capture devices.
    /// </summary>
    public interface IDeviceEnumerator
    {
        /// <summary>Returns all video capture devices, in the order Windows lists them.</summary>
        IReadOnlyList<RawVideoDevice> Enumerate();
    }
}
