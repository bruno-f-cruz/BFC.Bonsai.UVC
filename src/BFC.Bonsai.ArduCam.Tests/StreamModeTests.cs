using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.ArduCam.Tests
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
            Assert.AreEqual("MJPG", DirectShowFormats.FourCC(new Guid("47504A4D-0000-0010-8000-00AA00389B71")));
            Assert.AreEqual("YUY2", DirectShowFormats.FourCC(new Guid("32595559-0000-0010-8000-00AA00389B71")));
            Assert.IsNull(DirectShowFormats.FourCC(new Guid("E436EB7D-524F-11CE-9F53-0020AF0BA770")));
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
            var node = new ArducamCapture { Mode = "mjpg 1920 x 1080 @ 30 fps" };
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
            var converter = System.ComponentModel.TypeDescriptor.GetProperties(new ArducamCapture())["Mode"]!.Converter;
            Assert.IsTrue(converter.GetStandardValuesSupported());
            Assert.ThrowsException<FormatException>(() => converter.ConvertFrom(null, null, "1920x1080"));
            Assert.AreEqual("MJPG 640x480 @ 30 fps", converter.ConvertFrom(null, null, " MJPG 640x480 @ 30 fps "));
        }

        [TestMethod]
        public void Device_WithUnsupportedMode_FaultsWithClearError()
        {
            var factory = new FakeFactory { Configure = b => b.Modes = Modes };
            var settings = new ArducamSettings();
            settings.Set(SettingNames.Width, 3264, ChangeOrigin.Node);
            settings.Set(SettingNames.Height, 2448, ChangeOrigin.Node);
            settings.Set(SettingNames.PixelFormat, "YUY2", ChangeOrigin.Node);
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);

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
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory());
            using (var lease = registry.Acquire("SN0001"))
            using (lease.Device.Frames.Subscribe(f => f.Dispose()))
            {
                Wait.Until(() => lease.Device.MeasuredFrameRate > 10, "a measured frame rate");
            }
        }

        [TestMethod]
        public void ModeDropDown_OnRealCamera_ListsAllModes_AndRejectsUnofferedOnes()
        {
            var cameras = ArducamDeviceLocator.List();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");
            var node = new ArducamCapture { SerialNumber = cameras[0].Serial };
            var converter = System.ComponentModel.TypeDescriptor.GetProperties(node)["Mode"]!.Converter;
            var context = new GridContext { Instance = node };

            var entries = converter.GetStandardValues(context)!.Cast<string>().ToArray();
            Console.WriteLine(string.Join(" | ", entries));
            Assert.IsTrue(entries.Length > 1 && entries.All(e => e.EndsWith(" fps")));
            foreach (var entry in entries) Assert.AreEqual(entry, converter.ConvertFrom(context, null, entry));

            var error = Assert.ThrowsException<ArgumentException>(() => converter.ConvertFrom(context, null, "YUY2 3264x2448 @ 30 fps"));
            StringAssert.Contains(error.Message, "not offered");
        }

        [TestMethod]
        public void ControlConverter_RejectsValuesOutsideTheCameraRange_OnRealCamera()
        {
            var cameras = ArducamDeviceLocator.List();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");
            var node = new ArducamCapture { SerialNumber = cameras[0].Serial };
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
            var node = new ArducamCapture { SerialNumber = "NO-SUCH-CAMERA" };
            var gamma = System.ComponentModel.TypeDescriptor.GetProperties(node)["Gamma"]!;
            Assert.AreEqual(0, gamma.Converter.ConvertFrom(new GridContext { Instance = node, PropertyDescriptor = gamma }, null, "0"));
        }

        [TestMethod]
        public void Device_ClampsOutOfRangeControlValues()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            var settings = new ArducamSettings();
            settings.Set(SettingNames.Brightness, 500, ChangeOrigin.Node);
            using (var lease = registry.Acquire("SN0001", settings))
                Wait.Until(() => factory.Opened.Count > 0 && factory.Opened[0].Calls.Contains("set:Brightness=64:manual"), "clamped brightness");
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
