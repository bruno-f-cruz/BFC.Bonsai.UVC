using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Serialization;
using BFC.Bonsai.UVC;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.UVC.Tests
{
    [TestClass]
    public class UvcDeviceNameConverterTests
    {
        static UvcDeviceInfo Info(string name) => UvcDeviceLocator.List(new FixedEnumerator(name))[0];

        [TestMethod]
        public void StandardValues_ListConnectedCameraNames()
        {
            var converter = new UvcDeviceNameConverter(() => new[] { Info("SN0001"), Info("SN0002") });

            var values = converter.GetStandardValues(null)!.Cast<string>().ToList();

            CollectionAssert.AreEqual(new[] { "SN0001", "SN0002" }, values);
            Assert.IsTrue(converter.GetStandardValuesSupported(null));
        }

        [TestMethod]
        public void SerialDropDown_ListsOnlyCamerasThatReportASerial()
        {
            var devices = UvcDeviceLocator.List(new ListEnumerator(
                new RawVideoDevice(0, "p0", @"USB\VID_174F&PID_11A8\5&2A8A0D0F&0&3", "Integrated Camera"),
                new RawVideoDevice(1, "p1", @"USB\VID_0C45&PID_6366\SN0001", "Arducam USB Camera")));
            var values = new UvcSerialNumberConverter(() => devices).GetStandardValues(null)!.Cast<string>().ToList();
            CollectionAssert.AreEqual(new[] { "SN0001" }, values);
        }

        [TestMethod]
        public void StandardValues_AreNotExclusiveSoWorkflowsCanNameAnUnpluggedCamera()
        {
            Assert.IsFalse(new UvcDeviceNameConverter(() => new UvcDeviceInfo[0]).GetStandardValuesExclusive(null));
        }

        [TestMethod]
        public void StandardValues_EmptyWhenNoCamerasConnected()
        {
            var converter = new UvcDeviceNameConverter(() => new UvcDeviceInfo[0]);
            Assert.AreEqual(0, converter.GetStandardValues(null)!.Count);
        }

        [TestMethod]
        public void StandardValues_EmptyAndNoExceptionWhenEnumerationFails()
        {
            var converter = new UvcDeviceNameConverter(() => throw new InvalidOperationException("COM exploded"));
            Assert.AreEqual(0, converter.GetStandardValues(null)!.Count);
        }
    }

    [TestClass]
    public class UvcCaptureTests
    {
        static UvcCapture NewNode(FakeFactory factory) => new UvcCapture
        {
            DeviceName = "SN0001",
            Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory),
        };

        [TestMethod]
        public void SettingAProperty_WritesSettingsWithNodeOrigin()
        {
            var node = new UvcCapture();
            var events = new List<SettingChangedEventArgs>();
            node.Settings.Changed += (s, e) => events.Add(e);

            node.Focus = 5;

            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(ChangeOrigin.Node, events[0].Origin);
            Assert.AreEqual(5, node.Settings.Get<int?>(SettingNames.Focus));
        }

        [TestMethod]
        public void PropertyReflectsValueSetFromTheUi()
        {
            var node = new UvcCapture();
            node.Settings.Set(SettingNames.Gain, 42, ChangeOrigin.Ui);
            Assert.AreEqual(42, node.Gain);
        }

        [TestMethod]
        public void EveryNullableSettingHasAMatchingRoundTrippingProperty()
        {
            var node = new UvcCapture();
            foreach (var name in UvcSettings.Names)
            {
                // The stream settings are exposed together as Mode (see Mode_SetsFormatSizeAndRate_RoundTrips_AndClears).
                if (name == SettingNames.Width || name == SettingNames.Height ||
                    name == SettingNames.FrameRate || name == SettingNames.PixelFormat) continue;
                var property = typeof(UvcCapture).GetProperty(name);
                Assert.IsNotNull(property, "missing property " + name);

                var type = Nullable.GetUnderlyingType(property!.PropertyType) ?? property.PropertyType;
                object value = type == typeof(bool) ? true : type == typeof(string) ? (object)"MJPG" : 3;
                property.SetValue(node, value);

                Assert.AreEqual(value, property.GetValue(node), name);
                Assert.AreEqual(value, node.Settings.Snapshot()[name], name);
            }
        }

        [TestMethod]
        public void Xml_RoundTripsPropertiesAndHidesInternals()
        {
            var serializer = new XmlSerializer(typeof(UvcCapture));
            var node = new UvcCapture { DeviceName = "SN0001", SerialNumber = "ABC", Focus = 5, AutoExposure = true };

            string xml;
            using (var writer = new StringWriter()) { serializer.Serialize(writer, node); xml = writer.ToString(); }
            var copy = (UvcCapture)serializer.Deserialize(new StringReader(xml))!;

            Assert.AreEqual("SN0001", copy.DeviceName);
            Assert.AreEqual("ABC", copy.SerialNumber);
            Assert.AreEqual(5, copy.Focus);
            Assert.AreEqual(true, copy.AutoExposure);
            Assert.IsNull(copy.Gain);
            Assert.IsFalse(xml.Contains("Settings"), xml);
            Assert.IsFalse(xml.Contains("Registry"), xml);
            Assert.IsFalse(xml.Contains("Gain"), "unset controls must not be serialized: " + xml);
        }

        [TestMethod]
        public void Generate_SelectsBySerialNumber_AsMappedByWorkflows()
        {
            var node = new UvcCapture { SerialNumber = "SN0002", Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001", "SN0002"), new FakeFactory()) };
            using (node.Generate().Subscribe(f => f.Dispose()))
                Assert.AreEqual("SN0002", node.Device!.Info.SerialNumber);
        }

        [TestMethod]
        public void Generate_WithNoCameraConnectedErrors()
        {
            Exception? error = null;
            var node = new UvcCapture { Registry = new UvcDeviceRegistry(new FixedEnumerator(), new FakeFactory()) };
            node.Generate().Subscribe(_ => { }, e => error = e);
            Assert.IsInstanceOfType(error, typeof(InvalidOperationException));
        }

        [TestMethod]
        public void Generate_WithEmptyDeviceNameOpensTheFirstCamera()
        {
            var factory = new FakeFactory();
            var node = new UvcCapture { Registry = new UvcDeviceRegistry(new FixedEnumerator("CamA", "CamB"), factory) };
            using (node.Generate().Subscribe(f => f.Dispose()))
            {
                Wait.Until(() => node.Device != null, "open");
                Assert.AreEqual("CamA", node.Device!.Info.DisplayName);
            }
        }

        [TestMethod]
        public void Generate_ForMissingCameraErrorsNamingTheCamera()
        {
            var node = new UvcCapture
            {
                DeviceName = "NOPE",
                Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory()),
            };
            Exception? error = null;
            node.Generate().Subscribe(_ => { }, e => error = e);
            StringAssert.Contains(error!.Message, "NOPE");
        }

        [TestMethod]
        public void Generate_StreamsFramesAppliesPresetPropertiesAndReleasesCameraOnDispose()
        {
            var factory = new FakeFactory();
            var node = NewNode(factory);
            node.Focus = 300;
            var frames = 0;

            var subscription = node.Generate().Subscribe(f => { Interlocked.Increment(ref frames); f.Dispose(); });
            Wait.Until(() => Volatile.Read(ref frames) >= 2, "frames");
            Wait.Until(() => factory.Opened.Count == 1 && factory.Opened[0].Calls.Contains("set:Focus=300:manual"), "preset focus applied");
            Assert.IsNotNull(node.Device);

            node.Brightness = 7;
            Wait.Until(() => factory.Opened[0].Calls.Contains("set:Brightness=7:manual"), "live brightness applied");

            subscription.Dispose();
            Wait.Until(() => factory.Opened[0].Disposed, "camera released");
            Assert.IsNull(node.Device);
        }

        [TestMethod]
        public void ConcurrentPropertyAndUiEditsWhileRunningDoNotDeadlockOrTear()
        {
            var factory = new FakeFactory();
            var node = NewNode(factory);
            using (node.Generate().Subscribe(f => f.Dispose()))
            {
                Wait.Until(() => factory.Opened.Count == 1, "open");
                var threads = Enumerable.Range(0, 4).Select(t => new Thread(() =>
                {
                    for (var i = 0; i < 500; i++)
                    {
                        if (t % 2 == 0) node.Gain = i; else node.Settings.Set(SettingNames.Gain, i, ChangeOrigin.Ui);
                    }
                })).ToList();
                threads.ForEach(t => t.Start());
                Assert.IsTrue(threads.All(t => t.Join(10000)), "deadlock suspected");
                Assert.IsTrue(node.Gain >= 0 && node.Gain < 500);
            }
        }
    }
}
