using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class DataFrameTests
    {
        static byte[] Item(int id, byte[] payload)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(id);
                writer.Write(8 + payload.Length);
                writer.Write(payload);
                return stream.ToArray();
            }
        }

        static byte[] UvcTimestamps(uint pts1, uint stc1, ushort sof1, uint pts2, uint stc2, ushort sof2)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                foreach (var (pts, stc, sof) in new[] { (pts1, stc1, sof1), (pts2, stc2, sof2) })
                {
                    writer.Write(pts);
                    writer.Write(stc);
                    writer.Write(sof);
                    writer.Write((ushort)0);
                    writer.Write(0u);
                }
                return stream.ToArray();
            }
        }

        [TestMethod]
        public void ParseUsbVideoHeader_ReadsStartAndEndTimestamps_SkippingOtherItemsAndReservedSofBits()
        {
            var metadata = Item(3, new byte[16])
                .Concat(Item(2, UvcTimestamps(100, 200, 0xF801, 300, 400, 0x07FF)))
                .ToArray();

            MediaFoundationCameraBackend.ParseUsbVideoHeader(metadata, out var start, out var end);

            Assert.AreEqual(100u, start!.PresentationTime);
            Assert.AreEqual(200u, start.SourceClock);
            Assert.AreEqual(1, start.StartOfFrameCounter, "only the low 11 bits are the SOF counter");
            Assert.AreEqual(300u, end!.PresentationTime);
            Assert.AreEqual(400u, end.SourceClock);
            Assert.AreEqual(0x7FF, end.StartOfFrameCounter);
        }

        [TestMethod]
        public void ParseUsbVideoHeader_IgnoresMissingOrMalformedMetadata()
        {
            MediaFoundationCameraBackend.ParseUsbVideoHeader(null, out var start, out var end);
            Assert.IsNull(start);
            Assert.IsNull(end);

            var truncated = Item(2, new byte[8]); // shorter than KSSTREAM_UVC_METADATA
            MediaFoundationCameraBackend.ParseUsbVideoHeader(truncated, out start, out end);
            Assert.IsNull(start);

            var badSize = new byte[] { 2, 0, 0, 0, 255, 0, 0, 0 };
            MediaFoundationCameraBackend.ParseUsbVideoHeader(badSize, out start, out end);
            Assert.IsNull(start);
        }

        [TestMethod]
        public void RealCamera_FramesCarryIncreasingDriverTimestamps()
        {
            var cameras = UvcHardwareTests.AnyCameras();
            if (cameras.Count == 0) Assert.Inconclusive("No camera connected.");

            var node = new UvcCapture { DeviceName = cameras[0].DisplayName };
            var frames = new List<(long? Sample, long? Device, bool Gap, bool Header)>();
            using (node.Generate().Subscribe(f =>
            {
                using (f)
                    lock (frames)
                        frames.Add((f.SampleTime, f.DeviceTimestamp, f.Discontinuity, f.StartOfFrame != null));
            }))
            {
                Thread.Sleep(2000);
            }

            List<(long? Sample, long? Device, bool Gap, bool Header)> seen;
            lock (frames) seen = frames.ToList();
            Assert.IsTrue(seen.Count > 5, $"only {seen.Count} frames");
            foreach (var f in seen.Take(5))
                Console.WriteLine($"sample {f.Sample} device {f.Device} gap {f.Gap} uvc header {f.Header}");

            Assert.IsTrue(seen.All(f => f.Sample.HasValue), "every sample has a presentation time");
            for (var i = 1; i < seen.Count; i++)
            {
                Assert.IsTrue(seen[i].Sample > seen[i - 1].Sample, "sample times must increase");
                if (seen[i].Device.HasValue && seen[i - 1].Device.HasValue)
                    Assert.IsTrue(seen[i].Device > seen[i - 1].Device, "device timestamps must increase");
            }
        }

        [TestMethod]
        public void RealCamera_EveryModeDeliversItsSize()
        {
            var cameras = UvcHardwareTests.AnyCameras();
            if (cameras.Count == 0) Assert.Inconclusive("No camera connected.");

            var modes = StreamModes.Distinct(MediaFoundationCameraBackend.QueryModes(cameras[0].DevicePath));
            // One mode per pixel format, at a size other than the default, is enough to catch the reader ignoring it.
            foreach (var mode in modes.GroupBy(m => m.PixelFormat).Select(g => g.OrderBy(m => m.Width * m.Height).First()))
            {
                var node = new UvcCapture { DeviceName = cameras[0].DisplayName, Mode = StreamModes.Label(mode) };
                string? size = null;
                Exception? error = null;
                using (node.Generate().Subscribe(f => { using (f) Volatile.Write(ref size, $"{f.Image.Width}x{f.Image.Height}"); }, e => error = e))
                {
                    for (var i = 0; i < 400 && error == null; i++)
                    {
                        // The first frames may still come from the default mode while the stream switches.
                        if (Volatile.Read(ref size) == $"{mode.Width}x{mode.Height}") break;
                        Thread.Sleep(20);
                    }
                }
                Console.WriteLine($"{StreamModes.Label(mode)} -> {size}");
                Assert.IsNull(error, error?.Message);
                Assert.AreEqual($"{mode.Width}x{mode.Height}", size, StreamModes.Label(mode));
            }
        }
    }
}
