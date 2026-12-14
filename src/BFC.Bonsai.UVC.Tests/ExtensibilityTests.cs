using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class CameraControlsTests
    {
        [TestMethod]
        public void EveryControlHasANodePropertyInItsCategoryAndASetting()
        {
            var properties = TypeDescriptor.GetProperties(typeof(UvcCapture));
            foreach (var control in CameraControls.All)
            {
                var property = properties[control.Name];
                Assert.IsNotNull(property, "missing property " + control.Name);
                Assert.AreEqual(control.Category, property!.Category, control.Name);
                Assert.AreEqual(typeof(int?), property.PropertyType, control.Name);
                Assert.IsTrue(UvcSettings.Names.Contains(control.Name), control.Name);

                if (control.AutoName != null)
                {
                    Assert.AreEqual(typeof(bool?), properties[control.AutoName]?.PropertyType, control.AutoName);
                    Assert.AreSame(control, CameraControls.FindByAutoName(control.AutoName));
                }
            }
        }

        [TestMethod]
        public void NamesAndIdsAreUniquePerInterface()
        {
            Assert.AreEqual(CameraControls.All.Count, CameraControls.All.Select(c => c.Name).Distinct().Count());
            Assert.AreEqual(CameraControls.All.Count, CameraControls.All.Select(c => (c.Interface, c.PropertyId)).Distinct().Count());
        }

        [TestMethod]
        public void NewControlsAreAppliedToTheCamera()
        {
            var factory = new FakeFactory
            {
                Configure = b => ((System.Collections.Generic.Dictionary<string, ControlRange>)b.Ranges)[SettingNames.Zoom] = new ControlRange(100, 500, 1, 100, false),
            };
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            var settings = new UvcSettings();
            settings.Set(SettingNames.Zoom, 200, ChangeOrigin.Node);
            using (registry.Acquire("SN0001", settings))
                Wait.Until(() => factory.Opened.Count > 0 && factory.Opened[0].Calls.Contains("set:Zoom=200:manual"), "zoom applied");
        }
    }

    [TestClass]
    public class InvokeAsyncTests
    {
        [TestMethod]
        public void InvokeAsync_RunsOnTheCaptureThreadWithTheOpenBackend()
        {
            var factory = new FakeFactory();
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            using (var lease = registry.Acquire("SN0001"))
            {
                var unit = Guid.NewGuid();
                var result = lease.Device.InvokeAsync(backend =>
                {
                    backend.SetExtensionUnitControl(unit, 3, new byte[] { 1, 2 });
                    return Thread.CurrentThread.Name + "|" + backend.GetExtensionUnitControl(unit, 3).Length;
                });
                Assert.IsTrue(result.Wait(5000), "timed out");
                Assert.AreEqual("UVC SN0001|2", result.Result);
                CollectionAssert.AreEqual(new byte[] { 1, 2 }, factory.Opened[0].ExtensionUnits[(unit, 3)]);
            }
        }

        [TestMethod]
        public void InvokeAsync_FailsTheTaskWhenTheActionThrows_AndKeepsStreaming()
        {
            var factory = new FakeFactory();
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            using (var lease = registry.Acquire("SN0001"))
            {
                var task = lease.Device.InvokeAsync(backend => backend.GetExtensionUnitControl(Guid.Empty, 1));
                var error = Assert.ThrowsException<AggregateException>(() => task.Wait(5000));
                Assert.IsInstanceOfType(error.InnerException, typeof(InvalidOperationException));
                Assert.IsFalse(lease.Device.IsFaulted);
            }
        }

        [TestMethod]
        public void InvokeAsync_IsCanceledOnceTheCameraClosed()
        {
            var registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory());
            var lease = registry.Acquire("SN0001");
            var device = lease.Device;
            lease.Dispose();
            var task = device.InvokeAsync(_ => { });
            Assert.IsTrue(SpinWait.SpinUntil(() => task.IsCompleted, 5000));
            Assert.IsTrue(task.IsCanceled);
        }
    }

    [TestClass]
    public class SubclassTests
    {
        sealed class Recording : UvcCapture
        {
            public UvcDevice? Opened;
            public int Selections;

            protected override UvcDeviceInfo SelectDevice(System.Collections.Generic.IReadOnlyList<UvcDeviceInfo> devices)
            {
                Interlocked.Increment(ref Selections);
                return devices.Last();
            }

            protected override void OnDeviceOpened(UvcDevice device) => Opened = device;
        }

        [TestMethod]
        public void Generate_UsesTheOverriddenLookupAndCallsOnDeviceOpened()
        {
            var node = new Recording { Registry = new UvcDeviceRegistry(new FixedEnumerator("A", "B"), new FakeFactory()) };
            using (node.Generate().Subscribe(f => f.Dispose()))
            {
                Assert.IsNotNull(node.Opened);
                Assert.AreEqual("B", node.Opened!.Info.DisplayName);
            }
        }

        [TestMethod]
        public void ThrowingFromOnDeviceOpenedErrorsAndReleasesTheCamera()
        {
            var factory = new FakeFactory();
            var registry = new UvcDeviceRegistry(new FixedEnumerator("A"), factory);
            var node = new Throwing { Registry = registry };
            Exception? error = null;
            node.Generate().Subscribe(f => f.Dispose(), e => error = e);
            Assert.AreEqual("nope", error?.Message);
            Assert.IsNull(node.Device);
            using (registry.Acquire("A")) { } // released, so it can be opened again
        }

        sealed class Throwing : UvcCapture
        {
            protected override void OnDeviceOpened(UvcDevice device) => throw new InvalidOperationException("nope");
        }
    }

    sealed class ListEnumerator : IDeviceEnumerator
    {
        readonly RawVideoDevice[] devices;
        public ListEnumerator(params RawVideoDevice[] devices) { this.devices = devices; }
        public System.Collections.Generic.IReadOnlyList<RawVideoDevice> Enumerate() => devices;
    }

    [TestClass]
    public class ArducamExampleTests
    {
        static RawVideoDevice Webcam(int index) =>
            new RawVideoDevice(index, "webcam" + index, @"USB\VID_046D&PID_0825\W" + index, "Logitech Webcam");

        static RawVideoDevice Arducam(int index, string serial) =>
            new RawVideoDevice(index, "arducam" + index, @"USB\VID_0C45&PID_6366\" + serial, "Arducam USB Camera");

        static UvcDeviceRegistry Registry(FakeFactory factory, params RawVideoDevice[] devices) =>
            new UvcDeviceRegistry(new ListEnumerator(devices), factory);

        [TestMethod]
        public void IgnoresOtherCameras_EvenWhenTheyAreListedFirst()
        {
            var node = new ArducamCapture { Registry = Registry(new FakeFactory(), Webcam(0), Arducam(1, "SN0001")) };
            using (node.Generate().Subscribe(f => f.Dispose()))
                Assert.AreEqual("SN0001", node.Device!.Info.SerialNumber);
        }

        [TestMethod]
        public void SerialNumberStillChoosesAmongArducams()
        {
            var node = new ArducamCapture { SerialNumber = "SN0002", Registry = Registry(new FakeFactory(), Arducam(0, "SN0001"), Arducam(1, "SN0002")) };
            using (node.Generate().Subscribe(f => f.Dispose()))
                Assert.AreEqual("SN0002", node.Device!.Info.SerialNumber);
        }

        [TestMethod]
        public void RefusesToStartWithoutAnArducam_OrWithASerialThatIsNotOne()
        {
            Exception? none = null, notArducam = null;
            new ArducamCapture { Registry = Registry(new FakeFactory(), Webcam(0)) }
                .Generate().Subscribe(_ => { }, e => none = e);
            new ArducamCapture { SerialNumber = "W0", Registry = Registry(new FakeFactory(), Webcam(0), Arducam(1, "SN0001")) }
                .Generate().Subscribe(_ => { }, e => notArducam = e);

            StringAssert.Contains(none!.Message, "No Arducam");
            StringAssert.Contains(notArducam!.Message, "'W0'");
        }

        [TestMethod]
        public void DefaultsSetInCodeAreAppliedToTheCamera()
        {
            var factory = new FakeFactory();
            var node = new ArducamCapture { Registry = Registry(factory, Arducam(0, "SN0001")) };
            Assert.AreEqual(false, node.AutoFocus);
            Assert.AreEqual(2, node.PowerLineFrequency);
            using (node.Generate().Subscribe(f => f.Dispose()))
                Wait.Until(() => factory.Opened.Count > 0 && factory.Opened[0].Calls.Any(c => c.StartsWith("set:Focus=")), "focus mode applied");
        }

        [TestMethod]
        public void FocusFractionIsResolvedAgainstTheCameraRange()
        {
            var factory = new FakeFactory(); // the fake reports Focus 1..1023
            var node = new ArducamCapture { FocusFraction = 0.5, Registry = Registry(factory, Arducam(0, "SN0001")) };
            using (node.Generate().Subscribe(f => f.Dispose()))
            {
                Wait.Until(() => node.Focus == 512, "focus written to the node");
                Wait.Until(() => factory.Opened[0].Calls.Contains("set:Focus=512:manual"), "focus applied");
            }
        }

        [TestMethod]
        public void InheritsTheVisualizerDeclaredOnUvcCapture()
        {
            var attributes = typeof(ArducamCapture).GetCustomAttributes(typeof(global::Bonsai.TypeVisualizerAttribute), inherit: true)
                .Cast<global::Bonsai.TypeVisualizerAttribute>().ToList();
            Assert.AreEqual(1, attributes.Count);
            StringAssert.Contains(attributes[0].VisualizerTypeName, nameof(UvcCaptureVisualizer));
        }

        [TestMethod]
        public void UsesTheBonsaiVideoIcon_AndSubclassesInheritIt()
        {
            foreach (var type in new[] { typeof(UvcCapture), typeof(ArducamCapture) })
            {
                var icon = (global::Bonsai.WorkflowElementIconAttribute?)Attribute.GetCustomAttribute(type, typeof(global::Bonsai.WorkflowElementIconAttribute), inherit: true);
                Assert.AreEqual("Bonsai:ElementIcon.Video", icon?.Name, type.Name);
            }
        }

        [TestMethod]
        public void XmlRoundTripsBaseAndOwnProperties()
        {
            var serializer = new XmlSerializer(typeof(ArducamCapture));
            string xml;
            using (var writer = new StringWriter())
            {
                serializer.Serialize(writer, new ArducamCapture { SerialNumber = "SN0001", Focus = 7, FocusFraction = 0.25 });
                xml = writer.ToString();
            }
            var copy = (ArducamCapture)serializer.Deserialize(new StringReader(xml))!;
            Assert.AreEqual("SN0001", copy.SerialNumber);
            Assert.AreEqual(7, copy.Focus);
            Assert.AreEqual(0.25, copy.FocusFraction);
        }
    }
}
