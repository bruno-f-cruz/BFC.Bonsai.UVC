using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Enumerates DirectShow video input devices and resolves the PnP instance id of their owning USB device.
    /// </summary>
    public sealed class DirectShowPnpEnumerator : IDeviceEnumerator
    {
        static readonly Guid SystemDeviceEnum = new Guid("62BE5D10-60EB-11d0-BD3B-00A0C911CE86");
        static readonly Guid VideoInputDeviceCategory = new Guid("860BB310-5D01-11d0-BD3B-00A0C911CE86");

        [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ICreateDevEnum
        {
            [PreserveSig] int CreateClassEnumerator(ref Guid clsidDeviceClass, out IEnumMoniker? enumMoniker, int flags);
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Locate_DevNodeW(out int devInst, string deviceId, int flags);

        [DllImport("cfgmgr32.dll")]
        static extern int CM_Get_Parent(out int parent, int devInst, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_IDW(int devInst, StringBuilder buffer, int bufferLen, int flags);

        /// <inheritdoc/>
        public IReadOnlyList<RawVideoDevice> Enumerate()
        {
            var result = new List<RawVideoDevice>();
            var enumerator = (ICreateDevEnum)Activator.CreateInstance(Type.GetTypeFromCLSID(SystemDeviceEnum))!;
            var category = VideoInputDeviceCategory;
            // S_FALSE (1) with a null enumerator means the category is empty.
            if (enumerator.CreateClassEnumerator(ref category, out var monikers, 0) != 0 || monikers == null)
                return result;

            var buffer = new IMoniker[1];
            var index = 0;
            while (monikers.Next(1, buffer, IntPtr.Zero) == 0)
            {
                string path;
                try { buffer[0].GetDisplayName(null, null, out path); }
                finally { Marshal.ReleaseComObject(buffer[0]); }
                result.Add(new RawVideoDevice(index++, path, ResolveUsbDeviceInstanceId(path)));
            }
            Marshal.ReleaseComObject(monikers);
            return result;
        }

        /// <summary>
        /// Converts a DirectShow moniker string such as
        /// @device:pnp:\\?\usb#vid_0c45&amp;pid_6366&amp;mi_00#7&amp;183af011&amp;0&amp;0000#{guid}\global
        /// to the PnP instance id USB\VID_0C45&amp;PID_6366&amp;MI_00\7&amp;183AF011&amp;0&amp;0000.
        /// </summary>
        internal static string? PathToInstanceId(string devicePath)
        {
            var start = devicePath.IndexOf(@"\\?\", StringComparison.Ordinal);
            if (start < 0) return null;
            var parts = devicePath.Substring(start + 4).Split('#');
            if (parts.Length < 3) return null;
            return (parts[0] + "\\" + parts[1] + "\\" + parts[2]).ToUpperInvariant();
        }

        static string? ResolveUsbDeviceInstanceId(string devicePath)
        {
            var instanceId = PathToInstanceId(devicePath);
            if (instanceId == null || !instanceId.StartsWith(@"USB\", StringComparison.Ordinal)) return null;

            // Composite devices expose each function as USB\VID&PID&MI_xx\hash; the serial lives on the parent.
            if (instanceId.IndexOf("&MI_", StringComparison.Ordinal) < 0) return instanceId;

            if (CM_Locate_DevNodeW(out var devInst, instanceId, 0) != 0) return null;
            if (CM_Get_Parent(out var parent, devInst, 0) != 0) return null;
            var sb = new StringBuilder(260);
            return CM_Get_Device_IDW(parent, sb, sb.Capacity, 0) == 0 ? sb.ToString() : null;
        }
    }
}
