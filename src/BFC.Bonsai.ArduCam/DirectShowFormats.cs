using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>A video mode a camera offers: pixel format (FOURCC) and frame size.</summary>
    public sealed class VideoFormat
    {
        /// <summary>Initializes a new instance of the <see cref="VideoFormat"/> class.</summary>
        public VideoFormat(string pixelFormat, int width, int height, double maxFrameRate = 0)
        {
            PixelFormat = pixelFormat;
            Width = width;
            Height = height;
            MaxFrameRate = maxFrameRate;
        }

        /// <summary>Gets the highest frame rate the camera reports for this mode, or 0 if unknown.</summary>
        public double MaxFrameRate { get; }

        /// <summary>Gets the four-character pixel format code, e.g. MJPG or YUY2.</summary>
        public string PixelFormat { get; }

        /// <summary>Gets the frame width in pixels.</summary>
        public int Width { get; }

        /// <summary>Gets the frame height in pixels.</summary>
        public int Height { get; }
    }

    /// <summary>
    /// Lists the video modes a DirectShow capture device supports, without opening a stream.
    /// </summary>
    static class DirectShowFormats
    {
        [ComImport, Guid("C6E13340-30AC-11D0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAMStreamConfig
        {
            [PreserveSig] int SetFormat(IntPtr mediaType);
            [PreserveSig] int GetFormat(out IntPtr mediaType);
            [PreserveSig] int GetNumberOfCapabilities(out int count, out int size);
            [PreserveSig] int GetStreamCaps(int index, out IntPtr mediaType, IntPtr caps);
        }

        [ComImport, Guid("56A86892-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumPins
        {
            [PreserveSig] int Next(int count, [MarshalAs(UnmanagedType.Interface)] out object? pin, out int fetched);
        }

        // IPersist + IMediaFilter + IBaseFilter, declared only as far as EnumPins.
        [ComImport, Guid("56A86895-0AD4-11CE-B03A-0020AF0BA770"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IBaseFilter
        {
            [PreserveSig] int GetClassID(out Guid classId);
            [PreserveSig] int Stop();
            [PreserveSig] int Pause();
            [PreserveSig] int Run(long start);
            [PreserveSig] int GetState(int timeout, out int state);
            [PreserveSig] int SetSyncSource(IntPtr clock);
            [PreserveSig] int GetSyncSource(out IntPtr clock);
            [PreserveSig] int EnumPins([MarshalAs(UnmanagedType.Interface)] out IEnumPins? pins);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct AmMediaType
        {
            public Guid MajorType;
            public Guid SubType;
            public int FixedSizeSamples;
            public int TemporalCompression;
            public uint SampleSize;
            public Guid FormatType;
            public IntPtr Unknown;
            public uint FormatSize;
            public IntPtr Format;
        }

        static readonly Guid FormatVideoInfo = new Guid("05589f80-c356-11ce-bf01-00aa0055595a");
        static readonly Guid FormatVideoInfo2 = new Guid("f72a76a0-eb0a-11d0-ace4-0000c0cc16ba");

        [DllImport("ole32.dll")]
        static extern int CreateBindCtx(int reserved, out IBindCtx ctx);

        [DllImport("ole32.dll", CharSet = CharSet.Unicode)]
        static extern int MkParseDisplayName(IBindCtx ctx, string name, out int eaten, out IMoniker moniker);

        [DllImport("ole32.dll")]
        static extern void CoTaskMemFree(IntPtr ptr);

        /// <summary>Returns every distinct mode offered by the device with the given moniker path.</summary>
        public static IReadOnlyList<VideoFormat> Query(string devicePath)
        {
            var result = new List<VideoFormat>();
            object? filterObject = null;
            try
            {
                CreateBindCtx(0, out var context);
                Marshal.ThrowExceptionForHR(MkParseDisplayName(context, devicePath, out _, out var moniker));
                var iid = typeof(IBaseFilter).GUID;
                moniker.BindToObject(context, null, ref iid, out filterObject);

                var filter = (IBaseFilter)filterObject;
                if (filter.EnumPins(out var pins) != 0 || pins == null) return result;

                while (pins.Next(1, out var pin, out var fetched) == 0 && fetched == 1 && pin != null)
                {
                    try
                    {
                        if (pin is IAMStreamConfig config) ReadCaps(config, result);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(pin);
                    }
                }
                Marshal.ReleaseComObject(pins);
            }
            finally
            {
                if (filterObject != null) Marshal.ReleaseComObject(filterObject);
            }

            return result
                .GroupBy(f => (f.PixelFormat, f.Width, f.Height))
                .Select(g => g.OrderByDescending(f => f.MaxFrameRate).First())
                .ToList();
        }

        static void ReadCaps(IAMStreamConfig config, List<VideoFormat> result)
        {
            if (config.GetNumberOfCapabilities(out var count, out var size) != 0) return;
            var caps = Marshal.AllocCoTaskMem(Math.Max(size, 128));
            try
            {
                for (var i = 0; i < count; i++)
                {
                    if (config.GetStreamCaps(i, out var mediaPtr, caps) != 0 || mediaPtr == IntPtr.Zero) continue;
                    try
                    {
                        var media = Marshal.PtrToStructure<AmMediaType>(mediaPtr);
                        var fourCC = FourCC(media.SubType);
                        if (fourCC == null || media.Format == IntPtr.Zero) continue;
                        if (media.FormatType != FormatVideoInfo && media.FormatType != FormatVideoInfo2) continue;

                        // BITMAPINFOHEADER follows rcSource, rcTarget, bitrate, error rate and frame time
                        // (48 bytes) in VIDEOINFOHEADER, and a further 24 bytes in VIDEOINFOHEADER2.
                        var offset = media.FormatType == FormatVideoInfo ? 48 : 72;
                        var width = Marshal.ReadInt32(media.Format, offset + 4);
                        var height = Math.Abs(Marshal.ReadInt32(media.Format, offset + 8));
                        // MinFrameInterval sits at byte 104 of VIDEO_STREAM_CONFIG_CAPS; AvgTimePerFrame at byte 40
                        // of the format block is the fallback. Both are in 100 ns units.
                        var interval = size >= 112 ? Marshal.ReadInt64(caps, 104) : 0;
                        if (interval <= 0) interval = Marshal.ReadInt64(media.Format, 40);
                        var fps = interval > 0 ? Math.Round(1e7 / interval, 1) : 0;
                        if (width > 0 && height > 0) result.Add(new VideoFormat(fourCC, width, height, fps));
                    }
                    finally
                    {
                        if (media_FormatPtr(mediaPtr) != IntPtr.Zero) CoTaskMemFree(media_FormatPtr(mediaPtr));
                        CoTaskMemFree(mediaPtr);
                    }
                }
            }
            finally
            {
                Marshal.FreeCoTaskMem(caps);
            }
        }

        static IntPtr media_FormatPtr(IntPtr mediaPtr) => Marshal.PtrToStructure<AmMediaType>(mediaPtr).Format;

        /// <summary>The subtype GUID of a FOURCC format starts with the four characters; anything else is not one.</summary>
        internal static string? FourCC(Guid subType)
        {
            var bytes = subType.ToByteArray();
            for (var i = 0; i < 4; i++)
            {
                var c = bytes[i];
                if (c < 0x20 || c > 0x7E) return null;
            }
            // Check the rest of the GUID is the standard FOURCC base (0000-0010-8000-00AA00389B71).
            var tail = new Guid("00000000-0000-0010-8000-00aa00389b71").ToByteArray();
            for (var i = 4; i < 16; i++)
                if (bytes[i] != tail[i]) return null;
            return new string(new[] { (char)bytes[0], (char)bytes[1], (char)bytes[2], (char)bytes[3] });
        }
    }
}
