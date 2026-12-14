using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Xml.Serialization;
using Bonsai;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Produces a sequence of frames from a USB (UVC) camera, with every standard UVC control as a property.
    /// Each frame carries its image and timestamps (see <see cref="UvcDataFrame"/>).
    /// </summary>
    /// <remarks>
    /// Every control is nullable: when left unset the camera keeps its own value. Control values can be
    /// changed while the workflow is running, from properties or from the visualizer, and both stay in sync.
    /// Derive from this class to choose the camera differently (override <see cref="SelectDevice"/>), to set
    /// values in code, or to talk to vendor extension units (override <see cref="OnDeviceOpened"/>).
    /// </remarks>
    [Description("Produces a sequence of frames, with their timestamps, from a USB (UVC) camera.")]
    [WorkflowElementIcon("Bonsai:ElementIcon.Video")] // the icon Bonsai.Vision uses for CameraCapture
    // On the class rather than the assembly: Bonsai reads class visualizer attributes with inheritance, so every
    // public subclass gets the visualizer too.
    [TypeVisualizer(typeof(UvcCaptureVisualizer))]
    public class UvcCapture : Source<UvcDataFrame>
    {
        volatile UvcDevice? device;

        /// <summary>Gets the settings shared with the visualizer. Not serialized.</summary>
        [Browsable(false)]
        [XmlIgnore]
        public UvcSettings Settings { get; } = new UvcSettings();

        /// <summary>Gets the open camera while the workflow is running, otherwise null. Not serialized.</summary>
        [Browsable(false)]
        [XmlIgnore]
        public UvcDevice? Device => device;

        internal UvcDeviceRegistry Registry { get; set; } = UvcDeviceRegistry.Default;

        /// <summary>
        /// Gets or sets the name of the camera to open, as listed in the drop-down. Cameras that share a name are
        /// numbered (" #2", " #3"...) in the order Windows lists them. Leave empty to open the first camera.
        /// When <see cref="SerialNumber"/> is set, the name is only checked against the camera it selects.
        /// </summary>
        [TypeConverter(typeof(UvcDeviceNameConverter))]
        [Category("Device")]
        [Description("The camera to open. The drop-down lists connected cameras; cameras that share a name are numbered. Leave empty for the first camera. When SerialNumber is set, it selects the camera and this name is only checked against it.")]
        public string? DeviceName { get; set; }

        /// <summary>
        /// Gets or sets the USB serial number of the camera to open. When set it selects the camera, which works
        /// whatever port the camera is plugged into; it is an error if no camera, or several, report it.
        /// </summary>
        [TypeConverter(typeof(UvcSerialNumberConverter))]
        [Category("Device")]
        [Description("The USB serial number of the camera to open; it selects the camera on any USB port. The drop-down lists cameras that report one. Leave empty to select by DeviceName.")]
        public string? SerialNumber { get; set; }

        /// <summary>
        /// Gets or sets the stream mode as "FORMAT WIDTHxHEIGHT @ FPS fps", e.g. "MJPG 1920x1080 @ 30 fps".
        /// Changing it restarts the capture.
        /// </summary>
        [TypeConverter(typeof(ModeConverter))]
        [Category("Stream")]
        [Description("The stream mode: pixel format, resolution and frame rate, e.g. MJPG 1920x1080 @ 30 fps. The drop-down lists every mode the camera offers at its highest rate; type a lower rate if the mode supports one. Leave unset for the camera default. Changing it restarts the capture.")]
        public string? Mode
        {
            get => StreamModes.Format(
                Get<string?>(SettingNames.PixelFormat),
                Get<int?>(SettingNames.Width),
                Get<int?>(SettingNames.Height),
                Get<int?>(SettingNames.FrameRate));
            set
            {
                // Validated by ModeConverter in the property grid; an unparsable value clears the mode.
                var parsed = StreamModes.TryParse(value, out var format, out var width, out var height, out var fps);
                Set(SettingNames.PixelFormat, parsed ? format : null);
                Set(SettingNames.Width, parsed ? width : (int?)null);
                Set(SettingNames.Height, parsed ? height : (int?)null);
                Set(SettingNames.FrameRate, parsed ? fps : null);
            }
        }

        /// <summary>Gets or sets a value indicating whether the camera focuses continuously.</summary>
        [Category("Focus")]
        [Description("Enables continuous autofocus. Leave unset to keep the camera's current mode.")]
        [TypeConverter(typeof(AutoValueConverter))]
        public bool? AutoFocus { get => Get<bool?>(SettingNames.AutoFocus); set => Set(SettingNames.AutoFocus, value); }

        /// <summary>Gets or sets the manual focus value.</summary>
        [Category("Focus")]
        [Description("The manual focus value; the range depends on the camera. Setting it selects manual focus unless AutoFocus is on.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Focus { get => Get<int?>(SettingNames.Focus); set => Set(SettingNames.Focus, value); }

        /// <summary>Gets or sets a value indicating whether exposure is automatic.</summary>
        [Category("Exposure")]
        [Description("Enables automatic exposure. Leave unset to keep the camera's current mode.")]
        [TypeConverter(typeof(AutoValueConverter))]
        public bool? AutoExposure { get => Get<bool?>(SettingNames.AutoExposure); set => Set(SettingNames.AutoExposure, value); }

        /// <summary>Gets or sets the manual exposure value in log2 seconds.</summary>
        [Category("Exposure")]
        [Description("The manual exposure value, in log2 seconds on most cameras (e.g. -6 is 1/64 s). Setting it selects manual exposure unless AutoExposure is on.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Exposure { get => Get<int?>(SettingNames.Exposure); set => Set(SettingNames.Exposure, value); }

        /// <summary>Gets or sets the sensor gain.</summary>
        [Category("Exposure")]
        [Description("The sensor gain.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Gain { get => Get<int?>(SettingNames.Gain); set => Set(SettingNames.Gain, value); }

        /// <summary>Gets or sets a value indicating whether white balance is automatic.</summary>
        [Category("Color")]
        [Description("Enables automatic white balance. Leave unset to keep the camera's current mode.")]
        [TypeConverter(typeof(AutoValueConverter))]
        public bool? AutoWhiteBalance { get => Get<bool?>(SettingNames.AutoWhiteBalance); set => Set(SettingNames.AutoWhiteBalance, value); }

        /// <summary>Gets or sets the manual white balance temperature in Kelvin.</summary>
        [Category("Color")]
        [Description("The manual white balance temperature in Kelvin. Setting it selects manual white balance unless AutoWhiteBalance is on.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? WhiteBalance { get => Get<int?>(SettingNames.WhiteBalance); set => Set(SettingNames.WhiteBalance, value); }

        /// <summary>Gets or sets the brightness.</summary>
        [Category("Image")]
        [Description("The image brightness.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Brightness { get => Get<int?>(SettingNames.Brightness); set => Set(SettingNames.Brightness, value); }

        /// <summary>Gets or sets the contrast.</summary>
        [Category("Image")]
        [Description("The image contrast.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Contrast { get => Get<int?>(SettingNames.Contrast); set => Set(SettingNames.Contrast, value); }

        /// <summary>Gets or sets the hue.</summary>
        [Category("Color")]
        [Description("The image hue.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Hue { get => Get<int?>(SettingNames.Hue); set => Set(SettingNames.Hue, value); }

        /// <summary>Gets or sets the saturation.</summary>
        [Category("Color")]
        [Description("The color saturation.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Saturation { get => Get<int?>(SettingNames.Saturation); set => Set(SettingNames.Saturation, value); }

        /// <summary>Gets or sets the sharpness.</summary>
        [Category("Image")]
        [Description("The image sharpness.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Sharpness { get => Get<int?>(SettingNames.Sharpness); set => Set(SettingNames.Sharpness, value); }

        /// <summary>Gets or sets the gamma.</summary>
        [Category("Image")]
        [Description("The gamma correction.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Gamma { get => Get<int?>(SettingNames.Gamma); set => Set(SettingNames.Gamma, value); }

        /// <summary>Gets or sets the backlight compensation.</summary>
        [Category("Image")]
        [Description("The backlight compensation level.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? BacklightCompensation { get => Get<int?>(SettingNames.BacklightCompensation); set => Set(SettingNames.BacklightCompensation, value); }

        /// <summary>Gets or sets the iris (aperture).</summary>
        [Category("Exposure")]
        [Description("The iris (aperture) value. Few webcams have one.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Iris { get => Get<int?>(SettingNames.Iris); set => Set(SettingNames.Iris, value); }

        /// <summary>Gets or sets the power line frequency used to remove light flicker.</summary>
        [Category("Exposure")]
        [Description("Anti-flicker for the mains frequency of the room lights: 0 disabled, 1 is 50 Hz, 2 is 60 Hz, 3 automatic (if the camera supports it).")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? PowerLineFrequency { get => Get<int?>(SettingNames.PowerLineFrequency); set => Set(SettingNames.PowerLineFrequency, value); }

        /// <summary>Gets or sets whether the camera outputs color (1) or monochrome (0).</summary>
        [Category("Color")]
        [Description("1 for color, 0 for monochrome.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? ColorEnable { get => Get<int?>(SettingNames.ColorEnable); set => Set(SettingNames.ColorEnable, value); }

        /// <summary>Gets or sets the zoom.</summary>
        [Category("Framing")]
        [Description("The optical or digital zoom.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Zoom { get => Get<int?>(SettingNames.Zoom); set => Set(SettingNames.Zoom, value); }

        /// <summary>Gets or sets the pan.</summary>
        [Category("Framing")]
        [Description("The pan (often digital, within a zoomed image).")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Pan { get => Get<int?>(SettingNames.Pan); set => Set(SettingNames.Pan, value); }

        /// <summary>Gets or sets the tilt.</summary>
        [Category("Framing")]
        [Description("The tilt (often digital, within a zoomed image).")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Tilt { get => Get<int?>(SettingNames.Tilt); set => Set(SettingNames.Tilt, value); }

        /// <summary>Gets or sets the roll.</summary>
        [Category("Framing")]
        [Description("The image rotation.")]
        [TypeConverter(typeof(ControlValueConverter))]
        public int? Roll { get => Get<int?>(SettingNames.Roll); set => Set(SettingNames.Roll, value); }

        // XmlSerializer writes xsi:nil for unset nullable values; these keep workflow files free of them.
        /// <summary>Determines whether DeviceName is set and should be serialized.</summary>
        public bool ShouldSerializeDeviceName() => !string.IsNullOrEmpty(DeviceName);

        /// <summary>Determines whether SerialNumber is set and should be serialized.</summary>
        public bool ShouldSerializeSerialNumber() => !string.IsNullOrEmpty(SerialNumber);

        /// <summary>Determines whether Mode is set and should be serialized.</summary>
        public bool ShouldSerializeMode() => Mode != null;


        /// <summary>Determines whether AutoFocus is set and should be serialized.</summary>
        public bool ShouldSerializeAutoFocus() => AutoFocus.HasValue;

        /// <summary>Determines whether Focus is set and should be serialized.</summary>
        public bool ShouldSerializeFocus() => Focus.HasValue;

        /// <summary>Determines whether AutoExposure is set and should be serialized.</summary>
        public bool ShouldSerializeAutoExposure() => AutoExposure.HasValue;

        /// <summary>Determines whether Exposure is set and should be serialized.</summary>
        public bool ShouldSerializeExposure() => Exposure.HasValue;

        /// <summary>Determines whether Gain is set and should be serialized.</summary>
        public bool ShouldSerializeGain() => Gain.HasValue;

        /// <summary>Determines whether AutoWhiteBalance is set and should be serialized.</summary>
        public bool ShouldSerializeAutoWhiteBalance() => AutoWhiteBalance.HasValue;

        /// <summary>Determines whether WhiteBalance is set and should be serialized.</summary>
        public bool ShouldSerializeWhiteBalance() => WhiteBalance.HasValue;

        /// <summary>Determines whether Brightness is set and should be serialized.</summary>
        public bool ShouldSerializeBrightness() => Brightness.HasValue;

        /// <summary>Determines whether Contrast is set and should be serialized.</summary>
        public bool ShouldSerializeContrast() => Contrast.HasValue;

        /// <summary>Determines whether Hue is set and should be serialized.</summary>
        public bool ShouldSerializeHue() => Hue.HasValue;

        /// <summary>Determines whether Saturation is set and should be serialized.</summary>
        public bool ShouldSerializeSaturation() => Saturation.HasValue;

        /// <summary>Determines whether Sharpness is set and should be serialized.</summary>
        public bool ShouldSerializeSharpness() => Sharpness.HasValue;

        /// <summary>Determines whether Gamma is set and should be serialized.</summary>
        public bool ShouldSerializeGamma() => Gamma.HasValue;

        /// <summary>Determines whether BacklightCompensation is set and should be serialized.</summary>
        public bool ShouldSerializeBacklightCompensation() => BacklightCompensation.HasValue;

        /// <summary>Determines whether Iris is set and should be serialized.</summary>
        public bool ShouldSerializeIris() => Iris.HasValue;

        /// <summary>Determines whether PowerLineFrequency is set and should be serialized.</summary>
        public bool ShouldSerializePowerLineFrequency() => PowerLineFrequency.HasValue;

        /// <summary>Determines whether ColorEnable is set and should be serialized.</summary>
        public bool ShouldSerializeColorEnable() => ColorEnable.HasValue;

        /// <summary>Determines whether Zoom is set and should be serialized.</summary>
        public bool ShouldSerializeZoom() => Zoom.HasValue;

        /// <summary>Determines whether Pan is set and should be serialized.</summary>
        public bool ShouldSerializePan() => Pan.HasValue;

        /// <summary>Determines whether Tilt is set and should be serialized.</summary>
        public bool ShouldSerializeTilt() => Tilt.HasValue;

        /// <summary>Determines whether Roll is set and should be serialized.</summary>
        public bool ShouldSerializeRoll() => Roll.HasValue;

        T Get<T>(string name) => Settings.Get<T>(name);

        void Set(string name, object? value) => Settings.Set(name, value, ChangeOrigin.Node);

        /// <summary>
        /// Chooses the camera to open from the connected ones. The default selects by <see cref="SerialNumber"/>
        /// and/or <see cref="DeviceName"/> (see <see cref="UvcDeviceLocator.Select"/>). Override it to pick cameras
        /// another way, for example by USB vendor id, or to narrow the list before calling the base. Throw to refuse to start.
        /// </summary>
        /// <param name="devices">The connected cameras, in the order Windows lists them.</param>
        /// <remarks>Also used by the property grid to find the camera whose modes and ranges it shows.</remarks>
        protected virtual UvcDeviceInfo SelectDevice(IReadOnlyList<UvcDeviceInfo> devices) =>
            UvcDeviceLocator.Select(DeviceName, SerialNumber, devices);

        /// <summary>
        /// Called once the camera is acquired, before the first frame. The camera opens on its own capture thread, so
        /// use <see cref="UvcDevice.InvokeAsync(Action{ICameraBackend})"/> to run code against it there, and
        /// <see cref="Settings"/> (or the control properties) to change standard controls. The default does nothing.
        /// </summary>
        /// <param name="device">The device that is opening.</param>
        protected virtual void OnDeviceOpened(UvcDevice device)
        {
        }

        /// <summary>Returns the camera this node would open, or null if it cannot be found now.</summary>
        internal UvcDeviceInfo? TryResolveDevice()
        {
            try { return SelectDevice(Registry.EnumerateRecent()); }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// Opens the selected camera and emits its frames, with their timestamps, until the subscription is disposed.
        /// </summary>
        public override IObservable<UvcDataFrame> Generate()
        {
            return Observable.Create<UvcDataFrame>(observer =>
            {
                UvcDeviceLease lease;
                try
                {
                    lease = Registry.Acquire(SelectDevice(Registry.Enumerate()), Settings);
                }
                catch (Exception ex)
                {
                    observer.OnError(ex);
                    return Disposable.Empty;
                }

                device = lease.Device;
                var subscription = lease.Device.Frames.Subscribe(observer);
                try
                {
                    OnDeviceOpened(lease.Device);
                }
                catch (Exception ex)
                {
                    subscription.Dispose();
                    device = null;
                    lease.Dispose();
                    observer.OnError(ex);
                    return Disposable.Empty;
                }

                return Disposable.Create(() =>
                {
                    subscription.Dispose();
                    device = null;
                    lease.Dispose();
                });
            });
        }
    }
}
