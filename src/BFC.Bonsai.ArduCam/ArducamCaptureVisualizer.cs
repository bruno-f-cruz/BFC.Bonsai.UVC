using System;
using System.ComponentModel;
using System.Diagnostics;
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
        System.Collections.Generic.IReadOnlyList<string>? supportedFormats;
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
            if (textureWidth > 0) ImGui.Text($"{textureWidth} x {textureHeight}");
            DrawPixelFormat();
            DrawResolution();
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
            if (capture == null) return;
            if (supportedFormats == null && capture.Device != null)
                supportedFormats = PixelFormatConverter.Supported(capture.Device.Info.Serial);
            if (supportedFormats == null) return;

            var current = capture.PixelFormat ?? "(camera default)";
            ImGui.SetNextItemWidth(PanelWidth - 120f);
            if (ImGui.BeginCombo("Pixel format", current))
            {
                foreach (var format in supportedFormats)
                    if (ImGui.Selectable(format, format == capture.PixelFormat))
                        {
                        capture.Settings.Set(SettingNames.PixelFormat, format, ChangeOrigin.Ui);
                        gridRefreshRequested = true;
                    }
                ImGui.EndCombo();
            }
        }

        void DrawResolution()
        {
            var capture = node;
            if (capture?.Device == null) return;

            var current = capture.Resolution ?? "(camera default)";
            ImGui.SetNextItemWidth(PanelWidth - 120f);
            if (ImGui.BeginCombo("Resolution", current))
            {
                // Re-read on open: the valid sizes depend on the selected pixel format.
                foreach (var size in ResolutionConverter.Supported(capture.Device.Info.Serial, capture.PixelFormat))
                    if (ImGui.Selectable(size, size == capture.Resolution))
                    {
                        capture.Resolution = size;
                        gridRefreshRequested = true;
                    }
                ImGui.EndCombo();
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
