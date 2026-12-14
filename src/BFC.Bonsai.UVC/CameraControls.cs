using System;
using System.Collections.Generic;
using System.Linq;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// The Windows interface through which a camera control is read and written.
    /// </summary>
    public enum ControlInterface
    {
        /// <summary><c>IAMVideoProcAmp</c> on the media source (UVC Processing Unit controls: brightness, gain, white balance...).</summary>
        VideoProcAmp,

        /// <summary><c>IAMCameraControl</c> on the media source (UVC Camera Terminal controls: focus, exposure, zoom...).</summary>
        CameraControl,

        /// <summary>
        /// The kernel streaming video processing property set through <c>IKsControl</c>, for standard UVC controls
        /// that <c>IAMVideoProcAmp</c> does not expose, such as power line frequency.
        /// </summary>
        KsVideoProcAmp,
    }

    /// <summary>
    /// Describes one standard UVC camera control: its setting name, where it lives and its optional automatic mode.
    /// </summary>
    public sealed class CameraControlDescriptor
    {
        internal CameraControlDescriptor(string name, ControlInterface controlInterface, int propertyId, string category, string? autoName = null)
        {
            Name = name;
            Interface = controlInterface;
            PropertyId = propertyId;
            Category = category;
            AutoName = autoName;
        }

        /// <summary>Gets the setting name of the manual value, e.g. Focus (see <see cref="SettingNames"/>).</summary>
        public string Name { get; }

        /// <summary>Gets the setting name of the matching automatic-mode flag, e.g. AutoFocus, or null when there is none.</summary>
        public string? AutoName { get; }

        /// <summary>Gets the interface the control is read and written through.</summary>
        public ControlInterface Interface { get; }

        /// <summary>Gets the property id within <see cref="Interface"/>.</summary>
        public int PropertyId { get; }

        /// <summary>Gets the property grid category of the control.</summary>
        public string Category { get; }
    }

    /// <summary>
    /// The table of every standard UVC control the package knows. The node, the device, the backend and the
    /// visualizer all read this table, so a control added here is supported everywhere.
    /// </summary>
    public static class CameraControls
    {
        // Property ids (strmif.h): VideoProcAmp_Brightness = 0 ... VideoProcAmp_Gain = 9; CameraControl_Pan = 0 ... CameraControl_Focus = 6.
        // KSPROPERTY_VIDEOPROCAMP_POWERLINE_FREQUENCY = 13 is only reachable through IKsControl.
        static readonly CameraControlDescriptor[] Table =
        {
            new CameraControlDescriptor(SettingNames.Focus, ControlInterface.CameraControl, 6, "Focus", SettingNames.AutoFocus),
            new CameraControlDescriptor(SettingNames.Exposure, ControlInterface.CameraControl, 4, "Exposure", SettingNames.AutoExposure),
            new CameraControlDescriptor(SettingNames.Iris, ControlInterface.CameraControl, 5, "Exposure"),
            new CameraControlDescriptor(SettingNames.Gain, ControlInterface.VideoProcAmp, 9, "Exposure"),
            new CameraControlDescriptor(SettingNames.PowerLineFrequency, ControlInterface.KsVideoProcAmp, 13, "Exposure"),
            new CameraControlDescriptor(SettingNames.WhiteBalance, ControlInterface.VideoProcAmp, 7, "Color", SettingNames.AutoWhiteBalance),
            new CameraControlDescriptor(SettingNames.Hue, ControlInterface.VideoProcAmp, 2, "Color"),
            new CameraControlDescriptor(SettingNames.Saturation, ControlInterface.VideoProcAmp, 3, "Color"),
            new CameraControlDescriptor(SettingNames.ColorEnable, ControlInterface.VideoProcAmp, 6, "Color"),
            new CameraControlDescriptor(SettingNames.Brightness, ControlInterface.VideoProcAmp, 0, "Image"),
            new CameraControlDescriptor(SettingNames.Contrast, ControlInterface.VideoProcAmp, 1, "Image"),
            new CameraControlDescriptor(SettingNames.Sharpness, ControlInterface.VideoProcAmp, 4, "Image"),
            new CameraControlDescriptor(SettingNames.Gamma, ControlInterface.VideoProcAmp, 5, "Image"),
            new CameraControlDescriptor(SettingNames.BacklightCompensation, ControlInterface.VideoProcAmp, 8, "Image"),
            new CameraControlDescriptor(SettingNames.Zoom, ControlInterface.CameraControl, 3, "Framing"),
            new CameraControlDescriptor(SettingNames.Pan, ControlInterface.CameraControl, 0, "Framing"),
            new CameraControlDescriptor(SettingNames.Tilt, ControlInterface.CameraControl, 1, "Framing"),
            new CameraControlDescriptor(SettingNames.Roll, ControlInterface.CameraControl, 2, "Framing"),
        };

        static readonly Dictionary<string, CameraControlDescriptor> ByName = Table.ToDictionary(c => c.Name);
        static readonly Dictionary<string, CameraControlDescriptor> ByAutoName =
            Table.Where(c => c.AutoName != null).ToDictionary(c => c.AutoName!);

        /// <summary>Gets every control in display order.</summary>
        public static IReadOnlyList<CameraControlDescriptor> All => Table;

        /// <summary>Returns the control with the given manual setting name, or null.</summary>
        public static CameraControlDescriptor? Find(string name) =>
            name != null && ByName.TryGetValue(name, out var control) ? control : null;

        /// <summary>Returns the control whose automatic-mode flag has the given setting name, or null.</summary>
        public static CameraControlDescriptor? FindByAutoName(string autoName) =>
            autoName != null && ByAutoName.TryGetValue(autoName, out var control) ? control : null;
    }
}
