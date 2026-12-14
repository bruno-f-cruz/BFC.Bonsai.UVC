namespace BFC.Bonsai.UVC
{
    /// <summary>A video mode a camera offers: pixel format (FOURCC) and frame size.</summary>
    public sealed class VideoFormat
    {
        /// <summary>Initializes a new instance of the <see cref="VideoFormat"/> class.</summary>
        public VideoFormat(string pixelFormat, int width, int height, double maxFrameRate = 0, double minFrameRate = 0)
        {
            PixelFormat = pixelFormat;
            Width = width;
            Height = height;
            MaxFrameRate = maxFrameRate;
            MinFrameRate = minFrameRate > 0 && minFrameRate <= maxFrameRate ? minFrameRate : maxFrameRate;
        }

        /// <summary>Gets the highest frame rate the camera reports for this mode, or 0 if unknown.</summary>
        public double MaxFrameRate { get; }

        /// <summary>
        /// Gets the lowest frame rate the camera reports for this mode; equal to <see cref="MaxFrameRate"/> when the
        /// mode runs at a single rate (or when unknown).
        /// </summary>
        public double MinFrameRate { get; }

        /// <summary>Gets the four-character pixel format code, e.g. MJPG or YUY2.</summary>
        public string PixelFormat { get; }

        /// <summary>Gets the frame width in pixels.</summary>
        public int Width { get; }

        /// <summary>Gets the frame height in pixels.</summary>
        public int Height { get; }
    }
}
