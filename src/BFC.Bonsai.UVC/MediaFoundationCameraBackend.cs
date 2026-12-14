using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using OpenCV.Net;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Creates <see cref="MediaFoundationCameraBackend"/> instances.
    /// </summary>
    public sealed class MediaFoundationCameraBackendFactory : ICameraBackendFactory
    {
        /// <inheritdoc/>
        public ICameraBackend Open(UvcDeviceInfo device) => new MediaFoundationCameraBackend(device);
    }

    /// <summary>
    /// Reads frames and their timestamps through a Media Foundation source reader, and sets camera controls through
    /// the control interfaces of the same media source.
    /// </summary>
    sealed class MediaFoundationCameraBackend : ICameraBackend
    {
        const int ReaderCurrentMediaTypeChanged = 0x20; // MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED
        const int NoMoreTypes = unchecked((int)0xC00D36B9); // MF_E_NO_MORE_TYPES
        const int MetadataIdUsbVideoHeader = 2;

        static readonly Guid MediaSourceIid = new Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66");
        static readonly Guid AttributesIid = new Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3");

        readonly string devicePath;
        readonly string displayName;
        IMFMediaSource? source;
        IMFSourceReaderEx? reader;
        ControlHandle? controls;
        bool started;
        int width, height, stride;

        public MediaFoundationCameraBackend(UvcDeviceInfo device)
        {
            devicePath = device.DevicePath;
            displayName = device.DisplayName;
            MF.Check(MF.MFStartup(MF.Version, 0));
            started = true;
            try
            {
                try { source = MF.CreateVideoSource(device.DevicePath); }
                catch (Exception ex) { throw new InvalidOperationException($"Could not open camera '{displayName}': {ex.Message}", ex); }

                reader = CreateReader(source, advancedProcessing: true);
                SetOutputType();

                controls = new ControlHandle(source);
                Ranges = controls.ReadRanges();
                Modes = ModesOf(Reader);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public IReadOnlyList<VideoFormat> Modes { get; } = new VideoFormat[0];

        public IReadOnlyDictionary<string, ControlRange> Ranges { get; } = new Dictionary<string, ControlRange>();

        static IMFSourceReaderEx CreateReader(IMFMediaSource source, bool advancedProcessing)
        {
            MF.Check(MF.MFCreateAttributes(out var attributes, 1));
            try
            {
                var key = MF.SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING;
                MF.Check(attributes.SetUINT32(ref key, advancedProcessing ? 1 : 0));
                MF.Check(MF.MFCreateSourceReaderFromMediaSource(source, attributes, out var reader));
                return reader;
            }
            finally
            {
                Marshal.ReleaseComObject(attributes);
            }
        }

        /// <summary>Lists the modes a camera sends natively, without streaming from it; empty if it cannot be opened.</summary>
        internal static IReadOnlyList<VideoFormat> QueryModes(string devicePath)
        {
            try
            {
                return MF.WithVideoSource(devicePath, source =>
                {
                    var reader = CreateReader(source, advancedProcessing: false);
                    try { return ModesOf(reader); }
                    finally { Marshal.ReleaseComObject(reader); }
                });
            }
            catch (Exception) { return new VideoFormat[0]; }
        }

        /// <summary>Reads the control ranges and current values of a camera without streaming from it.</summary>
        internal static IReadOnlyDictionary<string, ControlRange> QueryRanges(string devicePath)
        {
            try
            {
                return MF.WithVideoSource(devicePath, source =>
                {
                    using (var handle = new ControlHandle(source))
                        return handle.ReadRanges();
                });
            }
            catch (Exception) { return new Dictionary<string, ControlRange>(); }
        }

        /// <summary>Merges the native types of each format and size into one mode spanning all their rates.</summary>
        static IReadOnlyList<VideoFormat> ModesOf(IMFSourceReaderEx reader)
        {
            var types = NativeTypes(reader);
            try
            {
                return types
                    .GroupBy(t => (t.PixelFormat, t.Width, t.Height))
                    .Select(g => new VideoFormat(g.Key.PixelFormat, g.Key.Width, g.Key.Height,
                        g.Max(t => Math.Max(t.FrameRate, t.MaxFrameRate)),
                        g.Select(t => t.MinFrameRate > 0 ? t.MinFrameRate : t.FrameRate).Where(r => r > 0).DefaultIfEmpty(0).Min()))
                    .ToList();
            }
            finally
            {
                foreach (var type in types) Marshal.ReleaseComObject(type.Type);
            }
        }

        IMFSourceReaderEx Reader => reader ?? throw new InvalidOperationException("The camera is not open.");

        /// <summary>
        /// Asks the reader to decode and convert whatever the camera sends to 32-bit BGR(A), at the size and rate of
        /// the camera's current native type: with advanced video processing on, the reader would otherwise keep
        /// scaling to the size of the previous output type.
        /// </summary>
        void SetOutputType()
        {
            long? size = null, rate = null;
            if (Reader.GetNativeMediaType(MF.FirstVideoStream, MF.CurrentTypeIndex, out var current) == 0)
            {
                size = MF.GetUInt64(current, MF.MT_FRAME_SIZE);
                rate = MF.GetUInt64(current, MF.MT_FRAME_RATE);
                Marshal.ReleaseComObject(current);
            }

            MF.Check(MF.MFCreateMediaType(out var type));
            try
            {
                var attributes = MF.Attributes(type);
                var major = MF.MT_MAJOR_TYPE;
                var video = MF.MediaTypeVideo;
                var subtype = MF.MT_SUBTYPE;
                var rgb32 = MF.VideoFormatRgb32;
                MF.Check(attributes.SetGUID(ref major, ref video));
                MF.Check(attributes.SetGUID(ref subtype, ref rgb32));
                var sizeKey = MF.MT_FRAME_SIZE;
                var rateKey = MF.MT_FRAME_RATE;
                if (size.HasValue) MF.Check(attributes.SetUINT64(ref sizeKey, size.Value));
                if (rate.HasValue) MF.Check(attributes.SetUINT64(ref rateKey, rate.Value));
                MF.Check(Reader.SetCurrentMediaType(MF.FirstVideoStream, IntPtr.Zero, type));
            }
            finally
            {
                Marshal.ReleaseComObject(type);
            }
            ReadOutputGeometry();
        }

        void ReadOutputGeometry()
        {
            MF.Check(Reader.GetCurrentMediaType(MF.FirstVideoStream, out var type));
            try
            {
                var size = MF.GetUInt64(type, MF.MT_FRAME_SIZE) ?? 0;
                (width, height) = MF.Split(size);
                stride = MF.GetUInt32(type, MF.MT_DEFAULT_STRIDE) ?? width * 4;
            }
            finally
            {
                Marshal.ReleaseComObject(type);
            }
        }

        public UvcDataFrame? QueryFrame()
        {
            var hr = Reader.ReadSample(MF.FirstVideoStream, 0, out _, out var flags, out var time, out var sample);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            if ((flags & MF.ReaderError) != 0) throw new InvalidOperationException($"Camera '{displayName}' reported a stream error.");
            if ((flags & MF.ReaderEndOfStream) != 0) throw new InvalidOperationException($"Camera '{displayName}' ended its stream.");
            if ((flags & ReaderCurrentMediaTypeChanged) != 0) ReadOutputGeometry();
            if (sample == null) return null;

            try
            {
                var image = CopyImage(sample);
                if (image == null) return null;
                var discontinuity = (MF.GetUInt32(sample, MF.SampleExtension_Discontinuity) ?? 0) != 0;
                var device = MF.GetUInt64(sample, MF.SampleExtension_DeviceTimestamp);
                var metadata = ReadMetadata(sample);
                ParseUsbVideoHeader(metadata, out var startOfFrame, out var endOfFrame);
                return new UvcDataFrame(image, time, device, discontinuity, startOfFrame, endOfFrame, metadata);
            }
            finally
            {
                // Release the sample now: the camera only has a few buffers and waits for them to come back.
                Marshal.ReleaseComObject(sample);
            }
        }

        IplImage? CopyImage(IMFSample sample)
        {
            if (width <= 0 || height <= 0) return null;
            MF.Check(sample.ConvertToContiguousBuffer(out var buffer));
            try
            {
                IntPtr scan0;
                int pitch;
                var buffer2D = buffer as IMF2DBuffer;
                if (buffer2D != null && buffer2D.Lock2D(out scan0, out pitch) == 0)
                {
                    try { return ToBgr(scan0, pitch); }
                    finally { buffer2D.Unlock2D(); }
                }

                MF.Check(buffer.Lock(out var data, out _, out var length));
                try
                {
                    pitch = stride;
                    if (Math.Abs(pitch) * height > length) return null;
                    // A negative stride means a bottom-up image: the first row is the last one in memory.
                    scan0 = pitch < 0 ? data + (height - 1) * -pitch : data;
                    return ToBgr(scan0, pitch);
                }
                finally
                {
                    buffer.Unlock();
                }
            }
            finally
            {
                Marshal.ReleaseComObject(buffer);
            }
        }

        IplImage ToBgr(IntPtr scan0, int pitch)
        {
            var image = new IplImage(new Size(width, height), IplDepth.U8, 3);
            var lowest = pitch < 0 ? scan0 + (height - 1) * pitch : scan0;
            using (var bgra = new Mat(new Size(width, height), Depth.U8, 4, lowest, Math.Abs(pitch)))
                CV.CvtColor(bgra, image, ColorConversion.Bgra2Bgr);
            if (pitch < 0) CV.Flip(image, null, FlipMode.Vertical);
            return image;
        }

        static byte[]? ReadMetadata(IMFSample sample)
        {
            var key = MF.SampleExtension_CaptureMetadata;
            var iid = AttributesIid;
            if (MF.Attributes(sample).GetUnknown(ref key, ref iid, out var instance) != 0 || instance == null) return null;
            try { return MF.GetBlob(instance, MF.CAPTURE_METADATA_FRAME_RAWSTREAM); }
            finally { Marshal.ReleaseComObject(instance); }
        }

        /// <summary>
        /// Finds the MetadataId_UsbVideoHeader item (KSCAMERA_METADATA_ITEMHEADER followed by KSSTREAM_UVC_METADATA,
        /// two 16-byte KSSTREAM_UVC_METADATATYPE_TIMESTAMP) that the UVC driver puts first in the metadata buffer.
        /// </summary>
        internal static void ParseUsbVideoHeader(byte[]? metadata, out UvcPayloadTimestamp? startOfFrame, out UvcPayloadTimestamp? endOfFrame)
        {
            startOfFrame = endOfFrame = null;
            if (metadata == null) return;
            for (var offset = 0; offset + 8 <= metadata.Length;)
            {
                var id = BitConverter.ToInt32(metadata, offset);
                var size = BitConverter.ToInt32(metadata, offset + 4);
                if (size < 8 || offset + size > metadata.Length) return;
                if (id == MetadataIdUsbVideoHeader && size >= 8 + 32)
                {
                    startOfFrame = Timestamp(metadata, offset + 8);
                    endOfFrame = Timestamp(metadata, offset + 24);
                    return;
                }
                offset += size;
            }
        }

        static UvcPayloadTimestamp Timestamp(byte[] data, int offset) => new UvcPayloadTimestamp(
            BitConverter.ToUInt32(data, offset),
            BitConverter.ToUInt32(data, offset + 4),
            BitConverter.ToUInt16(data, offset + 8) & 0x7FF);

        public void SetControl(string name, int value, bool auto)
        {
            var control = CameraControls.Find(name);
            if (control == null || controls == null) return;
            controls.Set(control, value, auto);
        }

        public byte[] GetExtensionUnitControl(Guid unit, int selector) =>
            (controls ?? throw new InvalidOperationException("The camera is not open.")).GetExtensionUnit(unit, selector);

        public void SetExtensionUnitControl(Guid unit, int selector, byte[] data) =>
            (controls ?? throw new InvalidOperationException("The camera is not open.")).SetExtensionUnit(unit, selector, data);

        public void ConfigureStream(int? width, int? height, int? frameRate, string? pixelFormat)
        {
            if (!width.HasValue && !height.HasValue && !frameRate.HasValue && pixelFormat == null) return;
            var native = NativeTypes(Reader);
            try
            {
                // What is not asked for stays as the camera streams now: setting only a rate must not change the size.
                var current = CurrentNative();
                if (!width.HasValue && !height.HasValue && current.HasValue)
                {
                    width = current.Value.Width;
                    height = current.Value.Height;
                }
                var candidates = native.Where(t =>
                        (pixelFormat == null || string.Equals(t.PixelFormat, pixelFormat, StringComparison.OrdinalIgnoreCase)) &&
                        (!width.HasValue || t.Width == width) && (!height.HasValue || t.Height == height))
                    .ToList();
                if (pixelFormat == null && current.HasValue && candidates.Any(t => t.PixelFormat == current.Value.PixelFormat))
                    candidates = candidates.Where(t => t.PixelFormat == current.Value.PixelFormat).ToList();
                if (candidates.Count == 0)
                    throw new InvalidOperationException($"Camera '{displayName}' has no mode {StreamModes.Format(pixelFormat, width, height, null)}.");

                // Prefer a type listed at exactly the requested rate, then the fastest one (the default rate).
                var chosen = (frameRate.HasValue ? candidates.FirstOrDefault(t => Math.Abs(t.FrameRate - frameRate.Value) < 0.5) : null)
                    ?? candidates.OrderByDescending(t => t.FrameRate).First();
                if (frameRate.HasValue && Math.Abs(chosen.FrameRate - frameRate.Value) >= 0.5)
                {
                    // A type with a rate range accepts any rate within it.
                    var attributes = MF.Attributes(chosen.Type);
                    var key = MF.MT_FRAME_RATE;
                    MF.Check(attributes.SetUINT64(ref key, MF.Pack(frameRate.Value, 1)));
                }

                MF.Check(Reader.SetNativeMediaType(MF.FirstVideoStream, chosen.Type, out _));
                SetOutputType();
            }
            finally
            {
                foreach (var type in native) Marshal.ReleaseComObject(type.Type);
            }
        }

        sealed class NativeType
        {
            public NativeType(IMFMediaType type, string pixelFormat, int width, int height, double frameRate, double minFrameRate, double maxFrameRate)
            {
                MinFrameRate = minFrameRate;
                MaxFrameRate = maxFrameRate;
                Type = type;
                PixelFormat = pixelFormat;
                Width = width;
                Height = height;
                FrameRate = frameRate;
            }

            public IMFMediaType Type { get; }
            public string PixelFormat { get; }
            public int Width { get; }
            public int Height { get; }
            public double FrameRate { get; }
            public double MinFrameRate { get; }
            public double MaxFrameRate { get; }
        }

        (string PixelFormat, int Width, int Height)? CurrentNative()
        {
            if (Reader.GetNativeMediaType(MF.FirstVideoStream, MF.CurrentTypeIndex, out var type) != 0) return null;
            try
            {
                var subtype = MF.GetGuid(type, MF.MT_SUBTYPE);
                var fourCC = subtype.HasValue ? MF.FourCC(subtype.Value) : null;
                var (w, h) = MF.Split(MF.GetUInt64(type, MF.MT_FRAME_SIZE) ?? 0);
                return fourCC != null ? (fourCC, w, h) : ((string, int, int)?)null;
            }
            finally
            {
                Marshal.ReleaseComObject(type);
            }
        }

        static double Rate(IMFMediaType type, Guid key)
        {
            var (numerator, denominator) = MF.Split(MF.GetUInt64(type, key) ?? 0);
            return denominator > 0 ? Math.Round((double)numerator / denominator, 1) : 0;
        }

        static List<NativeType> NativeTypes(IMFSourceReaderEx reader)
        {
            var result = new List<NativeType>();
            for (var i = 0; ; i++)
            {
                var hr = reader.GetNativeMediaType(MF.FirstVideoStream, i, out var type);
                if (hr == NoMoreTypes) break;
                MF.Check(hr);
                var subtype = MF.GetGuid(type, MF.MT_SUBTYPE);
                var fourCC = subtype.HasValue ? MF.FourCC(subtype.Value) : null;
                var (w, h) = MF.Split(MF.GetUInt64(type, MF.MT_FRAME_SIZE) ?? 0);
                if (fourCC == null || w <= 0 || h <= 0)
                {
                    Marshal.ReleaseComObject(type);
                    continue;
                }
                result.Add(new NativeType(type, fourCC, w, h,
                    Rate(type, MF.MT_FRAME_RATE), Rate(type, MF.MT_FRAME_RATE_RANGE_MIN), Rate(type, MF.MT_FRAME_RATE_RANGE_MAX)));
            }
            return result;
        }

        public void Dispose()
        {
            controls?.Dispose();
            controls = null;
            if (reader != null) Marshal.ReleaseComObject(reader);
            reader = null;
            if (source != null)
            {
                source.Shutdown();
                Marshal.ReleaseComObject(source);
            }
            source = null;
            if (started) MF.MFShutdown();
            started = false;
        }
    }
}
