using System;
using System.Collections.Generic;
using System.Linq;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Describes one control shown in the visualizer panel.
    /// </summary>
    internal sealed class ControlInfo
    {
        public ControlInfo(string name, ControlRange range, string? autoName)
        {
            Name = name;
            Range = range;
            AutoName = range.SupportsAuto ? autoName : null;
        }

        /// <summary>The manual setting name, e.g. Focus.</summary>
        public string Name { get; }

        public ControlRange Range { get; }

        /// <summary>The matching auto flag setting name (e.g. AutoFocus), or null when there is no auto mode.</summary>
        public string? AutoName { get; }

        public bool HasAuto => AutoName != null;
    }

    /// <summary>
    /// UI-framework-independent logic of the visualizer's controls panel. It holds no copy of the values:
    /// everything is read from and written to <see cref="ArducamSettings"/>, which is how the panel and the
    /// node's properties stay in sync from any thread.
    /// </summary>
    internal sealed class ControlsViewModel
    {
        static readonly (string Name, string? Auto)[] Order =
        {
            (SettingNames.Focus, SettingNames.AutoFocus),
            (SettingNames.Exposure, SettingNames.AutoExposure),
            (SettingNames.Gain, null),
            (SettingNames.WhiteBalance, SettingNames.AutoWhiteBalance),
            (SettingNames.Brightness, null),
            (SettingNames.Contrast, null),
            (SettingNames.Hue, null),
            (SettingNames.Saturation, null),
            (SettingNames.Sharpness, null),
            (SettingNames.Gamma, null),
            (SettingNames.BacklightCompensation, null),
        };

        readonly ArducamSettings settings;
        readonly Func<string, ControlRange?> getRange;

        public ControlsViewModel(ArducamSettings settings, Func<string, ControlRange?> getRange)
        {
            this.settings = settings;
            this.getRange = getRange;
        }

        /// <summary>Raised after the user changed a value through the panel (always on the calling thread).</summary>
        public event EventHandler? UiEdited;

        /// <summary>Gets the controls the connected camera supports; empty until the camera reports its ranges.</summary>
        public IReadOnlyList<ControlInfo> Controls
        {
            get
            {
                var result = new List<ControlInfo>();
                foreach (var (name, auto) in Order)
                {
                    var range = getRange(name);
                    if (range != null) result.Add(new ControlInfo(name, range, auto));
                }
                return result;
            }
        }

        /// <summary>Gets the value to display: the explicit setting, or the device default when unset.</summary>
        public int GetValue(string name)
        {
            var value = settings.Get<int?>(name);
            if (value.HasValue) return value.Value;
            var range = Find(name)?.Range;
            return range?.Current ?? range?.Default ?? 0;
        }

        public bool GetAuto(string name)
        {
            var info = Find(name);
            if (info?.AutoName == null) return false;
            return settings.Get<bool?>(info.AutoName) ?? info.Range.CurrentAuto ?? false;
        }

        public bool IsManualEnabled(string name) => !GetAuto(name);

        public void SetValue(string name, int value)
        {
            var info = Find(name);
            if (info == null) return;

            var range = info.Range;
            var step = Math.Max(1, range.Step);
            value = Math.Max(range.Min, Math.Min(range.Max, value));
            value = range.Min + (value - range.Min) / step * step;

            Write(name, value);
        }

        public void SetAuto(string name, bool auto)
        {
            var autoName = Find(name)?.AutoName;
            if (autoName != null) Write(autoName, auto);
        }

        /// <summary>Sets one control to the camera's default value, with automatic mode on where the control has one.</summary>
        public void Reset(string name)
        {
            var info = Find(name);
            if (info == null) return;

            if (info.AutoName != null) Write(info.AutoName, info.Range.SupportsAuto);
            Write(name, info.Range.Default);
        }

        /// <summary>Sets every control to the camera's default.</summary>
        public void ResetAll()
        {
            foreach (var info in Controls) Reset(info.Name);
        }

        ControlInfo? Find(string name) => Controls.FirstOrDefault(c => c.Name == name);

        void Write(string settingName, object? value)
        {
            if (Equals(settings.Get<object?>(settingName), value)) return;
            settings.Set(settingName, value, ChangeOrigin.Ui);
            UiEdited?.Invoke(this, EventArgs.Empty);
        }
    }
}
