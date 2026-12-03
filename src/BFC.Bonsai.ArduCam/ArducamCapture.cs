using System;
using System.ComponentModel;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Xml.Serialization;
using Bonsai;
using OpenCV.Net;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Produces a sequence of images from an Arducam UVC camera selected by the serial number burned into it.
    /// </summary>
    /// <remarks>
    /// Every control is nullable: when left unset the camera keeps its own value. Control values can be
    /// changed while the workflow is running, from properties or from the visualizer, and both stay in sync.
    /// </remarks>
    [Description("Produces a sequence of images from an Arducam USB camera selected by its serial number.")]
    public class ArducamCapture : Source<IplImage>
    {
        volatile ArducamDevice? device;

        /// <summary>Gets the settings shared with the visualizer. Not serialized.</summary>
        [Browsable(false)]
        [XmlIgnore]
        public ArducamSettings Settings { get; } = new ArducamSettings();

        /// <summary>Gets the open camera while the workflow is running, otherwise null. Not serialized.</summary>
        [Browsable(false)]
        [XmlIgnore]
        public ArducamDevice? Device => device;

        internal ArducamDeviceRegistry Registry { get; set; } = ArducamDeviceRegistry.Default;

        /// <summary>Gets or sets the USB serial number burned into the camera to open.</summary>
        [TypeConverter(typeof(ArducamSerialConverter))]
        [Category("Device")]
        [Description("The USB serial number burned into the camera to open. The drop-down lists connected Arducam cameras.")]
        public string? SerialNumber { get; set; }

        /// <summary>Gets or sets the frame size as "WIDTHxHEIGHT", e.g. 1920x1080. Changing it restarts the capture.</summary>
        [TypeConverter(typeof(ResolutionConverter))]
        [Category("Stream")]
        [Description("The frame size as WIDTHxHEIGHT, e.g. 1920x1080. The drop-down lists the sizes the camera supports for the selected PixelFormat. Leave unset for the camera default. Changing it restarts the capture.")]
        public string? Resolution
        {
            get
            {
                var width = Get<int?>(SettingNames.Width);
                var height = Get<int?>(SettingNames.Height);
                return width.HasValue && height.HasValue ? ResolutionConverter.Format(width.Value, height.Value) : null;
            }
            set
            {
                if (ResolutionConverter.TryParse(value, out var width, out var height))
                {
                    Set(SettingNames.Width, width);
                    Set(SettingNames.Height, height);
                }
                else
                {
                    Set(SettingNames.Width, (int?)null);
                    Set(SettingNames.Height, (int?)null);
                }
            }
        }

        /// <summary>Gets or sets the frame rate in frames per second. Changing it restarts the capture.</summary>
        [Category("Stream")]
        [Description("The frame rate in frames per second. Leave unset for the camera default. Changing it restarts the capture.")]
        public int? FrameRate { get => Get<int?>(SettingNames.FrameRate); set => Set(SettingNames.FrameRate, value); }

        /// <summary>Gets or sets the pixel format FOURCC code, such as MJPG or YUY2. Changing it restarts the capture.</summary>
        [TypeConverter(typeof(PixelFormatConverter))]
        [Category("Stream")]
        [Description("The pixel format (FOURCC), e.g. MJPG or YUY2. Leave unset for the camera default. Changing it restarts the capture.")]
        public string? PixelFormat { get => Get<string?>(SettingNames.PixelFormat); set => Set(SettingNames.PixelFormat, value); }

        /// <summary>Gets or sets a value indicating whether the camera focuses continuously.</summary>
        [Category("Focus")]
        [Description("Enables continuous autofocus. Leave unset to keep the camera's current mode.")]
        public bool? AutoFocus { get => Get<bool?>(SettingNames.AutoFocus); set => Set(SettingNames.AutoFocus, value); }

        /// <summary>Gets or sets the manual focus value.</summary>
        [Category("Focus")]
        [Description("The manual focus value (typically 1 to 1023). Setting it selects manual focus unless AutoFocus is on.")]
        public int? Focus { get => Get<int?>(SettingNames.Focus); set => Set(SettingNames.Focus, value); }

        /// <summary>Gets or sets a value indicating whether exposure is automatic.</summary>
        [Category("Exposure")]
        [Description("Enables automatic exposure. Leave unset to keep the camera's current mode.")]
        public bool? AutoExposure { get => Get<bool?>(SettingNames.AutoExposure); set => Set(SettingNames.AutoExposure, value); }

        /// <summary>Gets or sets the manual exposure value in log2 seconds.</summary>
        [Category("Exposure")]
        [Description("The manual exposure value in log2 seconds (e.g. -6 is 1/64 s). Setting it selects manual exposure unless AutoExposure is on.")]
        public int? Exposure { get => Get<int?>(SettingNames.Exposure); set => Set(SettingNames.Exposure, value); }

        /// <summary>Gets or sets the sensor gain.</summary>
        [Category("Exposure")]
        [Description("The sensor gain.")]
        public int? Gain { get => Get<int?>(SettingNames.Gain); set => Set(SettingNames.Gain, value); }

        /// <summary>Gets or sets a value indicating whether white balance is automatic.</summary>
        [Category("Color")]
        [Description("Enables automatic white balance. Leave unset to keep the camera's current mode.")]
        public bool? AutoWhiteBalance { get => Get<bool?>(SettingNames.AutoWhiteBalance); set => Set(SettingNames.AutoWhiteBalance, value); }

        /// <summary>Gets or sets the manual white balance temperature in Kelvin.</summary>
        [Category("Color")]
        [Description("The manual white balance temperature in Kelvin. Setting it selects manual white balance unless AutoWhiteBalance is on.")]
        public int? WhiteBalance { get => Get<int?>(SettingNames.WhiteBalance); set => Set(SettingNames.WhiteBalance, value); }

        /// <summary>Gets or sets the brightness.</summary>
        [Category("Image")]
        [Description("The image brightness.")]
        public int? Brightness { get => Get<int?>(SettingNames.Brightness); set => Set(SettingNames.Brightness, value); }

        /// <summary>Gets or sets the contrast.</summary>
        [Category("Image")]
        [Description("The image contrast.")]
        public int? Contrast { get => Get<int?>(SettingNames.Contrast); set => Set(SettingNames.Contrast, value); }

        /// <summary>Gets or sets the hue.</summary>
        [Category("Image")]
        [Description("The image hue.")]
        public int? Hue { get => Get<int?>(SettingNames.Hue); set => Set(SettingNames.Hue, value); }

        /// <summary>Gets or sets the saturation.</summary>
        [Category("Image")]
        [Description("The color saturation.")]
        public int? Saturation { get => Get<int?>(SettingNames.Saturation); set => Set(SettingNames.Saturation, value); }

        /// <summary>Gets or sets the sharpness.</summary>
        [Category("Image")]
        [Description("The image sharpness.")]
        public int? Sharpness { get => Get<int?>(SettingNames.Sharpness); set => Set(SettingNames.Sharpness, value); }

        /// <summary>Gets or sets the gamma.</summary>
        [Category("Image")]
        [Description("The gamma correction.")]
        public int? Gamma { get => Get<int?>(SettingNames.Gamma); set => Set(SettingNames.Gamma, value); }

        /// <summary>Gets or sets the backlight compensation.</summary>
        [Category("Image")]
        [Description("The backlight compensation level.")]
        public int? BacklightCompensation { get => Get<int?>(SettingNames.BacklightCompensation); set => Set(SettingNames.BacklightCompensation, value); }

        // XmlSerializer writes xsi:nil for unset nullable values; these keep workflow files free of them.
        /// <summary>Determines whether Resolution is set and should be serialized.</summary>
        public bool ShouldSerializeResolution() => Resolution != null;

        /// <summary>Determines whether FrameRate is set and should be serialized.</summary>
        public bool ShouldSerializeFrameRate() => FrameRate.HasValue;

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

        T Get<T>(string name) => Settings.Get<T>(name);

        void Set(string name, object? value) => Settings.Set(name, value, ChangeOrigin.Node);

        /// <summary>
        /// Opens the camera with the configured serial number and emits its frames until the subscription is disposed.
        /// </summary>
        public override IObservable<IplImage> Generate()
        {
            return Observable.Create<IplImage>(observer =>
            {
                ArducamDeviceLease lease;
                try
                {
                    lease = Registry.Acquire(SerialNumber!, Settings);
                }
                catch (Exception ex)
                {
                    observer.OnError(ex);
                    return Disposable.Empty;
                }

                device = lease.Device;
                var subscription = lease.Device.Frames.Subscribe(observer);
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
