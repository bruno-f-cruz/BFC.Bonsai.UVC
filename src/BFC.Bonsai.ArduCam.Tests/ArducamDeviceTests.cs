using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using BFC.Bonsai.ArduCam;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.ArduCam.Tests
{
    sealed class FakeBackend : ICameraBackend
    {
        public readonly ConcurrentQueue<string> Calls = new ConcurrentQueue<string>();
        public volatile bool Disposed;
        public Exception? FailWith;
        public IReadOnlyDictionary<string, ControlRange> Ranges { get; } = new Dictionary<string, ControlRange>
        {
            [SettingNames.Focus] = new ControlRange(1, 1023, 1, 1, true),
            [SettingNames.Brightness] = new ControlRange(-64, 64, 1, 0, false),
        };

        public IReadOnlyList<VideoFormat> Modes { get; set; } = new VideoFormat[0];

        public IplImage? QueryFrame()
        {
            if (FailWith != null) throw FailWith;
            Thread.Sleep(2);
            return new IplImage(new Size(4, 4), IplDepth.U8, 1);
        }

        public void SetControl(string name, int value, bool auto) => Calls.Enqueue($"set:{name}={value}:{(auto ? "auto" : "manual")}");
        public void ConfigureStream(int? width, int? height, int? frameRate, string? pixelFormat) =>
            Calls.Enqueue($"stream:{width}x{height}@{frameRate}:{pixelFormat}");
        public void Dispose() => Disposed = true;
    }

    sealed class FakeFactory : ICameraBackendFactory
    {
        public readonly List<FakeBackend> Opened = new List<FakeBackend>();
        public Action<FakeBackend>? Configure;
        public ICameraBackend Open(ArducamDeviceInfo device)
        {
            var backend = new FakeBackend();
            Configure?.Invoke(backend);
            lock (Opened) Opened.Add(backend);
            return backend;
        }
    }

    sealed class FixedEnumerator : IDeviceEnumerator
    {
        readonly string[] serials;
        public FixedEnumerator(params string[] serials) { this.serials = serials; }
        public IReadOnlyList<RawVideoDevice> Enumerate() => serials
            .Select((s, i) => new RawVideoDevice(i, "path" + i, @"USB\VID_0C45&PID_6366\" + s)).ToList();
    }

    static class Wait
    {
        public static void Until(Func<bool> condition, string what)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!condition())
            {
                if (DateTime.UtcNow > deadline) Assert.Fail("Timed out waiting for " + what);
                Thread.Sleep(5);
            }
        }
    }

    [TestClass]
    public class ArducamDeviceTests
    {
        [TestMethod]
        public void Acquire_SameSerialSharesOneDeviceAndLastReleaseDisposesBackend()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);

            var a = registry.Acquire("sn0001");
            var b = registry.Acquire("SN0001");

            Assert.AreSame(a.Device, b.Device);
            Wait.Until(() => factory.Opened.Count == 1, "backend open");
            a.Dispose();
            Assert.IsFalse(factory.Opened[0].Disposed);
            b.Dispose();
            Wait.Until(() => factory.Opened[0].Disposed, "backend dispose");
            Assert.AreEqual(1, factory.Opened.Count);
        }

        [TestMethod]
        public void Acquire_SameSerialWithDifferentSettingsObjectThrows()
        {
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory());
            using (registry.Acquire("SN0001", new ArducamSettings()))
                Assert.ThrowsException<InvalidOperationException>(() => registry.Acquire("SN0001", new ArducamSettings()));
        }

        [TestMethod]
        public void Acquire_UnknownSerialThrows()
        {
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory());
            Assert.ThrowsException<InvalidOperationException>(() => registry.Acquire("SN9999"));
        }

        [TestMethod]
        public void Frames_EmitsFramesToSubscribers()
        {
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory());
            using (var lease = registry.Acquire("SN0001"))
            {
                var count = 0;
                using (lease.Device.Frames.Subscribe(f => { Interlocked.Increment(ref count); f.Dispose(); }))
                    Wait.Until(() => Volatile.Read(ref count) >= 3, "3 frames");
            }
        }

        [TestMethod]
        public void BackendFailure_PropagatesToFramesObserversAndNextAcquireCreatesNewDevice()
        {
            var firstOpen = true;
            var factory = new FakeFactory { Configure = b => { if (firstOpen) b.FailWith = new InvalidOperationException("unplugged"); firstOpen = false; } };
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            var first = registry.Acquire("SN0001");
            Exception? error = null;
            first.Device.Frames.Subscribe(_ => { }, e => error = e);

            Wait.Until(() => error != null, "error propagation");
            Assert.AreEqual("unplugged", error!.Message);

            var second = registry.Acquire("SN0001");
            Assert.AreNotSame(first.Device, second.Device);
            first.Dispose();
            second.Dispose();
        }

        [TestMethod]
        public void SettingChange_IsAppliedToBackend()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            using (var lease = registry.Acquire("SN0001"))
            {
                Wait.Until(() => factory.Opened.Count == 1, "backend open");
                lease.Device.Settings.Set(SettingNames.Brightness, 5, ChangeOrigin.Ui);
                Wait.Until(() => factory.Opened[0].Calls.Contains("set:Brightness=5:manual"), "brightness applied");
            }
        }

        [TestMethod]
        public void InitialNonNullSettingsAreAppliedOnOpen_AndNullsAreNot()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            var settings = new ArducamSettings();
            settings.Set(SettingNames.Focus, 300, ChangeOrigin.Node);

            using (registry.Acquire("SN0001", settings))
            {
                Wait.Until(() => factory.Opened.Count == 1 && factory.Opened[0].Calls.Contains("set:Focus=300:manual"), "initial focus");
                Assert.IsFalse(factory.Opened[0].Calls.Any(c => c.StartsWith("set:Gain")));
            }
        }

        [TestMethod]
        public void AutoFlagTrue_AppliesAutoMode()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            using (var lease = registry.Acquire("SN0001"))
            {
                Wait.Until(() => factory.Opened.Count == 1, "backend open");
                lease.Device.Settings.Set(SettingNames.AutoFocus, true, ChangeOrigin.Node);
                Wait.Until(() => factory.Opened[0].Calls.Contains("set:Focus=1:auto"), "autofocus");
            }
        }

        [TestMethod]
        public void StreamSettingChange_ReconfiguresStreamOnce()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            using (var lease = registry.Acquire("SN0001"))
            {
                Wait.Until(() => factory.Opened.Count == 1, "backend open");
                lease.Device.Settings.Set(SettingNames.Width, 1280, ChangeOrigin.Node);
                Wait.Until(() => factory.Opened[0].Calls.Any(c => c.StartsWith("stream:1280x")), "stream configured");
            }
        }

        [TestMethod]
        public void GetRange_IsAvailableAfterOpenAndNullForUnsupportedControls()
        {
            var factory = new FakeFactory();
            var registry = new ArducamDeviceRegistry(new FixedEnumerator("SN0001"), factory);
            using (var lease = registry.Acquire("SN0001"))
            {
                Wait.Until(() => lease.Device.GetRange(SettingNames.Focus) != null, "range");
                Assert.AreEqual(1023, lease.Device.GetRange(SettingNames.Focus)!.Max);
                Assert.IsTrue(lease.Device.GetRange(SettingNames.Focus)!.SupportsAuto);
                Assert.IsNull(lease.Device.GetRange(SettingNames.Hue));
            }
        }
    }
}
