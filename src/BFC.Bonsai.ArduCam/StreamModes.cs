using System;
using System.Collections.Generic;
using System.Linq;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Checks requested stream settings against the modes a camera reports.
    /// </summary>
    static class StreamModes
    {
        /// <summary>
        /// Returns why the size / pixel format combination is not offered by the camera, or null when it is
        /// (or when nothing was requested or the camera reported no modes, so nothing can be checked).
        /// </summary>
        public static string? CheckSize(IReadOnlyList<VideoFormat> modes, int? width, int? height, string? pixelFormat)
        {
            if (modes.Count == 0) return null;

            if (pixelFormat != null && !modes.Any(m => Same(m.PixelFormat, pixelFormat)))
                return $"Pixel format {pixelFormat} is not supported by the camera. Supported: {string.Join(", ", modes.Select(m => m.PixelFormat).Distinct())}.";

            if (!width.HasValue || !height.HasValue) return null;

            var candidates = modes.Where(m => pixelFormat == null || Same(m.PixelFormat, pixelFormat)).ToList();
            if (candidates.Any(m => m.Width == width && m.Height == height)) return null;

            var sizes = candidates.Select(m => (m.Width, m.Height)).Distinct()
                .OrderByDescending(s => (long)s.Width * s.Height)
                .Select(s => ResolutionConverter.Format(s.Width, s.Height));
            var with = pixelFormat == null ? "" : " with " + pixelFormat;
            return $"Resolution {ResolutionConverter.Format(width.Value, height.Value)} is not supported{with}. Supported: {string.Join(", ", sizes)}.";
        }

        /// <summary>Returns the best matching mode, or null if none matches.</summary>
        public static VideoFormat? Find(IReadOnlyList<VideoFormat> modes, int? width, int? height, string? pixelFormat) =>
            modes.Where(m => (pixelFormat == null || Same(m.PixelFormat, pixelFormat))
                             && (!width.HasValue || m.Width == width) && (!height.HasValue || m.Height == height))
                 .OrderByDescending(m => m.MaxFrameRate)
                 .FirstOrDefault();

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
