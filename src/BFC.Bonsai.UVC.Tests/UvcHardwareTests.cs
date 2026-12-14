using System;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.UVC.Tests
{
    /// <summary>
    /// Integration tests that need a real UVC camera. They are inconclusive when none is connected.
    /// </summary>
    [TestClass]
    public class UvcHardwareTests
    {
        /// <summary>Every connected camera: the generic tests run on whichever is first.</summary>
        internal static System.Collections.Generic.IReadOnlyList<UvcDeviceInfo> AnyCameras() => UvcDeviceLocator.List();

        /// <summary>The Arducam (0C45:6366) only, for tests that rely on its modes and ranges.</summary>
        internal static System.Collections.Generic.IReadOnlyList<UvcDeviceInfo> Arducams() =>
            UvcDeviceLocator.List().Where(d => d.Vid == 0x0C45 && d.Pid == 0x6366).ToList();

        /// <summary>
        /// True when frames half a second apart are identical once streaming settled: no real sensor image is free of
        /// noise, but a closed privacy shutter (or Windows blocking the camera) shows a fixed placeholder image.
        /// </summary>
        static bool IsFrozen(UvcDevice device)
        {
            IplImage? latest = null;
            var sync = new object();
            using (device.Frames.Subscribe(frame =>
            {
                lock (sync) { latest?.Dispose(); latest = frame.Image; }
            }))
            {
                Thread.Sleep(1000);
                IplImage? earlier;
                lock (sync) { earlier = latest?.Clone(); }
                Thread.Sleep(500);
                lock (sync)
                {
                    try { return earlier != null && latest != null && CV.Norm(earlier, latest, NormTypes.L1) == 0; }
                    finally { earlier?.Dispose(); latest?.Dispose(); latest = null; }
                }
            }
        }

        static double MeanAfter(UvcDevice device, int settleMs)
        {
            double sum = 0;
            var count = 0;
            var sync = new object();
            var collecting = false;
            using (device.Frames.Subscribe(frame =>
            {
                using (frame)
                    lock (sync)
                        if (collecting) { sum += CV.Avg(frame.Image).Val0; count++; }
            }))
            {
                Thread.Sleep(settleMs);
                lock (sync) collecting = true;
                Thread.Sleep(1000);
                lock (sync) collecting = false;
            }
            Assert.IsTrue(count > 0, "no frames received");
            return sum / count;
        }

        [TestMethod]
        public void RealCamera_StreamsAndBrightnessSettingChangesTheImage()
        {
            var cameras = UvcHardwareTests.AnyCameras();
            if (cameras.Count == 0) Assert.Inconclusive("No camera connected.");

            var settings = new UvcSettings();
            using (var lease = UvcDeviceRegistry.Default.Acquire(cameras[0], settings))
            {
                var device = lease.Device;
                for (var i = 0; i < 200 && device.GetRange(SettingNames.Brightness) == null; i++) Thread.Sleep(20);
                var range = device.GetRange(SettingNames.Brightness);
                Assert.IsNotNull(range, "camera did not report a brightness range");
                if (IsFrozen(device)) Assert.Inconclusive("The camera delivers a frozen image (privacy shutter closed, or blocked by Windows).");

                double dark, bright;
                try
                {
                    settings.Set(SettingNames.Brightness, range!.Min, ChangeOrigin.Ui);
                    dark = MeanAfter(device, 1500);
                    settings.Set(SettingNames.Brightness, range.Max, ChangeOrigin.Ui);
                    bright = MeanAfter(device, 1500);
                }
                finally
                {
                    // UVC cameras keep control values across sessions: leave the camera as it was found.
                    settings.Set(SettingNames.Brightness, range!.Current ?? range.Default, ChangeOrigin.Ui);
                    Thread.Sleep(300);
                }

                Console.WriteLine($"dark={dark:F1} bright={bright:F1}");
                Assert.IsTrue(bright > dark + 20, $"expected brightness to raise mean pixel value (dark={dark:F1}, bright={bright:F1})");
            }
        }

        [TestMethod]
        public void RealCamera_SelectedBySerialNumberStreams()
        {
            var camera = AnyCameras().FirstOrDefault(c => c.SerialNumber != null);
            if (camera == null) Assert.Inconclusive("No camera with a USB serial number connected.");

            var node = new UvcCapture { SerialNumber = camera!.SerialNumber, DeviceName = camera.Name };
            var frames = 0;
            using (node.Generate().Subscribe(f => { Interlocked.Increment(ref frames); f.Dispose(); }))
            {
                for (var i = 0; i < 500 && Volatile.Read(ref frames) == 0; i++) Thread.Sleep(20);
                Assert.IsTrue(frames > 0, "no frames");
                Assert.AreEqual(camera.DevicePath, node.Device!.Info.DevicePath);
            }
        }

        // The camera starts in YUY2 640x480 (10 fps). Asking for MJPG at the same size must switch format,
        // which shows as the frame rate rising above YUY2's limit.
        [TestMethod]
        public void RealCamera_SwitchingFormatAtTheSameSizeTakesEffect()
        {
            var cameras = UvcHardwareTests.Arducams();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");

            var node = new UvcCapture { DeviceName = cameras[0].DisplayName, Mode = "MJPG 640x480 @ 30 fps" };
            var size = "";
            using (node.Generate().Subscribe(f => { size = $"{f.Image.Width}x{f.Image.Height}"; f.Dispose(); }))
            {
                Thread.Sleep(8000);
                var fps = node.Device!.MeasuredFrameRate;
                Console.WriteLine($"measured {fps:F1} fps at {size}");
                Assert.AreEqual("640x480", size);
                // Auto exposure can hold MJPG below 30 fps in dim light, but YUY2 at this size cannot exceed 10 fps.
                Assert.IsTrue(fps > 13, $"expected MJPG 640x480 faster than YUY2's 10 fps, measured {fps:F1}");
            }
        }
    }
}