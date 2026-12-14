using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using BFC.Bonsai.UVC;

/// <summary>
/// Captures from an Arducam USB camera module, with defaults and focus set in code.
/// </summary>
[Description("Captures from an Arducam USB camera module.")]
public class ArducamCapture : UvcCapture
{
    // USB ids of the Arducam 8MP IMX179 module (Sonix bridge). Check yours in Device Manager:
    // the camera's Details tab, "Hardware Ids", shows USB\VID_xxxx&PID_xxxx.
    const ushort VendorId = 0x0C45;
    const ushort ProductId = 0x6366;

    public ArducamCapture()
    {
        // 1. Values set in code. These are the defaults every new node starts with; they are ordinary
        //    properties, so the property grid, saved workflows and the visualizer can still change them.
        AutoFocus = false;
        AutoExposure = true;
        PowerLineFrequency = 2; // 60 Hz mains: removes flicker under fluorescent lights.
    }

    /// <summary>Gets or sets the focus to use when the workflow starts, as a fraction of the camera's range.</summary>
    [Category("Focus")]
    [Description("If set, the focus to apply when the camera opens, from 0 (one end of the range) to 1 (the other). Overrides Focus.")]
    public double? FocusFraction { get; set; }

    // 2. The lookup override: only consider Arducam modules, then let the usual SerialNumber / DeviceName rules
    //    choose among them. With a single Arducam connected, both can be left empty.
    protected override UvcDeviceInfo SelectDevice(IReadOnlyList<UvcDeviceInfo> devices)
    {
        var arducams = devices.Where(d => d.Vid == VendorId && d.Pid == ProductId).ToList();
        if (arducams.Count == 0)
            throw new InvalidOperationException("No Arducam camera is connected.");
        return base.SelectDevice(arducams);
    }

    // 3. Code that needs the open camera: it runs on the camera's capture thread, before the first frame.
    protected override void OnDeviceOpened(UvcDevice device)
    {
        var fraction = FocusFraction;
        device.InvokeAsync(backend =>
        {
            if (!backend.Ranges.TryGetValue(SettingNames.Focus, out var range)) return;
            Trace.TraceInformation($"{device.Info.DisplayName}: focus {range.Min}..{range.Max}, now {range.Current}.");

            if (fraction.HasValue)
            {
                // Writing a property updates the shared settings: the camera, the property grid and the
                // visualizer all follow, exactly as if the user had typed the value.
                var clamped = Math.Max(0, Math.Min(1, fraction.Value));
                AutoFocus = false;
                Focus = range.Min + (int)Math.Round(clamped * (range.Max - range.Min));
            }
        });
    }
}
