using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Checks requested stream settings against the modes a camera reports.
    /// </summary>
    static class StreamModes
    {
        static readonly Regex Pattern = new Regex(
            @"^\s*(?<format>\S{4})\s+(?<width>\d+)\s*x\s*(?<height>\d+)\s*(@\s*(?<fps>\d+(\.\d+)?)\s*(fps)?)?\s*$",
            RegexOptions.IgnoreCase);

        static string Size(int width, int height) => width + "x" + height;

        /// <summary>Formats a mode as "MJPG 1920x1080 @ 30 fps"; null unless format, width and height are all set.</summary>
        public static string? Format(string? pixelFormat, int? width, int? height, int? frameRate)
        {
            if (pixelFormat == null || !width.HasValue || !height.HasValue) return null;
            var text = pixelFormat.ToUpperInvariant() + " " + Size(width.Value, height.Value);
            return frameRate.HasValue ? text + " @ " + frameRate.Value + " fps" : text;
        }

        /// <summary>Formats a camera-reported mode for the drop-down.</summary>
        public static string Label(VideoFormat mode) =>
            Format(mode.PixelFormat, mode.Width, mode.Height, mode.MaxFrameRate > 0 ? (int?)(int)Math.Round(mode.MaxFrameRate) : null)!;

        /// <summary>Parses "FORMAT WIDTHxHEIGHT [@ FPS fps]".</summary>
        public static bool TryParse(string? text, out string pixelFormat, out int width, out int height, out int? frameRate)
        {
            pixelFormat = "";
            width = height = 0;
            frameRate = null;
            var match = Pattern.Match(text ?? "");
            if (!match.Success) return false;
            pixelFormat = match.Groups["format"].Value.ToUpperInvariant();
            width = int.Parse(match.Groups["width"].Value);
            height = int.Parse(match.Groups["height"].Value);
            if (match.Groups["fps"].Success) frameRate = (int)Math.Round(double.Parse(match.Groups["fps"].Value, System.Globalization.CultureInfo.InvariantCulture));
            return width > 0 && height > 0;
        }

        /// <summary>Returns the drop-down entries: one per format and size at its highest frame rate, MJPG first, largest first.</summary>
        public static IReadOnlyList<VideoFormat> Distinct(IReadOnlyList<VideoFormat> modes) =>
            modes.GroupBy(m => (Format: m.PixelFormat.ToUpperInvariant(), m.Width, m.Height))
                 .Select(g => g.OrderByDescending(m => m.MaxFrameRate).First())
                 .OrderBy(m => m.PixelFormat)
                 .ThenByDescending(m => (long)m.Width * m.Height)
                 .ToList();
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
                .Select(s => Size(s.Width, s.Height));
            var with = pixelFormat == null ? "" : " with " + pixelFormat;
            return $"Mode {(pixelFormat ?? "")} {Size(width.Value, height.Value)} is not offered by the camera. Supported{with}: {string.Join(", ", sizes)}.";
        }

        /// <summary>
        /// Returns why the requested frame rate is outside what the matching mode reports, or null when it is inside
        /// (or when nothing can be checked).
        /// </summary>
        public static string? CheckRate(IReadOnlyList<VideoFormat> modes, int? width, int? height, string? pixelFormat, int? frameRate)
        {
            if (!frameRate.HasValue || !width.HasValue || !height.HasValue) return null;
            var mode = Find(modes, width, height, pixelFormat);
            if (mode == null || mode.MaxFrameRate <= 0) return null;
            if (frameRate.Value >= mode.MinFrameRate - 0.5 && frameRate.Value <= mode.MaxFrameRate + 0.5) return null;

            var rates = mode.MinFrameRate < mode.MaxFrameRate - 0.5
                ? $"{mode.MinFrameRate:0.#} to {mode.MaxFrameRate:0.#} fps"
                : $"{mode.MaxFrameRate:0.#} fps only";
            return $"Mode {mode.PixelFormat} {Size(mode.Width, mode.Height)} runs at {rates}, not {frameRate.Value} fps.";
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
