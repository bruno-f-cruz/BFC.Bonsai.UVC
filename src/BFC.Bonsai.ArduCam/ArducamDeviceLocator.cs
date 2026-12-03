using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Finds Arducam cameras by the USB serial number burned into them.
    /// </summary>
    public static class ArducamDeviceLocator
    {
        static readonly Regex UsbInstanceId = new Regex(
            @"^USB\\VID_(?<vid>[0-9A-F]{4})&PID_(?<pid>[0-9A-F]{4})\\(?<serial>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Windows generates ids like "6&1A2B3C4D&0&1" for devices without a serial descriptor.
        static readonly Regex GeneratedId = new Regex(
            @"^[0-9A-F]+&[0-9A-F]+&\d+&\w+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The default list of Arducam VID:PID pairs (Sonix UVC bridge, 0C45:6366).</summary>
        public static readonly IReadOnlyList<(ushort Vid, ushort Pid)> DefaultAllowList =
            new[] { ((ushort)0x0C45, (ushort)0x6366) };

        /// <summary>Lists connected cameras with a real serial using the system enumerator and default allow-list.</summary>
        public static IReadOnlyList<ArducamDeviceInfo> List() => List(new DirectShowPnpEnumerator());

        /// <summary>Finds a camera by serial using the system enumerator and default allow-list.</summary>
        public static ArducamDeviceInfo Find(string serial) => Find(serial, new DirectShowPnpEnumerator());

        /// <summary>Lists connected cameras that are on the allow-list and expose a real USB serial number.</summary>
        public static IReadOnlyList<ArducamDeviceInfo> List(
            IDeviceEnumerator enumerator,
            IEnumerable<(ushort Vid, ushort Pid)>? allowList = null)
        {
            var allowed = (allowList ?? DefaultAllowList).ToList();
            var result = new List<ArducamDeviceInfo>();
            foreach (var device in enumerator.Enumerate())
            {
                if (device.UsbDeviceInstanceId == null) continue;
                var match = UsbInstanceId.Match(device.UsbDeviceInstanceId);
                if (!match.Success) continue;

                var vid = Convert.ToUInt16(match.Groups["vid"].Value, 16);
                var pid = Convert.ToUInt16(match.Groups["pid"].Value, 16);
                if (!allowed.Contains((vid, pid))) continue;

                var serial = match.Groups["serial"].Value;
                if (GeneratedId.IsMatch(serial)) continue;

                result.Add(new ArducamDeviceInfo(serial, device.Index, device.DevicePath, vid, pid));
            }
            return result;
        }

        /// <summary>
        /// Finds the single camera with the given serial (case-insensitive, exact).
        /// Throws if the serial is empty, matches no camera, or matches more than one.
        /// </summary>
        public static ArducamDeviceInfo Find(
            string serial,
            IDeviceEnumerator enumerator,
            IEnumerable<(ushort Vid, ushort Pid)>? allowList = null)
        {
            if (string.IsNullOrWhiteSpace(serial))
                throw new ArgumentException("A camera serial number must be specified.", nameof(serial));

            var matches = List(enumerator, allowList)
                .Where(d => string.Equals(d.Serial, serial, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count == 0)
                throw new InvalidOperationException($"No Arducam camera with serial number '{serial}' is connected.");
            if (matches.Count > 1)
                throw new InvalidOperationException(
                    $"{matches.Count} Arducam cameras share serial number '{serial}'. Burn a unique serial into each camera.");
            return matches[0];
        }
    }
}
