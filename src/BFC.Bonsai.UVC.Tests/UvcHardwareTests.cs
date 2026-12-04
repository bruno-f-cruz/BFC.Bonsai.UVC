using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.UVC.Tests
{
    /// <summary>
    /// Integration tests that need a real UVC camera with a serial. They are inconclusive when none is connected.
    /// </summary>
    [TestClass]
    public class UvcHardwareTests
    {
        /// <summary>The hardware tests target the Arducam (0C45:6366); other cameras on the PC are ignored.</summary>
        internal static System.Collections.Generic.IReadOnlyList<UvcDeviceInfo> TestCameras() =>
            UvcDeviceLocator.List(new DirectShowPnpEnumerator(), new[] { ((ushort)0x0C45, (ushort)0x6366) });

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
                        if (collecting) { sum += CV.Avg(frame).Val0; count++; }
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
            var cameras = UvcHardwareTests.TestCameras();
            if (cameras.Count == 0) Assert.Inconclusive("No UVC camera with a serial connected.");

            var settings = new UvcSettings();
            using (var lease = UvcDeviceRegistry.Default.Acquire(cameras[0].Serial, settings))
            {
                var device = lease.Device;
                for (var i = 0; i < 200 && device.GetRange(SettingNames.Brightness) == null; i++) Thread.Sleep(20);
                var range = device.GetRange(SettingNames.Brightness);
                Assert.IsNotNull(range, "camera did not report a brightness range");

                settings.Set(SettingNames.Brightness, range!.Min, ChangeOrigin.Ui);
                var dark = MeanAfter(device, 1500);
                settings.Set(SettingNames.Brightness, range.Max, ChangeOrigin.Ui);
                var bright = MeanAfter(device, 1500);

                Console.WriteLine($"dark={dark:F1} bright={bright:F1}");
                Assert.IsTrue(bright > dark + 20, $"expected brightness to raise mean pixel value (dark={dark:F1}, bright={bright:F1})");
            }
        }
    }
}
