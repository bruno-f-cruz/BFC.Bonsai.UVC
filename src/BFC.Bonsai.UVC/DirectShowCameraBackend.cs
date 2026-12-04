using System.Linq;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using OpenCV.Net;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Creates <see cref="DirectShowCameraBackend"/> instances.
    /// </summary>
    public sealed class DirectShowCameraBackendFactory : ICameraBackendFactory
    {
        /// <inheritdoc/>
        public ICameraBackend Open(UvcDeviceInfo device) => new DirectShowCameraBackend(device);
    }

    /// <summary>
    /// Captures frames through OpenCV and sets camera controls through the DirectShow
    /// IAMVideoProcAmp / IAMCameraControl interfaces on a second handle of the same device.
    /// </summary>
    sealed class DirectShowCameraBackend : ICameraBackend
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

        const int FlagAuto = 1;
        const int FlagManual = 2;

        // Setting name -> (is camera control, DirectShow property id)
        static readonly Dictionary<string, (bool Camera, int Id)> Properties = new Dictionary<string, (bool, int)>
        {
            [SettingNames.Brightness] = (false, 0),
            [SettingNames.Contrast] = (false, 1),
            [SettingNames.Hue] = (false, 2),
            [SettingNames.Saturation] = (false, 3),
            [SettingNames.Sharpness] = (false, 4),
            [SettingNames.Gamma] = (false, 5),
            [SettingNames.WhiteBalance] = (false, 7),
            [SettingNames.BacklightCompensation] = (false, 8),
            [SettingNames.Gain] = (false, 9),
            [SettingNames.Exposure] = (true, 4),
            [SettingNames.Focus] = (true, 6),
        };

        [DllImport("ole32.dll")]
        static extern int CreateBindCtx(int reserved, out IBindCtx ctx);

        [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
        static extern int MkParseDisplayName(IBindCtx ctx, string name, out int eaten, out IMoniker moniker);

        readonly int cameraIndex;
        readonly string devicePath;
        object? filter;
        IAMVideoProcAmp? procAmp;
        IAMCameraControl? cameraControl;
        Capture? capture;

        public DirectShowCameraBackend(UvcDeviceInfo device)
        {
            cameraIndex = device.DirectShowIndex;
            capture = Capture.CreateCameraCapture(cameraIndex);
            if (capture == null)
                throw new InvalidOperationException($"Could not open camera '{device.Serial}' (DirectShow index {cameraIndex}).");

            devicePath = device.DevicePath;
            BindControls();
            Ranges = ReadRanges();
            try { Modes = DirectShowFormats.Query(device.DevicePath); }
            catch (Exception) { Modes = new VideoFormat[0]; }
        }

        public IReadOnlyList<VideoFormat> Modes { get; }

        public IReadOnlyDictionary<string, ControlRange> Ranges { get; }

        public IplImage? QueryFrame() => capture?.QueryFrame();

        public void SetControl(string name, int value, bool auto)
        {
            if (!Properties.TryGetValue(name, out var property)) return;
            var flags = auto ? FlagAuto : FlagManual;
            var hr = property.Camera
                ? cameraControl?.Set(property.Id, value, flags) ?? 0
                : procAmp?.Set(property.Id, value, flags) ?? 0;
            if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        }

        public void ConfigureStream(int? width, int? height, int? frameRate, string? pixelFormat)
        {
            // Set the mode on the open capture: OpenCV restarts the DirectShow graph itself. Disposing and reopening
            // the capture instead leaves the new one delivering no frames.
            var current = capture ?? throw new InvalidOperationException("The camera is not open.");

            // A second open handle on the device blocks OpenCV from restarting the stream in the new mode,
            // so release the control handle while the mode changes.
            ReleaseControls();
            try
            {
                // OpenCV only restarts the graph when the size changes, so a format change at the current size would
                // be ignored. Go through another size of the requested format first.
                if (pixelFormat != null && width.HasValue && height.HasValue &&
                    (int)current.GetProperty(CaptureProperty.FrameWidth) == width.Value &&
                    (int)current.GetProperty(CaptureProperty.FrameHeight) == height.Value)
                {
                    var other = Modes.Where(m => m.PixelFormat == pixelFormat && (m.Width != width || m.Height != height))
                        .OrderBy(m => Math.Abs(m.Width * m.Height - width.Value * height.Value)).FirstOrDefault();
                    if (other != null) Apply(current, other.Width, other.Height, null, pixelFormat);
                }
                Apply(current, width, height, frameRate, pixelFormat);
            }
            finally
            {
                BindControls();
            }
        }

        static void Apply(Capture current, int? width, int? height, int? frameRate, string? pixelFormat)
        {
            if (pixelFormat != null && pixelFormat.Length == 4)
            {
                var fourCC = pixelFormat[0] | (pixelFormat[1] << 8) | (pixelFormat[2] << 16) | (pixelFormat[3] << 24);
                current.SetProperty(CaptureProperty.FourCC, fourCC);
            }
            if (width.HasValue) current.SetProperty(CaptureProperty.FrameWidth, width.Value);
            if (height.HasValue) current.SetProperty(CaptureProperty.FrameHeight, height.Value);

            // Not setting the frame rate on purpose: every mode offered runs at its maximum rate by default, and
            // setting it makes OpenCV restart the stream a second time (about 1.5 s on the Arducam).
        }

        IReadOnlyDictionary<string, ControlRange> ReadRanges() => ReadRanges(procAmp, cameraControl);

        /// <summary>Reads the control ranges of a device without streaming from it.</summary>
        internal static IReadOnlyDictionary<string, ControlRange> ReadRanges(string devicePath)
        {
            var handle = BindFilter(devicePath);
            try
            {
                return ReadRanges(handle as IAMVideoProcAmp, handle as IAMCameraControl);
            }
            finally
            {
                Marshal.ReleaseComObject(handle);
            }
        }

        static IReadOnlyDictionary<string, ControlRange> ReadRanges(IAMVideoProcAmp? procAmp, IAMCameraControl? cameraControl)
        {
            var result = new Dictionary<string, ControlRange>();
            foreach (var pair in Properties)
            {
                int hr, min, max, step, def, flags;
                if (pair.Value.Camera)
                {
                    if (cameraControl == null) continue;
                    hr = cameraControl.GetRange(pair.Value.Id, out min, out max, out step, out def, out flags);
                }
                else
                {
                    if (procAmp == null) continue;
                    hr = procAmp.GetRange(pair.Value.Id, out min, out max, out step, out def, out flags);
                }

                if (hr != 0) continue;

                // Read the value the camera holds now: UVC cameras keep control values across sessions.
                int value, valueFlags;
                var readHr = pair.Value.Camera
                    ? cameraControl!.Get(pair.Value.Id, out value, out valueFlags)
                    : procAmp!.Get(pair.Value.Id, out value, out valueFlags);
                var supportsAuto = (flags & FlagAuto) != 0;
                result[pair.Key] = readHr == 0
                    ? new ControlRange(min, max, step, def, supportsAuto, value, supportsAuto ? (valueFlags & FlagAuto) != 0 : (bool?)null)
                    : new ControlRange(min, max, step, def, supportsAuto);
            }
            return result;
        }

        static object BindFilter(string monikerString)
        {
            CreateBindCtx(0, out var context);
            Marshal.ThrowExceptionForHR(MkParseDisplayName(context, monikerString, out _, out var moniker));
            var iid = new Guid("56a86895-0ad4-11ce-b03a-0020af0ba770"); // IBaseFilter
            moniker.BindToObject(context, null, ref iid, out var filter);
            return filter;
        }

        void BindControls()
        {
            filter = BindFilter(devicePath);
            procAmp = filter as IAMVideoProcAmp;
            cameraControl = filter as IAMCameraControl;
        }

        void ReleaseControls()
        {
            procAmp = null;
            cameraControl = null;
            if (filter != null) Marshal.ReleaseComObject(filter);
            filter = null;
        }

        public void Dispose()
        {
            capture?.Dispose();
            capture = null;
            ReleaseControls();
        }
    }
}
