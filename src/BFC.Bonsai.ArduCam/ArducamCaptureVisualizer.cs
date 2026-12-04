using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using BFC.Bonsai.ArduCam;
using Bonsai;
using Bonsai.Design;
using Bonsai.Expressions;
using Hexa.NET.ImGui;
using OpenCV.Net;
using OpenTK.Graphics.OpenGL4;

[assembly: TypeVisualizer(typeof(ArducamCaptureVisualizer), Target = typeof(ArducamCapture))]

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// Shows the live video of an <see cref="ArducamCapture"/> together with a Dear ImGui panel to adjust every
    /// camera control. Edits are written to the node's settings, so the node's properties (and the property grid)
    /// follow the panel, and property changes made while running show up in the panel.
    /// </summary>
    public class ArducamCaptureVisualizer : DialogTypeVisualizer
    {
        const float PanelWidth = 360f;
        static readonly TimeSpan GridRefreshInterval = TimeSpan.FromMilliseconds(100);

        readonly object frameGate = new object();
        ImGuiControl? control;
        ArducamCapture? node;
        ControlsViewModel? viewModel;
        IUIService? uiService;
        IplImage? pendingFrame;
        int texture;
        int textureWidth;
        int textureHeight;
        volatile bool gridRefreshRequested;
        readonly Stopwatch sinceGridRefresh = Stopwatch.StartNew();

        /// <inheritdoc/>
        public override void Load(IServiceProvider provider)
        {
            var context = (ITypeVisualizerContext)provider.GetService(typeof(ITypeVisualizerContext));
            var visualizerElement = ExpressionBuilder.GetVisualizerElement(context.Source);
            var element = (ArducamCapture)ExpressionBuilder.GetWorkflowElement(visualizerElement.Builder);
            Initialize(
                element,
                provider.GetService(typeof(IUIService)) as IUIService,
                (IDialogTypeVisualizerService)provider.GetService(typeof(IDialogTypeVisualizerService)));
        }

        internal void Initialize(ArducamCapture capture, IUIService? ui, IDialogTypeVisualizerService? dialog)
        {
            node = capture;
            uiService = ui;

            viewModel = new ControlsViewModel(capture.Settings, name => capture.Device?.GetRange(name));
            viewModel.UiEdited += (sender, e) => gridRefreshRequested = true;

            control = new ImGuiControl { Dock = DockStyle.Fill };
            control.Render += (sender, e) => Draw();
            dialog?.AddControl(control);
        }

        internal int TextureWidth => textureWidth;

        internal ControlsViewModel? ViewModel => viewModel;

        /// <inheritdoc/>
        public override void Show(object value)
        {
            var image = (IplImage)value;
            lock (frameGate)
            {
                pendingFrame?.Dispose();
                pendingFrame = image.Clone();
            }
            control?.Invalidate();
        }

        /// <inheritdoc/>
        public override void Unload()
        {
            control?.Dispose();
            control = null;
            lock (frameGate)
            {
                pendingFrame?.Dispose();
                pendingFrame = null;
            }
            viewModel = null;
            node = null;
        }

        void Draw()
        {
            var model = viewModel;
            if (model == null) return;

            UploadPendingFrame();

            var io = ImGui.GetIO();
            ImGui.SetNextWindowPos(Vector2.Zero);
            ImGui.SetNextWindowSize(io.DisplaySize);
            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoMove |
                                           ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus;
            if (ImGui.Begin("ArducamRoot", flags))
            {
                var available = ImGui.GetContentRegionAvail();
                if (ImGui.BeginChild("video", new Vector2(Math.Max(1f, available.X - PanelWidth), 0f)))
                    DrawVideo();
                ImGui.EndChild();

                ImGui.SameLine();
                if (ImGui.BeginChild("controls", new Vector2(PanelWidth - 8f, 0f)))
                    DrawControls(model);
                ImGui.EndChild();
            }
            ImGui.End();

            RefreshPropertyGridIfNeeded();
        }

        void UploadPendingFrame()
        {
            IplImage? frame;
            lock (frameGate)
            {
                frame = pendingFrame;
                pendingFrame = null;
            }
            if (frame == null) return;

            using (frame)
            {
                var bgr = frame;
                IplImage? converted = null;
                if (frame.Channels == 1)
                {
                    converted = new IplImage(frame.Size, frame.Depth, 3);
                    CV.CvtColor(frame, converted, ColorConversion.Gray2Bgr);
                    bgr = converted;
                }

                try
                {
                    if (bgr.Channels != 3 || bgr.Depth != IplDepth.U8) return;

                    if (texture == 0)
                    {
                        texture = GL.GenTexture();
                        GL.BindTexture(TextureTarget.Texture2D, texture);
                        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
                        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
                        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
                        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
                    }

                    GL.BindTexture(TextureTarget.Texture2D, texture);
                    GL.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
                    GL.PixelStore(PixelStoreParameter.UnpackRowLength, bgr.WidthStep / 3);
                    GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgb, bgr.Width, bgr.Height, 0,
                        OpenTK.Graphics.OpenGL4.PixelFormat.Bgr, PixelType.UnsignedByte, bgr.ImageData);
                    GL.PixelStore(PixelStoreParameter.UnpackRowLength, 0);
                    textureWidth = bgr.Width;
                    textureHeight = bgr.Height;
                }
                finally
                {
                    converted?.Dispose();
                }
            }
        }

        unsafe void DrawVideo()
        {
            if (texture == 0 || textureWidth == 0)
            {
                ImGui.Text("Waiting for camera...");
                return;
            }

            var available = ImGui.GetContentRegionAvail();
            var scale = Math.Min(available.X / textureWidth, available.Y / textureHeight);
            if (scale <= 0f) return;
            var size = new Vector2(textureWidth * scale, textureHeight * scale);
            ImGui.SetCursorPos(ImGui.GetCursorPos() + new Vector2((available.X - size.X) / 2f, (available.Y - size.Y) / 2f));
            ImGui.Image(new ImTextureRef(null, new ImTextureID((ulong)texture)), size);
        }

        void DrawControls(ControlsViewModel model)
        {
            var device = node?.Device;
            ImGui.Text(device != null ? $"Camera {device.Info.Serial}" : "Camera not open");
            DrawPixelFormat();
            DrawResolution();
            DrawStreamStatus();
            if (ImGui.Button("Reset all")) model.ResetAll();
            ImGui.Separator();

            var controls = model.Controls;
            if (controls.Count == 0)
            {
                ImGui.Text("Waiting for camera controls...");
                return;
            }

            foreach (var info in controls)
            {
                ImGui.Text(info.Name);
                if (info.HasAuto)
                {
                    var auto = model.GetAuto(info.Name);
                    if (ImGui.Checkbox("Auto##" + info.Name, ref auto)) model.SetAuto(info.Name, auto);
                    ImGui.SameLine();
                }

                ImGui.BeginDisabled(!model.IsManualEnabled(info.Name));
                var value = model.GetValue(info.Name);
                ImGui.SetNextItemWidth(PanelWidth - 120f);
                if (ImGui.SliderInt("##" + info.Name, ref value, info.Range.Min, info.Range.Max)) model.SetValue(info.Name, value);
                ImGui.EndDisabled();

                ImGui.SameLine();
                if (ImGui.SmallButton("Reset##" + info.Name)) model.Reset(info.Name);
                ImGui.Spacing();
            }
        }

        void DrawPixelFormat()
        {
            var capture = node;
            var device = capture?.Device;
            if (capture == null || device == null) return;
            var formats = device.Modes.Select(m => m.PixelFormat).Distinct().ToList();
            if (formats.Count == 0) return;

            ImGui.SetNextItemWidth(PanelWidth - 120f);
            if (ImGui.BeginCombo("Pixel format", capture.PixelFormat ?? "(camera default)"))
            {
                foreach (var format in formats)
                    if (ImGui.Selectable(format, format == capture.PixelFormat))
                    {
                        // Drop a resolution the new format does not offer, so the camera is never asked for an invalid mode.
                        if (StreamModes.CheckSize(device.Modes, capture.Settings.Get<int?>(SettingNames.Width),
                                capture.Settings.Get<int?>(SettingNames.Height), format) != null)
                            capture.Resolution = null;
                        capture.Settings.Set(SettingNames.PixelFormat, format, ChangeOrigin.Ui);
                        gridRefreshRequested = true;
                    }
                ImGui.EndCombo();
            }
        }

        void DrawResolution()
        {
            var capture = node;
            var device = capture?.Device;
            if (capture == null || device == null || device.Modes.Count == 0) return;

            ImGui.SetNextItemWidth(PanelWidth - 120f);
            if (ImGui.BeginCombo("Resolution", capture.Resolution ?? "(camera default)"))
            {
                foreach (var mode in ResolutionConverter.SupportedModes(device.Modes, capture.PixelFormat))
                {
                    var size = ResolutionConverter.Format(mode.Width, mode.Height);
                    if (ImGui.Selectable(ResolutionConverter.Label(mode), size == capture.Resolution))
                    {
                        capture.Resolution = size;
                        gridRefreshRequested = true;
                    }
                }
                ImGui.EndCombo();
            }
        }

        void DrawStreamStatus()
        {
            var capture = node;
            var device = capture?.Device;
            if (capture == null || device == null) return;

            var width = capture.Settings.Get<int?>(SettingNames.Width);
            var height = capture.Settings.Get<int?>(SettingNames.Height);
            var format = capture.PixelFormat;
            var requestedRate = capture.FrameRate;
            var measured = device.MeasuredFrameRate;
            var mode = StreamModes.Find(device.Modes, width, height, format);

            var requested = (capture.Resolution ?? "default size") + " " + (format ?? "default format") +
                            (requestedRate.HasValue ? $" @ {requestedRate} fps" : "");
            var delivered = textureWidth > 0 ? $"{textureWidth}x{textureHeight} @ {measured:0.0} fps" : "no frames yet";

            var warnings = new System.Collections.Generic.List<string>();
            if (textureWidth > 0 && width.HasValue && height.HasValue && (textureWidth != width || textureHeight != height))
                warnings.Add("the camera is not delivering the requested size");
            if (requestedRate.HasValue && mode != null && mode.MaxFrameRate > 0 && requestedRate > mode.MaxFrameRate + 0.5)
                warnings.Add($"this mode is limited to {mode.MaxFrameRate:0.#} fps");
            if (requestedRate.HasValue && measured > 0 && measured < requestedRate * 0.8)
                warnings.Add("frames arrive slower than requested");

            ImGui.TextWrapped("Requested: " + requested);
            if (warnings.Count == 0)
            {
                ImGui.TextWrapped("Delivered: " + delivered);
            }
            else
            {
                var red = new Vector4(1f, 0.35f, 0.35f, 1f);
                ImGui.TextColored(red, "Delivered: " + delivered);
                foreach (var warning in warnings) ImGui.TextColored(red, "! " + warning);
            }
        }

        void RefreshPropertyGridIfNeeded()
        {
            if (!gridRefreshRequested || sinceGridRefresh.Elapsed < GridRefreshInterval) return;
            gridRefreshRequested = false;
            sinceGridRefresh.Restart();

            // Ask the editor to redraw its property grid, or fall back to a type descriptor refresh.
            if (uiService != null) uiService.SetUIDirty();
            else if (node != null) TypeDescriptor.Refresh(node);
        }
    }
}
