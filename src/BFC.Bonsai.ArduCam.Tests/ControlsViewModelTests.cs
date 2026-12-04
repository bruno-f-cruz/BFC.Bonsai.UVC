using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BFC.Bonsai.ArduCam.Tests
{
    [TestClass]
    public class ControlsViewModelTests
    {
        static readonly Dictionary<string, ControlRange> Ranges = new Dictionary<string, ControlRange>
        {
            [SettingNames.Focus] = new ControlRange(1, 1023, 1, 1, true),
            [SettingNames.Brightness] = new ControlRange(-64, 64, 2, 0, false),
            [SettingNames.Exposure] = new ControlRange(-13, -1, 1, -6, true),
        };

        static ControlsViewModel New(ArducamSettings settings) =>
            new ControlsViewModel(settings, name => Ranges.TryGetValue(name, out var r) ? r : null);

        [TestMethod]
        public void Controls_ListsOnlyControlsTheCameraSupports()
        {
            var vm = New(new ArducamSettings());
            CollectionAssert.AreEquivalent(
                new[] { SettingNames.Focus, SettingNames.Brightness, SettingNames.Exposure },
                vm.Controls.Select(c => c.Name).ToList());
        }

        [TestMethod]
        public void Controls_EmptyUntilCameraReportsRanges()
        {
            var vm = new ControlsViewModel(new ArducamSettings(), name => null);
            Assert.AreEqual(0, vm.Controls.Count);
        }

        [TestMethod]
        public void GetValue_ShowsDeviceDefaultWhenUnsetAndSettingWhenSet()
        {
            var settings = new ArducamSettings();
            var vm = New(settings);
            Assert.AreEqual(0, vm.GetValue(SettingNames.Brightness));

            settings.Set(SettingNames.Brightness, 12, ChangeOrigin.Node);

            Assert.AreEqual(12, vm.GetValue(SettingNames.Brightness));
        }

        [TestMethod]
        public void SetValue_WritesSettingWithUiOriginClampedAndSnappedToStep()
        {
            var settings = new ArducamSettings();
            var origins = new List<ChangeOrigin>();
            settings.Changed += (s, e) => origins.Add(e.Origin);
            var vm = New(settings);

            vm.SetValue(SettingNames.Brightness, 1000);
            Assert.AreEqual(64, settings.Get<int?>(SettingNames.Brightness));

            vm.SetValue(SettingNames.Brightness, 11);
            Assert.AreEqual(10, settings.Get<int?>(SettingNames.Brightness), "snapped to step 2 from min -64");

            CollectionAssert.AreEqual(new[] { ChangeOrigin.Ui, ChangeOrigin.Ui }, origins);
        }

        [TestMethod]
        public void SetValue_RaisesUiEditedOnlyForRealChanges()
        {
            var vm = New(new ArducamSettings());
            var count = 0;
            vm.UiEdited += (s, e) => count++;

            vm.SetValue(SettingNames.Brightness, 10);
            vm.SetValue(SettingNames.Brightness, 10);

            Assert.AreEqual(1, count);
        }

        [TestMethod]
        public void NodeEdits_DoNotRaiseUiEdited()
        {
            var settings = new ArducamSettings();
            var vm = New(settings);
            var count = 0;
            vm.UiEdited += (s, e) => count++;

            settings.Set(SettingNames.Brightness, 10, ChangeOrigin.Node);

            Assert.AreEqual(0, count);
        }

        [TestMethod]
        public void ManualControlIsDisabledWhileAutoIsOn()
        {
            var settings = new ArducamSettings();
            var vm = New(settings);
            Assert.IsTrue(vm.IsManualEnabled(SettingNames.Focus));

            vm.SetAuto(SettingNames.Focus, true);

            Assert.IsFalse(vm.IsManualEnabled(SettingNames.Focus));
            Assert.AreEqual(true, settings.Get<bool?>(SettingNames.AutoFocus));
            Assert.IsTrue(vm.GetAuto(SettingNames.Focus));
        }

        [TestMethod]
        public void SetAuto_IgnoredForControlsWithoutAutoMode()
        {
            var settings = new ArducamSettings();
            var vm = New(settings);

            vm.SetAuto(SettingNames.Brightness, true);

            Assert.IsFalse(vm.Controls.Single(c => c.Name == SettingNames.Brightness).HasAuto);
            Assert.IsFalse(vm.GetAuto(SettingNames.Brightness));
        }

        [TestMethod]
        public void Reset_WritesCameraDefault_AndTurnsAutoOn()
        {
            var settings = new ArducamSettings();
            var vm = New(settings);

            vm.SetValue(SettingNames.Brightness, 30);
            vm.SetAuto(SettingNames.Exposure, false);
            vm.SetValue(SettingNames.Exposure, -10);
            vm.Reset(SettingNames.Brightness);
            vm.Reset(SettingNames.Exposure);

            Assert.AreEqual(0, settings.Get<int?>(SettingNames.Brightness));
            Assert.AreEqual(-6, settings.Get<int?>(SettingNames.Exposure));
            Assert.AreEqual(true, settings.Get<bool?>(SettingNames.AutoExposure));
        }

        [TestMethod]
        public void ResetAll_WritesEveryCameraDefault()
        {
            var settings = new ArducamSettings();
            var vm = New(settings);

            vm.SetValue(SettingNames.Brightness, 30);
            vm.SetAuto(SettingNames.Focus, false);
            vm.ResetAll();

            Assert.AreEqual(0, settings.Get<int?>(SettingNames.Brightness));
            Assert.AreEqual(1, settings.Get<int?>(SettingNames.Focus));
            Assert.AreEqual(true, settings.Get<bool?>(SettingNames.AutoFocus));
        }

        [TestMethod]
        public void UnsetControls_ShowTheCameraCurrentValueAndMode()
        {
            var ranges = new Dictionary<string, ControlRange>
            {
                [SettingNames.Brightness] = new ControlRange(-64, 64, 1, 0, false, current: 40),
                [SettingNames.Exposure] = new ControlRange(-13, -1, 1, -6, true, current: -9, currentAuto: false),
            };
            var vm = new ControlsViewModel(new ArducamSettings(), n => ranges.TryGetValue(n, out var r) ? r : null);
            Assert.AreEqual(40, vm.GetValue(SettingNames.Brightness));
            Assert.AreEqual(-9, vm.GetValue(SettingNames.Exposure));
            Assert.IsFalse(vm.GetAuto(SettingNames.Exposure));
        }
    }
}
