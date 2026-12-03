using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.ArduCam.Tests
{
    [TestClass]
    public class ArducamSettingsTests
    {
        [TestMethod]
        public void Set_RaisesOneChangedEventWithNameValueAndOrigin()
        {
            var settings = new ArducamSettings();
            var events = new List<SettingChangedEventArgs>();
            settings.Changed += (s, e) => events.Add(e);

            settings.Set(SettingNames.Focus, 200, ChangeOrigin.Ui);

            Assert.AreEqual(1, events.Count);
            Assert.AreEqual(SettingNames.Focus, events[0].Name);
            Assert.AreEqual(200, events[0].Value);
            Assert.AreEqual(ChangeOrigin.Ui, events[0].Origin);
            Assert.AreEqual(200, settings.Get<int?>(SettingNames.Focus));
        }

        [TestMethod]
        public void Set_SameValueRaisesNoEvent()
        {
            var settings = new ArducamSettings();
            settings.Set(SettingNames.Gain, 10, ChangeOrigin.Node);
            var count = 0;
            settings.Changed += (s, e) => count++;

            settings.Set(SettingNames.Gain, 10, ChangeOrigin.Ui);

            Assert.AreEqual(0, count);
        }

        [TestMethod]
        public void Set_NullResetsToUnsetAndRaisesEvent()
        {
            var settings = new ArducamSettings();
            settings.Set(SettingNames.Gain, 10, ChangeOrigin.Node);
            var count = 0;
            settings.Changed += (s, e) => count++;

            settings.Set(SettingNames.Gain, null, ChangeOrigin.Node);

            Assert.AreEqual(1, count);
            Assert.IsNull(settings.Get<int?>(SettingNames.Gain));
        }

        [TestMethod]
        public void Set_UnknownNameThrows()
        {
            Assert.ThrowsException<ArgumentException>(() => new ArducamSettings().Set("Nope", 1, ChangeOrigin.Node));
        }

        [TestMethod]
        public void Set_WrongTypeThrows()
        {
            Assert.ThrowsException<ArgumentException>(() => new ArducamSettings().Set(SettingNames.Focus, "text", ChangeOrigin.Node));
        }

        [TestMethod]
        public void Snapshot_IsACopyUnaffectedByLaterSets()
        {
            var settings = new ArducamSettings();
            settings.Set(SettingNames.Brightness, 5, ChangeOrigin.Node);
            var snapshot = settings.Snapshot();

            settings.Set(SettingNames.Brightness, 6, ChangeOrigin.Node);

            Assert.AreEqual(5, snapshot[SettingNames.Brightness]);
        }

        [TestMethod]
        public void ConcurrentSets_EndConsistentWithoutExceptions()
        {
            var settings = new ArducamSettings();
            var names = new[] { SettingNames.Focus, SettingNames.Exposure, SettingNames.Gain, SettingNames.Brightness };
            var tasks = new List<Task>();
            for (var t = 0; t < 8; t++)
            {
                var id = t;
                tasks.Add(Task.Run(() =>
                {
                    for (var i = 0; i < 1000; i++)
                        settings.Set(names[(id + i) % names.Length], id * 1000 + i, id % 2 == 0 ? ChangeOrigin.Node : ChangeOrigin.Ui);
                }));
            }

            Assert.IsTrue(Task.WaitAll(tasks.ToArray(), TimeSpan.FromSeconds(30)), "deadlock suspected");
            var snapshot = settings.Snapshot();
            foreach (var name in names)
                Assert.IsNotNull(snapshot[name], name);
        }

        [TestMethod]
        public void HandlerMayCallSetReentrantlyWithoutDeadlock()
        {
            var settings = new ArducamSettings();
            settings.Changed += (s, e) =>
            {
                if (e.Name == SettingNames.Focus)
                    settings.Set(SettingNames.Gain, 1, ChangeOrigin.Device);
            };

            var done = Task.Run(() => settings.Set(SettingNames.Focus, 3, ChangeOrigin.Ui));

            Assert.IsTrue(done.Wait(TimeSpan.FromSeconds(5)), "re-entrant Set deadlocked");
            Assert.AreEqual(1, settings.Get<int?>(SettingNames.Gain));
        }

        [TestMethod]
        public void HandlerOnOtherThreadCanReadSettingsWhileAnotherThreadSets()
        {
            var settings = new ArducamSettings();
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            {
                settings.Changed += (s, e) => { entered.Set(); release.Wait(TimeSpan.FromSeconds(5)); };
                var setter = Task.Run(() => settings.Set(SettingNames.Focus, 9, ChangeOrigin.Node));
                Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));

                // The lock must not be held while handlers run.
                var reader = Task.Run(() => settings.Get<int?>(SettingNames.Focus));
                Assert.IsTrue(reader.Wait(TimeSpan.FromSeconds(2)), "Get blocked while a handler was running");
                Assert.AreEqual(9, reader.Result);

                release.Set();
                setter.Wait();
            }
        }
    }
}
