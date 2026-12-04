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
            StringAssert.Contains(error, "3264x2448 is not supported with YUY2");
            StringAssert.Contains(error, "Supported: 1280x720, 640x480");
        }

        [TestMethod]
        public void CheckSize_RejectsUnknownPixelFormat()
        {
            StringAssert.Contains(StreamModes.CheckSize(Modes, null, null, "H264"), "Pixel format H264 is not supported");
        }

        [TestMethod]
        public void Labels_ShowFrameRate_AndParseBack()
        {
            Assert.AreEqual("3264x2448 (15 fps)", ResolutionConverter.Label(Modes[0]));
            Assert.IsTrue(ResolutionConverter.TryParse("3264x2448 (15 fps)", out var w, out var h));
            Assert.AreEqual((3264, 2448), (w, h));
            CollectionAssert.AreEqual(new[] { "1280x720 (10 fps)", "640x480 (30 fps)" },
                ResolutionConverter.SupportedModes(Modes, "YUY2").Select(ResolutionConverter.Label).ToArray());

            var node = new ArducamCapture { Resolution = "1920x1080 (30 fps)" };
            Assert.AreEqual("1920x1080", node.Resolution);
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
            StringAssert.Contains(error!.Message, "3264x2448 is not supported with YUY2");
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
        public void GridRejectsUnsupportedResolution_OnRealCamera()
        {
            var cameras = ArducamDeviceLocator.List();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");
            var node = new ArducamCapture { SerialNumber = cameras[0].Serial, PixelFormat = "YUY2" };
            var resolution = System.ComponentModel.TypeDescriptor.GetProperties(node)["Resolution"]!;
            var context = new GridContext { Instance = node };

            var error = Assert.ThrowsException<ArgumentException>(() => resolution.Converter.ConvertFrom(context, null, "3264x2448"));
            StringAssert.Contains(error.Message, "not supported with YUY2");
            Assert.AreEqual("640x480", resolution.Converter.ConvertFrom(context, null, "640x480 (30 fps)"));

            node.Resolution = "1280x720";
            var pixelFormat = System.ComponentModel.TypeDescriptor.GetProperties(node)["PixelFormat"]!;
            Assert.AreEqual("MJPG", pixelFormat.Converter.ConvertFrom(context, null, "MJPG"));
            var entries = resolution.Converter.GetStandardValues(context)!.Cast<string>().ToArray();
            Console.WriteLine(string.Join(" | ", entries));
            Assert.IsTrue(entries.All(e => e.Contains("fps")), "entries carry their frame rate");
        }

        sealed class GridContext : System.ComponentModel.ITypeDescriptorContext
        {
            public object? Instance { get; set; }
            public System.ComponentModel.IContainer? Container => null;
            public System.ComponentModel.PropertyDescriptor? PropertyDescriptor => null;
            public void OnComponentChanged() { }
            public bool OnComponentChanging() => true;
            public object? GetService(Type serviceType) => null;
        }
    }
}
