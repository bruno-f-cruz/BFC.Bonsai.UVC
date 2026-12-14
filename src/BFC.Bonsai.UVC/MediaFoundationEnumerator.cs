using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Enumerates the video capture devices Media Foundation offers and resolves the PnP instance id of their
    /// owning USB device.
    /// </summary>
    public sealed class MediaFoundationEnumerator : IDeviceEnumerator
    {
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
            MF.Check(MF.MFStartup(MF.Version, 0));
            try
            {
                MF.Check(MF.MFCreateAttributes(out var filter, 1));
                var typeKey = MF.DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
                var vidcap = MF.DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
                MF.Check(filter.SetGUID(ref typeKey, ref vidcap));
                MF.Check(MF.MFEnumDeviceSources(filter, out var array, out var count));
                Marshal.ReleaseComObject(filter);
                try
                {
                    for (var i = 0; i < count; i++)
                    {
                        var pointer = Marshal.ReadIntPtr(array, i * IntPtr.Size);
                        var activate = Marshal.GetObjectForIUnknown(pointer);
                        Marshal.Release(pointer);
                        try
                        {
                            var link = MF.GetString(activate, MF.DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK);
                            if (link == null) continue;
                            var name = MF.GetString(activate, MF.DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME);
                            result.Add(new RawVideoDevice(result.Count, link, ResolveUsbDeviceInstanceId(link), name));
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(activate);
                        }
                    }
                }
                finally
                {
                    MF.CoTaskMemFree(array);
                }
            }
            finally
            {
                MF.MFShutdown();
            }
            return result;
        }

        /// <summary>
        /// Converts a device symbolic link such as
        /// \\?\usb#vid_0c45&amp;pid_6366&amp;mi_00#7&amp;183af011&amp;0&amp;0000#{guid}\global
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
