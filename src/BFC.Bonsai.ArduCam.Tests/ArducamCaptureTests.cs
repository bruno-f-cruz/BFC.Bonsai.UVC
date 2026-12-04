using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Xml.Serialization;
using BFC.Bonsai.ArduCam;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.ArduCam.Tests
{
    [TestClass]
    public class ArducamSerialConverterTests
    {
        static ArducamDeviceInfo Info(string serial) => ArducamDeviceLocator.List(new FixedEnumerator(serial))[0];

        [TestMethod]
        public void StandardValues_ListConnectedSerials()
        {
            var converter = new ArducamSerialConverter(() => new[] { Info("SN0001"), Info("SN0002") });

            var values = converter.GetStandardValues(null)!.Cast<string>().ToList();

            CollectionAssert.AreEqual(new[] { "SN0001", "SN0002" }, values);
            Assert.IsTrue(converter.GetStandardValuesSupported(null));
        }

        [TestMethod]
        public void StandardValues_AreNotExclusiveSoWorkflowsCanNameAnUnpluggedCamera()
        {
            Assert.IsFalse(new ArducamSerialConverter(() => new ArducamDeviceInfo[0]).GetStandardValuesExclusive(null));
        }

        [TestMethod]
        public void StandardValues_EmptyWhenNoCamerasConnected()
        {
            var converter = new ArducamSerialConverter(() => new ArducamDeviceInfo[0]);
            Assert.AreEqual(0, converter.GetStandardValues(null)!.Count);
        }

        [TestMethod]
        public void StandardValues_EmptyAndNoExceptionWhenEnumerationFails()
        {
            var converter = new ArducamSerialConverter(() => throw new InvalidOperationException("COM exploded"));
            Assert.AreEqual(0, converter.GetStandardValues(null)!.Count);
        }
    }

    [TestClass]
    public class ArducamCaptureTests
    {
        static ArducamCapture NewNode(FakeFactory factory) => new ArducamCapture
        {
            SerialNumber = "SN0001",
            Registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory),
        };

        [TestMethod]
        public void SettingAProperty_WritesSettingsWithNodeOrigin()
        {
            var node = new ArducamCapture();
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
            var node = new ArducamCapture();
            node.Settings.Set(SettingNames.Gain, 42, ChangeOrigin.Ui);
            Assert.AreEqual(42, node.Gain);
        }

        [TestMethod]
        public void EveryNullableSettingHasAMatchingRoundTrippingProperty()
        {
            var node = new ArducamCapture();
            foreach (var name in ArducamSettings.Names)
            {
                // The stream settings are exposed together as Mode (see Mode_SetsFormatSizeAndRate_RoundTrips_AndClears).
                if (name == SettingNames.Width || name == SettingNames.Height ||
                    name == SettingNames.FrameRate || name == SettingNames.PixelFormat) continue;
                var property = typeof(ArducamCapture).GetProperty(name);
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
            var serializer = new XmlSerializer(typeof(ArducamCapture));
            var node = new ArducamCapture { SerialNumber = "SN0001", Focus = 5, AutoExposure = true };

            string xml;
            using (var writer = new StringWriter()) { serializer.Serialize(writer, node); xml = writer.ToString(); }
            var copy = (ArducamCapture)serializer.Deserialize(new StringReader(xml))!;

            Assert.AreEqual("SN0001", copy.SerialNumber);
            Assert.AreEqual(5, copy.Focus);
            Assert.AreEqual(true, copy.AutoExposure);
            Assert.IsNull(copy.Gain);
            Assert.IsFalse(xml.Contains("Settings"), xml);
            Assert.IsFalse(xml.Contains("Registry"), xml);
            Assert.IsFalse(xml.Contains("Gain"), "unset controls must not be serialized: " + xml);
        }

        [TestMethod]
        public void Generate_WithEmptySerialErrors()
        {
            Exception? error = null;
            new ArducamCapture().Generate().Subscribe(_ => { }, e => error = e);
            Assert.IsInstanceOfType(error, typeof(ArgumentException));
        }

        [TestMethod]
        public void Generate_ForMissingCameraErrorsNamingTheSerial()
        {
            var node = new ArducamCapture
            {
                SerialNumber = "NOPE",
                Registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory()),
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
