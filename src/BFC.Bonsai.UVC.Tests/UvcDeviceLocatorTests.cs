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
            new RawVideoDevice(index, @"@device:pnp:\\?\usb#vid_174f&pid_11a8&mi_00#7&20e0e622&0&0000#{guid}\global", @"USB\VID_174F&PID_11A8\5&2A8A0D0F&0&3");

        static RawVideoDevice Arducam(int index, string serial) =>
            new RawVideoDevice(index, @"@device:pnp:\\?\usb#vid_0c45&pid_6366&mi_00#7&183af011&0&0000#{guid}\global", @"USB\VID_0C45&PID_6366\" + serial);

        [TestMethod]
        public void List_ReturnsArducamWithSerialAndDirectShowIndex()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(Integrated(0), Arducam(1, "SN0001")));

            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("SN0001", result[0].Serial);
            Assert.AreEqual(1, result[0].DirectShowIndex);
            Assert.AreEqual((ushort)0x0C45, result[0].Vid);
            Assert.AreEqual((ushort)0x6366, result[0].Pid);
        }

        [TestMethod]
        public void List_IncludesAnyVendorWithARealSerial_ByDefault()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(Integrated(0), Other(1, "ABC123"), Arducam(2, "SN0001")));
            CollectionAssert.AreEqual(new[] { "ABC123", "SN0001" }, result.Select(d => d.Serial).ToArray(),
                "integrated camera has a Windows-generated id so is skipped");
        }

        [TestMethod]
        public void List_HonorsCustomAllowList()
        {
            var result = UvcDeviceLocator.List(new FakeEnumerator(Other(0, "ABC123"), Arducam(1, "SN0001")), new[] { ((ushort)0x0C45, (ushort)0x6366) });
            CollectionAssert.AreEqual(new[] { "SN0001" }, result.Select(d => d.Serial).ToArray());
        }

        static RawVideoDevice Other(int index, string serial) =>
            new RawVideoDevice(index, @"@device:pnp:\\?\usb#vid_046d&pid_0825&mi_00#7&1&0&0000#{guid}\global", @"USB\VID_046D&PID_0825\" + serial);

        [TestMethod]
        public void List_SkipsDevicesWithoutRealSerial()
        {
            var noSerial = new RawVideoDevice(2, "path", @"USB\VID_0C45&PID_6366\6&1A2B3C4D&0&1");
            Assert.AreEqual(0, UvcDeviceLocator.List(new FakeEnumerator(noSerial)).Count);
        }

        [TestMethod]
        public void List_EmptyWhenNothingConnected()
        {
            Assert.AreEqual(0, UvcDeviceLocator.List(new FakeEnumerator()).Count);
        }

        [TestMethod]
        public void List_HandlesNullParentInstanceId()
        {
            var orphan = new RawVideoDevice(0, "path", null);
            Assert.AreEqual(0, UvcDeviceLocator.List(new FakeEnumerator(orphan)).Count);
        }

        [TestMethod]
        public void Find_IsCaseInsensitiveAndExact()
        {
            var e = new FakeEnumerator(Arducam(0, "SN0001"), Arducam(1, "SN0002"));
            Assert.AreEqual(0, UvcDeviceLocator.Find("sn0001", e).DirectShowIndex);
            Assert.AreEqual(1, UvcDeviceLocator.Find("SN0002", e).DirectShowIndex);
            Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Find("SN000", e));
        }

        [TestMethod]
        public void Find_ThrowsNamingSerialWhenNoMatch()
        {
            var ex = Assert.ThrowsException<InvalidOperationException>(
                () => UvcDeviceLocator.Find("NOPE", new FakeEnumerator(Arducam(0, "SN0001"))));
            StringAssert.Contains(ex.Message, "NOPE");
        }

        [TestMethod]
        public void Find_ThrowsNamingSerialAndCountWhenDuplicated()
        {
            var e = new FakeEnumerator(Arducam(0, "SN0001"), Arducam(1, "SN0001"));
            var ex = Assert.ThrowsException<InvalidOperationException>(() => UvcDeviceLocator.Find("SN0001", e));
            StringAssert.Contains(ex.Message, "SN0001");
            StringAssert.Contains(ex.Message, "2");
        }

        [TestMethod]
        public void Find_ThrowsOnEmptySerial()
        {
            Assert.ThrowsException<ArgumentException>(() => UvcDeviceLocator.Find("", new FakeEnumerator()));
            Assert.ThrowsException<ArgumentException>(() => UvcDeviceLocator.Find(null, new FakeEnumerator()));
        }

        [TestMethod]
        public void Find_MatchesSerialWithSpecialCharacters()
        {
            var e = new FakeEnumerator(Arducam(0, "AB 12-x"));
            Assert.AreEqual(0, UvcDeviceLocator.Find("ab 12-X", e).DirectShowIndex);
        }
    }
}

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class DirectShowPnpEnumeratorTests
    {
        [TestMethod]
        public void SystemEnumerator_ListsWithoutThrowingAndSerialsAreNonEmpty()
        {
            foreach (var camera in UvcDeviceLocator.List())
            {
                Console.WriteLine($"{camera.Serial} index={camera.DirectShowIndex} {camera.Vid:X4}:{camera.Pid:X4}");
                Assert.IsFalse(string.IsNullOrEmpty(camera.Serial));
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
            var id = DirectShowPnpEnumerator.PathToInstanceId(@"@device:pnp:\\?\usb#vid_0c45&pid_6366&mi_00#7&183af011&0&0000#{65e8773d-8f56-11d0-a3b9-00a0c9223196}\global");
            Assert.AreEqual(@"USB\VID_0C45&PID_6366&MI_00\7&183AF011&0&0000", id);
        }

        [TestMethod]
        public void PathToInstanceId_ReturnsNullForUnrecognizedPath()
        {
            Assert.IsNull(DirectShowPnpEnumerator.PathToInstanceId("not a device path"));
        }
    }
}
