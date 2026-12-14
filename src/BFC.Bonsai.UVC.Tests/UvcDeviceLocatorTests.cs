using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class UvcDeviceLocatorTests
    {
        sealed class FakeEnumerator : IDeviceEnumerator
        {
            readonly List<RawVideoDevice> devices;
            public FakeEnumerator(params RawVideoDevice[] devices) { this.devices = devices.ToList(); }
            public IReadOnlyList<RawVideoDevice> Enumerate() => devices;
        }

        static RawVideoDevice Integrated(int index) =>
            new RawVideoDevice(index, @"\\?\usb#vid_174f&pid_11a8&mi_00#7&20e0e622&0&0000#{guid}\global", @"USB\VID_174F&PID_11A8\5&2A8A0D0F&0&3", "Integrated Camera");

        static RawVideoDevice Arducam(int index, string serial) =>
            new RawVideoDevice(index, @"\\?\usb#vid_0c45&pid_6366&mi_00#7&183af011&0&000" + index + @"#{guid}\global", @"USB\VID_0C45&PID_6366\" + serial, "Arducam USB Camera");

        static RawVideoDevice Other(int index, string serial) =>
            new RawVideoDevice(index, @"\\?\usb#vid_046d&pid_0825&mi_00#7&1&0&0000#{guid}\global", @"USB\VID_046D&PID_0825\" + serial, "Logitech Webcam");

        [TestMethod]
        public void List_ReturnsEveryCameraWithNameIndexAndUsbIds()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(Integrated(0), Arducam(1, "SN0001")));

            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("Integrated Camera", result[0].DisplayName);
            Assert.IsNull(result[0].SerialNumber, "Windows-generated ids are not serial numbers");
            Assert.AreEqual((ushort)0x174F, result[0].Vid);

            Assert.AreEqual("Arducam USB Camera", result[1].DisplayName);
            Assert.AreEqual("SN0001", result[1].SerialNumber);
            Assert.AreEqual(1, result[1].Index);
            Assert.AreEqual((ushort)0x0C45, result[1].Vid);
            Assert.AreEqual((ushort)0x6366, result[1].Pid);
        }

        [TestMethod]
        public void List_NumbersCamerasThatShareAName()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(Arducam(0, "SN0001"), Other(1, "X"), Arducam(2, "SN0002"), Arducam(3, "SN0003")));
            CollectionAssert.AreEqual(
                new[] { "Arducam USB Camera", "Logitech Webcam", "Arducam USB Camera #2", "Arducam USB Camera #3" },
                result.Select(d => d.DisplayName).ToArray());
            Assert.IsTrue(result.All(d => d.Name != null && !d.Name.Contains("#")));
        }

        [TestMethod]
        public void List_IncludesNonUsbDevicesWithoutIds()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(new RawVideoDevice(0, "path", null, "Virtual Camera")));
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("Virtual Camera", result[0].DisplayName);
            Assert.IsNull(result[0].SerialNumber);
            Assert.AreEqual((ushort)0, result[0].Vid);
        }

        [TestMethod]
        public void List_NamesDevicesWithoutAFriendlyNameByIndex()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(new RawVideoDevice(4, "path", null)));
            Assert.AreEqual("Video device 4", result[0].DisplayName);
        }

        [TestMethod]
        public void List_EmptyWhenNothingConnected()
        {
            Assert.AreEqual(0, UvcDeviceLocator.List(new FakeEnumerator()).Count);
        }

        [TestMethod]
        public void Find_IsCaseInsensitiveAndExact()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Arducam(0, "SN0001"), Arducam(1, "SN0002")));
            Assert.AreEqual(0, UvcDeviceLocator.Find("arducam usb camera", devices).Index);
            Assert.AreEqual(1, UvcDeviceLocator.Find("Arducam USB Camera #2", devices).Index);
            Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Find("Arducam", devices));
        }

        [TestMethod]
        public void Find_EmptyNameSelectsTheFirstCamera()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Integrated(0), Arducam(1, "SN0001")));
            Assert.AreEqual(0, UvcDeviceLocator.Find("", devices).Index);
            Assert.AreEqual(0, UvcDeviceLocator.Find(null, devices).Index);
        }

        [TestMethod]
        public void Find_ThrowsNamingTheCameraAndListingConnectedOnes()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Arducam(0, "SN0001")));
            var ex = Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Find("NOPE", devices));
            StringAssert.Contains(ex.Message, "NOPE");
            StringAssert.Contains(ex.Message, "Arducam USB Camera");
        }

        [TestMethod]
        public void Select_WithNeitherSet_OpensTheFirstCamera_AndWithOnlyANameMatchesIt()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Integrated(0), Arducam(1, "SN0001"), Arducam(2, "SN0002")));
            Assert.AreEqual(0, UvcDeviceLocator.Select(null, "", devices).Index);
            Assert.AreEqual(2, UvcDeviceLocator.Select("Arducam USB Camera #2", null, devices).Index);
        }

        [TestMethod]
        public void Select_BySerialFindsTheCameraWhateverItsPosition()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Arducam(0, "SN0001"), Arducam(1, "SN0002")));
            Assert.AreEqual(1, UvcDeviceLocator.Select(null, " sn0002 ", devices).Index);
        }

        [TestMethod]
        public void Select_BySerialThrowsWhenMissingOrShared()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Arducam(0, "SN0001"), Arducam(1, "SN0001"), Integrated(2)));
            StringAssert.Contains(Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Select(null, "NOPE", devices)).Message, "NOPE");
            StringAssert.Contains(Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Select(null, "SN0001", devices)).Message, "2 cameras share");
        }

        [TestMethod]
        public void Select_WithBothSet_ChecksTheNameOfTheCameraTheSerialSelects()
        {
            var devices = UvcDeviceLocator.List(new FakeEnumerator(Arducam(0, "SN0001"), Arducam(1, "SN0002"), Other(2, "X1")));
            // The plain name matches whichever position the camera has; "#2" numbering is irrelevant once a serial picks it.
            Assert.AreEqual(1, UvcDeviceLocator.Select("arducam usb camera", "SN0002", devices).Index);
            Assert.AreEqual(1, UvcDeviceLocator.Select("Arducam USB Camera #2", "SN0002", devices).Index);
            var error = Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Select("Arducam USB Camera", "X1", devices));
            StringAssert.Contains(error.Message, "'Logitech Webcam', not 'Arducam USB Camera'");
        }

        [TestMethod]
        public void Find_ThrowsWhenNoCameraIsConnected()
        {
            Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Find("", new UvcDeviceInfo[0]));
        }
    }
}

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class MediaFoundationEnumeratorTests
    {
        [TestMethod]
        public void SystemEnumerator_ListsWithoutThrowingAndNamesAreNonEmpty()
        {
            foreach (var camera in UvcDeviceLocator.List())
            {
                Console.WriteLine($"{camera.DisplayName} index={camera.Index} {camera.Vid:X4}:{camera.Pid:X4} serial={camera.SerialNumber ?? "(none)"}");
                Assert.IsFalse(string.IsNullOrEmpty(camera.DisplayName));
            }
        }
    }
}

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class PathConversionTests
    {
        [TestMethod]
        public void PathToInstanceId_ConvertsMonikerToPnpInstanceId()
        {
            var id = MediaFoundationEnumerator.PathToInstanceId(@"\\?\usb#vid_0c45&pid_6366&mi_00#7&183af011&0&0000#{65e8773d-8f56-11d0-a3b9-00a0c9223196}\global");
            Assert.AreEqual(@"USB\VID_0C45&PID_6366&MI_00\7&183AF011&0&0000", id);
        }

        [TestMethod]
        public void PathToInstanceId_ReturnsNullForUnrecognizedPath()
        {
            Assert.IsNull(MediaFoundationEnumerator.PathToInstanceId("not a device path"));
        }
    }
}
