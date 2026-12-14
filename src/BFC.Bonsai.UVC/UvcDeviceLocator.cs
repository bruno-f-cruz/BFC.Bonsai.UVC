using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Lists connected video capture devices and finds one by name.
    /// </summary>
    public static class UvcDeviceLocator
    {
        static readonly Regex UsbInstanceId = new Regex(
            @"^USB\\VID_(?<vid>[0-9A-F]{4})&PID_(?<pid>[0-9A-F]{4})\\(?<serial>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // Windows generates ids like "6&1A2B3C4D&0&1" for devices without a serial descriptor.
        static readonly Regex GeneratedId = new Regex(
            @"^[0-9A-F]+&[0-9A-F]+&\d+&\w+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>Lists connected cameras using the system enumerator.</summary>
        public static IReadOnlyList<UvcDeviceInfo> List() => List(new MediaFoundationEnumerator());

        /// <summary>Finds a connected camera by <see cref="UvcDeviceInfo.DisplayName"/> using the system enumerator.</summary>
        public static UvcDeviceInfo Find(string? deviceName) => Find(deviceName, List());

        /// <summary>
        /// Lists every video input device in the order Windows lists them. Cameras that share a friendly name get a
        /// numbered <see cref="UvcDeviceInfo.DisplayName"/>; USB cameras also report their vendor, product and serial.
        /// </summary>
        public static IReadOnlyList<UvcDeviceInfo> List(IDeviceEnumerator enumerator)
        {
            var result = new List<UvcDeviceInfo>();
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var device in enumerator.Enumerate())
            {
                ushort vid = 0, pid = 0;
                string? serial = null;
                var match = device.UsbDeviceInstanceId == null ? null : UsbInstanceId.Match(device.UsbDeviceInstanceId);
                if (match != null && match.Success)
                {
                    vid = Convert.ToUInt16(match.Groups["vid"].Value, 16);
                    pid = Convert.ToUInt16(match.Groups["pid"].Value, 16);
                    var tail = match.Groups["serial"].Value;
                    if (!GeneratedId.IsMatch(tail)) serial = tail;
                }

                var name = string.IsNullOrWhiteSpace(device.FriendlyName) ? "Video device " + device.Index : device.FriendlyName!.Trim();
                seen.TryGetValue(name, out var count);
                seen[name] = ++count;
                var displayName = count == 1 ? name : name + " #" + count;

                result.Add(new UvcDeviceInfo(name, displayName, device.Index, device.DevicePath, device.UsbDeviceInstanceId, serial, vid, pid));
            }
            return result;
        }

        /// <summary>
        /// Selects a camera by serial number and/or name (both case-insensitive):
        /// <list type="bullet">
        /// <item>neither set: the first camera;</item>
        /// <item>only <paramref name="deviceName"/>: as <see cref="Find(string, IReadOnlyList{UvcDeviceInfo})"/>;</item>
        /// <item><paramref name="serialNumber"/> set: the one camera with that serial; when <paramref name="deviceName"/>
        /// is also set, the camera's <see cref="UvcDeviceInfo.Name"/> (or display name) must match it.</item>
        /// </list>
        /// Throws when no camera matches, when several share the serial, or when the name check fails.
        /// </summary>
        public static UvcDeviceInfo Select(string? deviceName, string? serialNumber, IReadOnlyList<UvcDeviceInfo> devices)
        {
            if (string.IsNullOrWhiteSpace(serialNumber))
                return Find(deviceName, devices);

            var serial = serialNumber!.Trim();
            var matches = devices.Where(d => string.Equals(d.SerialNumber, serial, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
                throw new InvalidOperationException($"No camera with serial number '{serial}' is connected.");
            if (matches.Count > 1)
                throw new InvalidOperationException(
                    $"{matches.Count} cameras share serial number '{serial}', so it cannot tell them apart. Select them by DeviceName, or give each a unique serial.");

            var device = matches[0];
            if (!string.IsNullOrWhiteSpace(deviceName))
            {
                var name = deviceName!.Trim();
                if (!string.Equals(device.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(device.DisplayName, name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"The camera with serial number '{serial}' is '{device.Name}', not '{name}'.");
            }
            return device;
        }

        /// <summary>
        /// Finds the camera whose <see cref="UvcDeviceInfo.DisplayName"/> matches (case-insensitive). An empty name
        /// selects the first camera. Throws when no camera matches.
        /// </summary>
        public static UvcDeviceInfo Find(string? deviceName, IReadOnlyList<UvcDeviceInfo> devices)
        {
            if (devices.Count == 0)
                throw new InvalidOperationException("No camera is connected.");
            if (string.IsNullOrWhiteSpace(deviceName))
                return devices[0];

            var match = devices.FirstOrDefault(d => string.Equals(d.DisplayName, deviceName!.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match == null)
                throw new InvalidOperationException(
                    $"No camera named '{deviceName}' is connected. Connected: {string.Join(", ", devices.Select(d => d.DisplayName))}.");
            return match;
        }
    }
}
