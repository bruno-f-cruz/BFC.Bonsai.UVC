using System;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class StreamModeTests
    {
        static readonly VideoFormat[] Modes =
        {
            new VideoFormat("MJPG", 3264, 2448, 15),
            new VideoFormat("MJPG", 1920, 1080, 30),
            new VideoFormat("YUY2", 1280, 720, 10),
            new VideoFormat("YUY2", 640, 480, 30),
        };

        [TestMethod]
        public void CheckSize_AcceptsOfferedModes_AndUnsetValues()
        {
            Assert.IsNull(StreamModes.CheckSize(Modes, 1920, 1080, "MJPG"));
            Assert.IsNull(StreamModes.CheckSize(Modes, 1280, 720, "yuy2"));
            Assert.IsNull(StreamModes.CheckSize(Modes, null, null, "YUY2"));
            Assert.IsNull(StreamModes.CheckSize(Modes, 640, 480, null));
            Assert.IsNull(StreamModes.CheckSize(new VideoFormat[0], 1, 1, "XXXX"), "nothing to check against");
        }

        [TestMethod]
        public void CheckSize_RejectsSizeNotOfferedForTheFormat_ListingValidOnes()
        {
            var error = StreamModes.CheckSize(Modes, 3264, 2448, "YUY2");
            StringAssert.Contains(error, "YUY2 3264x2448 is not offered");
            StringAssert.Contains(error, "1280x720, 640x480");
        }

        [TestMethod]
        public void CheckSize_RejectsUnknownPixelFormat()
        {
            StringAssert.Contains(StreamModes.CheckSize(Modes, null, null, "H264"), "Pixel format H264 is not supported");
        }

        [TestMethod]
        public void FourCC_ReadsStandardSubtypes_AndRejectsOthers()
        {
            Assert.AreEqual("MJPG", MF.FourCC(new Guid("47504A4D-0000-0010-8000-00AA00389B71")));
            Assert.AreEqual("YUY2", MF.FourCC(new Guid("32595559-0000-0010-8000-00AA00389B71")));
            Assert.IsNull(MF.FourCC(new Guid("E436EB7D-524F-11CE-9F53-0020AF0BA770")));
        }

        [TestMethod]
        public void Labels_ListEveryModeOnce_MjpgFirst_LargestFirst()
        {
            CollectionAssert.AreEqual(
                new[] { "MJPG 3264x2448 @ 15 fps", "MJPG 1920x1080 @ 30 fps", "YUY2 1280x720 @ 10 fps", "YUY2 640x480 @ 30 fps" },
                StreamModes.Distinct(Modes.Concat(new[] { new VideoFormat("MJPG", 1920, 1080, 5) }).ToList()).Select(StreamModes.Label).ToArray());
        }

        [TestMethod]
        public void Mode_SetsFormatSizeAndRate_RoundTrips_AndClears()
        {
            var node = new UvcCapture { Mode = "mjpg 1920 x 1080 @ 30 fps" };
            Assert.AreEqual("MJPG", node.Settings.Get<string?>(SettingNames.PixelFormat));
            Assert.AreEqual(1920, node.Settings.Get<int?>(SettingNames.Width));
            Assert.AreEqual(1080, node.Settings.Get<int?>(SettingNames.Height));
            Assert.AreEqual(30, node.Settings.Get<int?>(SettingNames.FrameRate));
            Assert.AreEqual("MJPG 1920x1080 @ 30 fps", node.Mode);
            Assert.IsTrue(node.ShouldSerializeMode());

            node.Mode = "YUY2 640x480";
            Assert.AreEqual("YUY2 640x480", node.Mode);
            Assert.IsNull(node.Settings.Get<int?>(SettingNames.FrameRate));

            node.Mode = null;
            Assert.IsNull(node.Mode);
            Assert.IsNull(node.Settings.Get<string?>(SettingNames.PixelFormat));
            Assert.IsFalse(node.ShouldSerializeMode());
        }

        [TestMethod]
        public void ModeConverter_RejectsGarbage()
        {
            var converter = System.ComponentModel.TypeDescriptor.GetProperties(new UvcCapture())["Mode"]!.Converter;
            Assert.IsTrue(converter.GetStandardValuesSupported());
            Assert.ThrowsException<FormatException>(() => converter.ConvertFrom(null, null, "1920x1080"));
            Assert.AreEqual("MJPG 640x480 @ 30 fps", converter.ConvertFrom(null, null, " MJPG 640x480 @ 30 fps "));
        }

        [TestMethod]
        public void Device_WithUnsupportedMode_FaultsWithClearError()
        {
            var factory = new FakeFactory { Configure = b => b.Modes = Modes };
            var settings = new UvcSettings();
            settings.Set(SettingNames.Width, 3264, ChangeOrigin.Node);
            settings.Set(SettingNames.Height, 2448, ChangeOrigin.Node);
            settings.Set(SettingNames.PixelFormat, "YUY2", ChangeOrigin.Node);
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory);

            Exception? error = null;
            using (var lease = registry.Acquire("SN0001", settings))
            using (lease.Device.Frames.Subscribe(f => f.Dispose(), ex => error = ex))
            {
                Wait.Until(() => error != null, "the device error");
            }
            StringAssert.Contains(error!.Message, "YUY2 3264x2448 is not offered");
        }

        [TestMethod]
        public void Device_MeasuresDeliveredFrameRate()
        {
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory());
            using (var lease = registry.Acquire("SN0001"))
            using (lease.Device.Frames.Subscribe(f => f.Dispose()))
            {
                Wait.Until(() => lease.Device.MeasuredFrameRate > 10, "a measured frame rate");
            }
        }

        [TestMethod]
        public void ModeDropDown_OnRealCamera_ListsAllModes_AndRejectsUnofferedOnes()
        {
            var cameras = UvcHardwareTests.AnyCameras();
            if (cameras.Count == 0) Assert.Inconclusive("No camera connected.");
            var node = new UvcCapture { DeviceName = cameras[0].DisplayName };
            var converter = System.ComponentModel.TypeDescriptor.GetProperties(node)["Mode"]!.Converter;
            var context = new GridContext { Instance = node };

            var entries = converter.GetStandardValues(context)!.Cast<string>().ToArray();
            Console.WriteLine(string.Join(" | ", entries));
            Assert.IsTrue(entries.Length > 1 && entries.All(e => e.EndsWith(" fps")));
            foreach (var entry in entries) Assert.AreEqual(entry, converter.ConvertFrom(context, null, entry));

            var format = entries[0].Split(' ')[0];
            var error = Assert.ThrowsException<ArgumentException>(() => converter.ConvertFrom(context, null, $"{format} 3264x2449 @ 30 fps"));
            StringAssert.Contains(error.Message, "not offered");
        }

        [TestMethod]
        public void ControlConverter_RejectsValuesOutsideTheCameraRange_OnRealCamera()
        {
            var cameras = UvcHardwareTests.Arducams();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");
            var node = new UvcCapture { DeviceName = cameras[0].DisplayName };
            var gamma = System.ComponentModel.TypeDescriptor.GetProperties(node)["Gamma"]!;
            var context = new GridContext { Instance = node, PropertyDescriptor = gamma };

            var error = Assert.ThrowsException<ArgumentOutOfRangeException>(() => gamma.Converter.ConvertFrom(context, null, "0"));
            StringAssert.Contains(error.Message, "Gamma must be between 72 and 500");
            Assert.AreEqual(100, gamma.Converter.ConvertFrom(context, null, "100"));
            Assert.IsNull(gamma.Converter.ConvertFrom(context, null, ""), "empty clears the value");
        }

        [TestMethod]
        public void ControlConverter_WithoutCamera_AcceptsAnyNumber()
        {
            var node = new UvcCapture { DeviceName = "NO-SUCH-CAMERA" };
            var gamma = System.ComponentModel.TypeDescriptor.GetProperties(node)["Gamma"]!;
            Assert.AreEqual(0, gamma.Converter.ConvertFrom(new GridContext { Instance = node, PropertyDescriptor = gamma }, null, "0"));
        }

        [TestMethod]
        public void Device_ClampsOutOfRangeControlValues()
        {
            var factory = new FakeFactory();
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            var settings = new UvcSettings();
            settings.Set(SettingNames.Brightness, 500, ChangeOrigin.Node);
            using (var lease = registry.Acquire("SN0001", settings))
                Wait.Until(() => factory.Opened.Count > 0 && factory.Opened[0].Calls.Contains("set:Brightness=64:manual"), "clamped brightness");
        }

        [TestMethod]
        public void CheckRate_AcceptsRatesInsideTheModeRange_AndExplainsOthers()
        {
            var modes = new[] { new VideoFormat("MJPG", 1920, 1080, 30, 5), new VideoFormat("YUY2", 640, 480, 30) };
            Assert.IsNull(StreamModes.CheckRate(modes, 1920, 1080, "MJPG", 15));
            Assert.IsNull(StreamModes.CheckRate(modes, 1920, 1080, "MJPG", null));
            StringAssert.Contains(StreamModes.CheckRate(modes, 1920, 1080, "MJPG", 60), "5 to 30 fps");
            StringAssert.Contains(StreamModes.CheckRate(modes, 640, 480, "YUY2", 15), "30 fps only");
        }

        [TestMethod]
        public void UnsupportedRateStopsTheCaptureWithTheReason()
        {
            var factory = new FakeFactory { Configure = b => b.Modes = new[] { new VideoFormat("YUY2", 640, 480, 30) } };
            var node = new UvcCapture { DeviceName = "SN0001", Mode = "YUY2 640x480 @ 15 fps", Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory) };
            Exception? error = null;
            using (node.Generate().Subscribe(f => f.Dispose(), e => error = e))
                Wait.Until(() => error != null, "error");
            StringAssert.Contains(error!.Message, "30 fps only");
        }

        [TestMethod]
        public void RateBelowTheMaximumIsPassedToTheBackend()
        {
            var factory = new FakeFactory { Configure = b => b.Modes = new[] { new VideoFormat("MJPG", 1920, 1080, 30, 5) } };
            var node = new UvcCapture { DeviceName = "SN0001", Mode = "MJPG 1920x1080 @ 10 fps", Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory) };
            using (node.Generate().Subscribe(f => f.Dispose()))
                Wait.Until(() => factory.Opened.Count > 0 && factory.Opened[0].Calls.Contains("stream:1920x1080@10:MJPG"), "stream configured at 10 fps");
        }

        [TestMethod]
        public void UnsupportedRate_OnRealCamera_IsRejectedAtStart()
        {
            var camera = UvcHardwareTests.AnyCameras().FirstOrDefault();
            if (camera == null) Assert.Inconclusive("No camera connected.");
            var fixedRate = MediaFoundationCameraBackend.QueryModes(camera!.DevicePath).FirstOrDefault(m => m.MaxFrameRate >= 20 && m.MinFrameRate >= m.MaxFrameRate - 0.5);
            if (fixedRate == null) Assert.Inconclusive("The camera has no single-rate mode.");

            var node = new UvcCapture { DeviceName = camera.DisplayName, Mode = $"{fixedRate!.PixelFormat} {fixedRate.Width}x{fixedRate.Height} @ {(int)(fixedRate.MaxFrameRate / 2)} fps" };
            Exception? error = null;
            using (node.Generate().Subscribe(f => f.Dispose(), e => error = e))
                Wait.Until(() => error != null, "error");
            StringAssert.Contains(error!.Message, "fps only");
        }

        [TestMethod]
        public void ModeDropDown_ReadsTheCameraOnce_HoweverOftenTheGridAsks()
        {
            var queries = 0;
            var original = CameraInfoCache.QueryModes;
            CameraInfoCache.Clear();
            CameraInfoCache.QueryModes = path => { Interlocked.Increment(ref queries); return new[] { new VideoFormat("MJPG", 640, 480, 30) }; };
            try
            {
                var node = new UvcCapture { Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory()) };
                var converter = System.ComponentModel.TypeDescriptor.GetProperties(node)["Mode"]!.Converter;
                var context = new GridContext { Instance = node };
                for (var i = 0; i < 5; i++)
                    CollectionAssert.AreEqual(new[] { "MJPG 640x480 @ 30 fps" }, converter.GetStandardValues(context)!.Cast<string>().ToArray());
                converter.ConvertFrom(context, null, "MJPG 640x480 @ 30 fps");
                Assert.AreEqual(1, queries);
            }
            finally
            {
                CameraInfoCache.QueryModes = original;
                CameraInfoCache.Clear();
            }
        }

        [TestMethod]
        public void UnsetControlsShowTheCameraValueStarred_AndEditsOfItNeedNoDeleting()
        {
            var original = CameraInfoCache.QueryRanges;
            CameraInfoCache.Clear();
            CameraInfoCache.QueryRanges = path => new System.Collections.Generic.Dictionary<string, ControlRange>
            {
                [SettingNames.Exposure] = new ControlRange(-12, -3, 1, -6, true, current: -7, currentAuto: true),
            };
            try
            {
                var node = new UvcCapture { Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory()) };
                var properties = System.ComponentModel.TypeDescriptor.GetProperties(node);
                var exposure = properties["Exposure"]!;
                var auto = properties["AutoExposure"]!;
                var gain = properties["Gain"]!;
                var exposureContext = new GridContext { Instance = node, PropertyDescriptor = exposure };
                var autoContext = new GridContext { Instance = node, PropertyDescriptor = auto };
                object? From(string text) => exposure.Converter.ConvertFrom(exposureContext, null, text);

                Assert.AreEqual("-7*", exposure.Converter.ConvertToString(exposureContext, null));
                Assert.AreEqual("True*", auto.Converter.ConvertToString(autoContext, null));
                Assert.AreEqual("", gain.Converter.ConvertToString(new GridContext { Instance = node, PropertyDescriptor = gain }, null), "the camera has no gain");

                Assert.IsNull(From("-7*"), "committing the shown value leaves it unset");
                Assert.IsNull(From("*"));
                Assert.IsNull(From(""));
                Assert.AreEqual(-5, From("-5"));
                Assert.AreEqual(-5, From("-7*-5"), "typed after the star");
                Assert.AreEqual(-5, From("-5*"), "value edited before the star");
                Assert.ThrowsException<ArgumentOutOfRangeException>(() => From("-7*20"), "range still checked");
                Assert.IsNull(auto.Converter.ConvertFrom(autoContext, null, "True*"));
                Assert.AreEqual(false, auto.Converter.ConvertFrom(autoContext, null, "True*False"));
                Assert.AreEqual(false, auto.Converter.ConvertFrom(autoContext, null, "False"));
                Assert.AreEqual("-5", exposure.Converter.ConvertToString(exposureContext, -5), "set values show as themselves");
            }
            finally
            {
                CameraInfoCache.QueryRanges = original;
                CameraInfoCache.Clear();
            }
        }

        [TestMethod]
        public void UnsetControlsShowBlank_WhenTheCameraIsNotConnected()
        {
            var node = new UvcCapture { DeviceName = "NO-SUCH-CAMERA", Registry = new UvcDeviceRegistry(new FixedEnumerator(), new FakeFactory()) };
            var focus = System.ComponentModel.TypeDescriptor.GetProperties(node)["Focus"]!;
            Assert.AreEqual("", focus.Converter.ConvertToString(new GridContext { Instance = node, PropertyDescriptor = focus }, null));
        }

        sealed class GridContext : System.ComponentModel.ITypeDescriptorContext
        {
            public object? Instance { get; set; }
            public System.ComponentModel.IContainer? Container => null;
            public System.ComponentModel.PropertyDescriptor? PropertyDescriptor { get; set; }
            public void OnComponentChanged() { }
            public bool OnComponentChanging() => true;
            public object? GetService(Type serviceType) => null;
        }
    }
}
