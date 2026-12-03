using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.ArduCam.Tests
{
    /// <summary>
    /// Integration tests that need a real Arducam. They are inconclusive when none is connected.
    /// </summary>
    [TestClass]
    public class ArducamHardwareTests
    {
        static double MeanAfter(ArducamDevice device, int settleMs)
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
            var cameras = ArducamDeviceLocator.List();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");

            var settings = new ArducamSettings();
            using (var lease = ArducamDeviceRegistry.Default.Acquire(cameras[0].Serial, settings))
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
