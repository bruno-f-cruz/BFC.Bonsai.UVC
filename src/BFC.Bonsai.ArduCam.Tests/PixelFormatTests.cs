using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.ArduCam.Tests
{
    [TestClass]
    public class PixelFormatTests
    {
        [TestMethod]
        public void FourCC_ReadsStandardSubtypes_AndRejectsOthers()
        {
            Assert.AreEqual("MJPG", DirectShowFormats.FourCC(new Guid("47504A4D-0000-0010-8000-00AA00389B71")));
            Assert.AreEqual("YUY2", DirectShowFormats.FourCC(new Guid("32595559-0000-0010-8000-00AA00389B71")));
            Assert.IsNull(DirectShowFormats.FourCC(new Guid("E436EB7D-524F-11CE-9F53-0020AF0BA770"))); // RGB24
        }

        [TestMethod]
        public void Supported_WithUnknownSerial_FallsBackToCommonFormats()
        {
            CollectionAssert.AreEqual(new[] { "MJPG", "YUY2" }, PixelFormatConverter.Supported("NO-SUCH-SERIAL").ToArray());
        }

        [TestMethod]
        public void Supported_OnRealCamera_ListsFormatsItOffers()
        {
            var cameras = ArducamDeviceLocator.List();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");
            var modes = DirectShowFormats.Query(cameras[0].DevicePath);
            Console.WriteLine(string.Join(", ", modes.Select(m => $"{m.PixelFormat} {m.Width}x{m.Height}")));
            Assert.IsTrue(modes.Count > 0, "camera reported no modes");
            CollectionAssert.AreEqual(
                modes.Select(m => m.PixelFormat).Distinct().ToArray(),
                PixelFormatConverter.Supported(cameras[0].Serial).ToArray());
        }
    
        sealed class Context : System.ComponentModel.ITypeDescriptorContext
        {
            public object? Instance { get; set; }
            public System.ComponentModel.IContainer? Container => null;
            public System.ComponentModel.PropertyDescriptor? PropertyDescriptor => null;
            public void OnComponentChanged() { }
            public bool OnComponentChanging() => true;
            public object? GetService(Type serviceType) => null;
        }

        [TestMethod]
        public void PropertyGridDropDown_OnNode_ListsCameraFormats()
        {
            var cameras = ArducamDeviceLocator.List();
            if (cameras.Count == 0) Assert.Inconclusive("No Arducam connected.");
            var node = new ArducamCapture { SerialNumber = cameras[0].Serial };
            var converter = System.ComponentModel.TypeDescriptor.GetProperties(node)["PixelFormat"]!.Converter;
            Assert.IsTrue(converter.GetStandardValuesSupported());
            var values = converter.GetStandardValues(new Context { Instance = node })!.Cast<string>().ToArray();
            CollectionAssert.AreEqual(new[] { "MJPG", "YUY2" }, values.OrderBy(v => v).ToArray());
        }
    }
}
