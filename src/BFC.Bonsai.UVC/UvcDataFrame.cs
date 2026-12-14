using System;
using OpenCV.Net;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// A captured frame and what the camera driver reports about it.
    /// </summary>
    /// <remarks>
    /// Every value comes from the camera or the Windows driver; nothing is computed by this package. The timestamps
    /// are in 100 ns units of the host's performance counter (QueryPerformanceCounter), the clock Media Foundation uses.
    /// </remarks>
    public sealed class UvcDataFrame : IDisposable
    {
        /// <summary>Initializes a new instance of the <see cref="UvcDataFrame"/> class.</summary>
        public UvcDataFrame(
            IplImage image,
            long? sampleTime = null,
            long? deviceTimestamp = null,
            bool discontinuity = false,
            UvcPayloadTimestamp? startOfFrame = null,
            UvcPayloadTimestamp? endOfFrame = null,
            byte[]? metadata = null)
        {
            Image = image ?? throw new ArgumentNullException(nameof(image));
            SampleTime = sampleTime;
            DeviceTimestamp = deviceTimestamp;
            Discontinuity = discontinuity;
            StartOfFrame = startOfFrame;
            EndOfFrame = endOfFrame;
            Metadata = metadata;
        }

        /// <summary>Gets the frame, in BGR order.</summary>
        public IplImage Image { get; }

        /// <summary>Gets the presentation time Media Foundation gave the sample, if any.</summary>
        public long? SampleTime { get; }

        /// <summary>
        /// Gets the time the camera captured the frame, as the driver derives it from the PTS and SCR fields of the
        /// UVC payload headers, converted to host time; null when the camera does not send them.
        /// </summary>
        public long? DeviceTimestamp { get; }

        /// <summary>
        /// Gets a value indicating whether the driver reports frames lost before this one. UVC has no frame counter,
        /// so this flag and gaps between timestamps are how dropped frames show.
        /// </summary>
        public bool Discontinuity { get; }

        /// <summary>
        /// Gets the raw UVC timestamps from the first payload header of the frame. Only present when frame metadata
        /// is enabled for the camera (the MetadataBufferSizeInKB0 driver registry value); see the documentation.
        /// </summary>
        public UvcPayloadTimestamp? StartOfFrame { get; }

        /// <summary>Gets the raw UVC timestamps from the last payload header of the frame (see <see cref="StartOfFrame"/>).</summary>
        public UvcPayloadTimestamp? EndOfFrame { get; }

        /// <summary>
        /// Gets the frame metadata buffer as the driver delivers it (a sequence of KSCAMERA_METADATA_ITEMHEADER items),
        /// or null when the camera has none.
        /// </summary>
        public byte[]? Metadata { get; }

        /// <summary>Releases the image.</summary>
        public void Dispose() => Image.Dispose();

        /// <inheritdoc/>
        public override string ToString() => $"Frame {SampleTime} ({Image.Width}x{Image.Height})";
    }

    /// <summary>
    /// The clock fields of a UVC payload header (KSSTREAM_UVC_METADATATYPE_TIMESTAMP).
    /// </summary>
    public sealed class UvcPayloadTimestamp
    {
        /// <summary>Initializes a new instance of the <see cref="UvcPayloadTimestamp"/> class.</summary>
        public UvcPayloadTimestamp(uint presentationTime, uint sourceClock, int startOfFrameCounter)
        {
            PresentationTime = presentationTime;
            SourceClock = sourceClock;
            StartOfFrameCounter = startOfFrameCounter;
        }

        /// <summary>Gets the PTS: the camera clock when it started capturing the frame.</summary>
        public uint PresentationTime { get; }

        /// <summary>Gets the source time clock (STC) part of the SCR: the camera clock when the payload was sent.</summary>
        public uint SourceClock { get; }

        /// <summary>Gets the 11-bit USB start-of-frame counter part of the SCR, sampled with <see cref="SourceClock"/>.</summary>
        public int StartOfFrameCounter { get; }

        /// <inheritdoc/>
        public override string ToString() => $"PTS {PresentationTime}, STC {SourceClock}, SOF {StartOfFrameCounter}";
    }
}
