using System;
using System.Collections;
using System.ComponentModel.Design;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Design;
using Bonsai.Design;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenCV.Net;

namespace BFC.Bonsai.UVC.Tests
{
    /// <summary>
    /// Renders the real visualizer (OpenGL + ImGui) in a window with a fake camera.
    /// Inconclusive when no OpenGL context can be created.
    /// </summary>
    [TestClass]
    public class VisualizerSmokeTests
    {
        sealed class HostService : IDialogTypeVisualizerService
        {
            readonly Form form;
            public ImGuiControl? Control;
            public HostService(Form form) { this.form = form; }

            public void AddControl(Control control)
            {
                Control = (ImGuiControl)control;
                form.Controls.Add(control);
            }
        }

        sealed class CountingUiService : IUIService
        {
            public int SetUiDirtyCalls;
            public void SetUIDirty() => Interlocked.Increment(ref SetUiDirtyCalls);
            public IDictionary Styles => new Hashtable();
            public bool CanShowComponentEditor(object component) => false;
            public IWin32Window GetDialogOwnerWindow() => null!;
            public bool ShowComponentEditor(object component, IWin32Window parent) => false;
            public DialogResult ShowDialog(Form form) => DialogResult.Cancel;
            public void ShowError(Exception ex) { }
            public void ShowError(string message) { }
            public void ShowError(Exception ex, string message) { }
            public DialogResult ShowMessage(string message, string caption, MessageBoxButtons buttons) => DialogResult.OK;
            public void ShowMessage(string message) { }
            public void ShowMessage(string message, string caption) { }
            public bool ShowToolWindow(Guid toolWindow) => false;
        }

        static void RunOnStaThread(Action body)
        {
            // CI runners have no GPU: the GL context is created but the ImGui OpenGL loader fails and the UI thread hangs.
            if (string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase))
                Assert.Inconclusive("No OpenGL on CI runners.");

            Exception? failure = null;
            var inconclusive = false;
            var thread = new Thread(() =>
            {
                try { body(); }
                catch (AssertInconclusiveException) { inconclusive = true; }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(60)), "UI test thread hung");
            if (inconclusive) Assert.Inconclusive("No OpenGL context available.");
            if (failure != null) throw new AssertFailedException(failure.ToString());
        }

        static void Pump(ImGuiControl control, int frames)
        {
            for (var i = 0; i < frames; i++)
            {
                control.Refresh();
                Application.DoEvents();
            }
        }

        [TestMethod]
        public void Visualizer_ShowsColorsAsCaptured()
        {
            RunOnStaThread(() =>
            {
                var node = new UvcCapture
                {
                    SerialNumber = "SN0001",
                    Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), new FakeFactory()),
                };
                using (node.Generate().Subscribe(f => f.Dispose()))
                using (var form = new Form { Width = 1000, Height = 600 })
                {
                    var host = new HostService(form);
                    var visualizer = new UvcCaptureVisualizer();
                    visualizer.Initialize(node, null, host);
                    form.Show();
                    if (!host.Control!.HasValidContext) Assert.Inconclusive("No OpenGL context.");

                    // Pure blue in OpenCV's BGR order, with an odd width to exercise row padding.
                    using (var frame = new IplImage(new Size(63, 48), IplDepth.U8, 3))
                    {
                        frame.Set(new Scalar(255, 0, 0));
                        for (var i = 0; i < 5; i++) { visualizer.Show(frame); Pump(host.Control, 1); }
                    }

                    // The video occupies the left of the window; sample its centre.
                    host.Control.MakeCurrent();
                    var pixel = new byte[4];
                    var x = (host.Control.Width - 360) / 2;
                    var y = host.Control.Height / 2;
                    host.Control.Refresh();
                    OpenTK.Graphics.OpenGL4.GL.ReadBuffer(OpenTK.Graphics.OpenGL4.ReadBufferMode.Front);
                    OpenTK.Graphics.OpenGL4.GL.ReadPixels(x, y, 1, 1, OpenTK.Graphics.OpenGL4.PixelFormat.Rgba, OpenTK.Graphics.OpenGL4.PixelType.UnsignedByte, pixel);
                    Console.WriteLine($"rgba=({pixel[0]},{pixel[1]},{pixel[2]})");
                    Assert.IsTrue(pixel[2] > 200 && pixel[0] < 50 && pixel[1] < 50, $"expected blue, got rgb=({pixel[0]},{pixel[1]},{pixel[2]})");
                    visualizer.Unload();
                }
            });
        }

        [TestMethod]
        public void Visualizer_RendersFrames_PanelEditsReachNodeAndRefreshThePropertyGrid()
        {
            RunOnStaThread(() =>
            {
                var factory = new FakeFactory();
                var node = new UvcCapture
                {
                    SerialNumber = "SN0001",
                    Registry = new UvcDeviceRegistry(new FixedEnumerator("SN0001"), factory),
                };
                using (node.Generate().Subscribe(f => f.Dispose()))
                using (var form = new Form { Width = 1000, Height = 600 })
                {
                    Wait.Until(() => node.Device?.GetRange(SettingNames.Brightness) != null, "camera ranges");

                    var ui = new CountingUiService();
                    var host = new HostService(form);
                    var visualizer = new UvcCaptureVisualizer();
                    visualizer.Initialize(node, ui, host);

                    form.Show();
                    if (!host.Control!.HasValidContext) Assert.Inconclusive("No OpenGL context.");

                    using (var frame = new IplImage(new Size(64, 48), IplDepth.U8, 3))
                    {
                        for (var i = 0; i < 5; i++)
                        {
                            visualizer.Show(frame);
                            Pump(host.Control, 1);
                        }
                    }

                    Assert.AreEqual(64, visualizer.TextureWidth, "frame was not uploaded to the texture");
                    Assert.IsTrue(visualizer.ViewModel!.Controls.Count > 0);

                    // Panel -> node (and therefore property grid).
                    visualizer.ViewModel.SetValue(SettingNames.Brightness, 20);
                    Assert.AreEqual(20, node.Brightness);
                    Thread.Sleep(150);
                    Pump(host.Control, 2);
                    Assert.IsTrue(ui.SetUiDirtyCalls >= 1, "property grid was not asked to refresh");

                    // Node -> panel.
                    node.Brightness = 30;
                    Assert.AreEqual(30, visualizer.ViewModel.GetValue(SettingNames.Brightness));
                    Wait.Until(() => factory.Opened[0].Calls.Contains("set:Brightness=30:manual"), "node edit applied to camera");

                    visualizer.Unload();
                }
            });
        }
    }
}
