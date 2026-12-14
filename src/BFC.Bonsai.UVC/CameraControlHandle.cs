using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Reads and writes the controls of a camera through the interfaces its Media Foundation source exposes:
    /// IAMVideoProcAmp and IAMCameraControl for the standard UVC controls, IKsControl for the rest (power line
    /// frequency, extension units). The usbvideo.sys driver turns each call into a UVC control request.
    /// </summary>
    sealed class ControlHandle : IDisposable
    {
        [ComImport, Guid("C6E13360-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAMVideoProcAmp
        {
            [PreserveSig] int GetRange(int property, out int min, out int max, out int step, out int defaultValue, out int flags);
            [PreserveSig] int Set(int property, int value, int flags);
            [PreserveSig] int Get(int property, out int value, out int flags);
        }

        [ComImport, Guid("C6E13370-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAMCameraControl
        {
            [PreserveSig] int GetRange(int property, out int min, out int max, out int step, out int defaultValue, out int flags);
            [PreserveSig] int Set(int property, int value, int flags);
            [PreserveSig] int Get(int property, out int value, out int flags);
        }

        [ComImport, Guid("28F54685-06FD-11D2-B27A-00A0C9223196"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IKsControl
        {
            [PreserveSig] int KsProperty(IntPtr property, int propertyLength, IntPtr propertyData, int dataLength, out int bytesReturned);
            [PreserveSig] int KsMethod(IntPtr method, int methodLength, IntPtr methodData, int dataLength, out int bytesReturned);
            [PreserveSig] int KsEvent(IntPtr evt, int eventLength, IntPtr eventData, int dataLength, out int bytesReturned);
        }

        [ComImport, Guid("720D4AC0-7533-11D0-A5D6-28DB04C10000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IKsTopologyInfo
        {
            [PreserveSig] int get_NumCategories(out int count);
            [PreserveSig] int get_Category(int index, out Guid category);
            [PreserveSig] int get_NumConnections(out int count);
            [PreserveSig] int get_ConnectionInfo(int index, IntPtr connection);
            [PreserveSig] int get_NodeName(int node, IntPtr name, int bufferSize, out int nameLength);
            [PreserveSig] int get_NumNodes(out int count);
            [PreserveSig] int get_NodeType(int node, out Guid nodeType);
            [PreserveSig] int CreateNodeInstance(int node, ref Guid iid, out IntPtr instance);
        }

        const int FlagAuto = 1;
        const int FlagManual = 2;

        const int KsGet = 0x1;
        const int KsSet = 0x2;
        const int KsBasicSupport = 0x200;
        const int KsTopology = 0x10000000;
        const int ErrorMoreData = unchecked((int)0x800700EA);
        const int ErrorInsufficientBuffer = unchecked((int)0x8007007A);

        // KSPROPERTY is { GUID Set; ULONG Id; ULONG Flags } = 24 bytes, in a union with a LONGLONG, so structs that
        // start with it are 8-byte aligned. KSPROPERTY_VIDEOPROCAMP_S adds { LONG Value; ULONG Flags; ULONG
        // Capabilities } (36 bytes, padded to 40), and KSP_NODE adds { ULONG NodeId; ULONG Reserved } (32 bytes).
        const int KsPropertySize = 24;
        const int VideoProcAmpSize = 40;
        const int NodePropertySize = 32;

        static readonly Guid VideoProcAmpSet = new Guid("C6E13360-30AC-11D0-A18C-00A0C9118956");
        static readonly Guid DevSpecificNode = new Guid("941C7AC0-C559-11D0-8A2B-00A0C9255AC1");

        readonly Dictionary<Guid, int> extensionNodes = new Dictionary<Guid, int>();
        object? filter;

        /// <summary>Wraps the camera's media source. The source stays owned by the caller.</summary>
        public ControlHandle(object source)
        {
            filter = source;
        }

        IAMVideoProcAmp? ProcAmp => filter as IAMVideoProcAmp;
        IAMCameraControl? CameraControl => filter as IAMCameraControl;
        IKsControl? KsControl => filter as IKsControl;

        public IReadOnlyDictionary<string, ControlRange> ReadRanges()
        {
            var result = new Dictionary<string, ControlRange>();
            foreach (var control in CameraControls.All)
            {
                var range = control.Interface == ControlInterface.KsVideoProcAmp ? ReadKsRange(control.PropertyId) : ReadRange(control);
                if (range != null) result[control.Name] = range;
            }
            return result;
        }

        ControlRange? ReadRange(CameraControlDescriptor control)
        {
            int hr, min, max, step, def, flags, value, valueFlags, readHr;
            if (control.Interface == ControlInterface.CameraControl)
            {
                var cameraControl = CameraControl;
                if (cameraControl == null) return null;
                hr = cameraControl.GetRange(control.PropertyId, out min, out max, out step, out def, out flags);
                if (hr != 0) return null;
                readHr = cameraControl.Get(control.PropertyId, out value, out valueFlags);
            }
            else
            {
                var procAmp = ProcAmp;
                if (procAmp == null) return null;
                hr = procAmp.GetRange(control.PropertyId, out min, out max, out step, out def, out flags);
                if (hr != 0) return null;
                readHr = procAmp.Get(control.PropertyId, out value, out valueFlags);
            }

            // Read the value the camera holds now: UVC cameras keep control values across sessions.
            var supportsAuto = (flags & FlagAuto) != 0;
            return readHr == 0
                ? new ControlRange(min, max, step, def, supportsAuto, value, supportsAuto ? (valueFlags & FlagAuto) != 0 : (bool?)null)
                : new ControlRange(min, max, step, def, supportsAuto);
        }

        ControlRange? ReadKsRange(int id)
        {
            var ks = KsControl;
            if (ks == null) return null;
            int? current = KsGetVideoProcAmp(ks, id);
            if (!current.HasValue) return null;

            // KSPROPERTY_DESCRIPTION (40 bytes), KSPROPERTY_MEMBERSHEADER (16 bytes), then
            // KSPROPERTY_STEPPING_LONG { SteppingDelta; Reserved; Min; Max }.
            int min = 0, max = 3, step = 1;
            var request = Marshal.AllocCoTaskMem(VideoProcAmpSize);
            var data = Marshal.AllocCoTaskMem(256);
            try
            {
                WriteProperty(request, VideoProcAmpSet, id, KsBasicSupport);
                if (ks.KsProperty(request, VideoProcAmpSize, data, 256, out var returned) == 0 && returned >= 72)
                {
                    var membersFlags = Marshal.ReadInt32(data, 40);
                    if (membersFlags == 1 || membersFlags == 2)
                    {
                        step = Math.Max(1, Marshal.ReadInt32(data, 56));
                        min = Marshal.ReadInt32(data, 64);
                        max = Marshal.ReadInt32(data, 68);
                    }
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(request);
                Marshal.FreeCoTaskMem(data);
            }

            return min <= max ? new ControlRange(min, max, step, current.Value, false, current.Value) : null;
        }

        static int? KsGetVideoProcAmp(IKsControl ks, int id)
        {
            var request = Marshal.AllocCoTaskMem(VideoProcAmpSize);
            var data = Marshal.AllocCoTaskMem(VideoProcAmpSize);
            try
            {
                WriteProperty(request, VideoProcAmpSet, id, KsGet);
                Zero(request, KsPropertySize, VideoProcAmpSize);
                Zero(data, 0, VideoProcAmpSize);
                var hr = ks.KsProperty(request, VideoProcAmpSize, data, VideoProcAmpSize, out _);
                return hr == 0 ? Marshal.ReadInt32(data, 24) : (int?)null;
            }
            finally
            {
                Marshal.FreeCoTaskMem(request);
                Marshal.FreeCoTaskMem(data);
            }
        }

        public void Set(CameraControlDescriptor control, int value, bool auto)
        {
            var flags = auto ? FlagAuto : FlagManual;
            int hr;
            switch (control.Interface)
            {
                case ControlInterface.CameraControl:
                    hr = CameraControl?.Set(control.PropertyId, value, flags) ?? 0;
                    break;
                case ControlInterface.VideoProcAmp:
                    hr = ProcAmp?.Set(control.PropertyId, value, flags) ?? 0;
                    break;
                default:
                    hr = KsSetVideoProcAmp(control.PropertyId, value, flags);
                    break;
            }
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        }

        int KsSetVideoProcAmp(int id, int value, int flags)
        {
            var ks = KsControl;
            if (ks == null) return 0;
            var request = Marshal.AllocCoTaskMem(VideoProcAmpSize);
            try
            {
                WriteProperty(request, VideoProcAmpSet, id, KsSet);
                Marshal.WriteInt32(request, 24, value);
                Marshal.WriteInt32(request, 28, flags);
                Marshal.WriteInt32(request, 32, 0);
                return ks.KsProperty(request, VideoProcAmpSize, request, VideoProcAmpSize, out _);
            }
            finally
            {
                Marshal.FreeCoTaskMem(request);
            }
        }

        public byte[] GetExtensionUnit(Guid unit, int selector)
        {
            var ks = KsControl ?? throw new NotSupportedException("The camera does not expose IKsControl.");
            var node = FindExtensionNode(ks, unit, selector);
            var length = ExtensionUnitLength(ks, unit, selector, node)
                ?? throw new InvalidOperationException($"Extension unit {unit} does not report control {selector}.");

            var request = Marshal.AllocCoTaskMem(NodePropertySize);
            var data = Marshal.AllocCoTaskMem(Math.Max(1, length));
            try
            {
                WriteNodeProperty(request, unit, selector, KsGet | KsTopology, node);
                var hr = ks.KsProperty(request, NodePropertySize, data, length, out var returned);
                Marshal.ThrowExceptionForHR(hr);
                var result = new byte[returned];
                Marshal.Copy(data, result, 0, returned);
                return result;
            }
            finally
            {
                Marshal.FreeCoTaskMem(request);
                Marshal.FreeCoTaskMem(data);
            }
        }

        public void SetExtensionUnit(Guid unit, int selector, byte[] value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            var ks = KsControl ?? throw new NotSupportedException("The camera does not expose IKsControl.");
            var node = FindExtensionNode(ks, unit, selector);

            var request = Marshal.AllocCoTaskMem(NodePropertySize);
            var data = Marshal.AllocCoTaskMem(Math.Max(1, value.Length));
            try
            {
                WriteNodeProperty(request, unit, selector, KsSet | KsTopology, node);
                Marshal.Copy(value, 0, data, value.Length);
                Marshal.ThrowExceptionForHR(ks.KsProperty(request, NodePropertySize, data, value.Length, out _));
            }
            finally
            {
                Marshal.FreeCoTaskMem(request);
                Marshal.FreeCoTaskMem(data);
            }
        }

        /// <summary>
        /// The UVC driver exposes each extension unit as a device-specific topology node, and only the node of the
        /// matching unit answers requests for its GUID, so try each until one does.
        /// </summary>
        int FindExtensionNode(IKsControl ks, Guid unit, int selector)
        {
            if (extensionNodes.TryGetValue(unit, out var cached)) return cached;
            if (filter is IKsTopologyInfo topology && topology.get_NumNodes(out var count) == 0)
            {
                for (var node = 0; node < count; node++)
                {
                    if (topology.get_NodeType(node, out var type) != 0 || type != DevSpecificNode) continue;
                    if (ExtensionUnitLength(ks, unit, selector, node).HasValue)
                    {
                        extensionNodes[unit] = node;
                        return node;
                    }
                }
            }
            throw new InvalidOperationException($"The camera has no extension unit {unit} with control {selector}.");
        }

        static int? ExtensionUnitLength(IKsControl ks, Guid unit, int selector, int node)
        {
            var request = Marshal.AllocCoTaskMem(NodePropertySize);
            try
            {
                WriteNodeProperty(request, unit, selector, KsGet | KsTopology, node);
                var hr = ks.KsProperty(request, NodePropertySize, IntPtr.Zero, 0, out var returned);
                return (hr == 0 || hr == ErrorMoreData || hr == ErrorInsufficientBuffer) && returned > 0 ? returned : (int?)null;
            }
            finally
            {
                Marshal.FreeCoTaskMem(request);
            }
        }

        static void WriteProperty(IntPtr buffer, Guid set, int id, int flags)
        {
            Marshal.Copy(set.ToByteArray(), 0, buffer, 16);
            Marshal.WriteInt32(buffer, 16, id);
            Marshal.WriteInt32(buffer, 20, flags);
        }

        static void WriteNodeProperty(IntPtr buffer, Guid set, int id, int flags, int node)
        {
            WriteProperty(buffer, set, id, flags);
            Marshal.WriteInt32(buffer, 24, node);
            Marshal.WriteInt32(buffer, 28, 0);
        }

        static void Zero(IntPtr buffer, int from, int to)
        {
            for (var i = from; i < to; i++) Marshal.WriteByte(buffer, i, 0);
        }

        public void Dispose()
        {
            // The source belongs to the caller, which shuts it down.
            filter = null;
        }
    }
}
