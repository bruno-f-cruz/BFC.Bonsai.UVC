using Hexa.NET.ImGui;
using Hexa.NET.ImGui.Backends.OpenGL3;
using Hexa.NET.ImGui.Backends.Win32;
using HexaGen.Runtime;
using OpenTK;
using OpenTK.Graphics;
using OpenTK.Graphics.OpenGL4;
using System;
using System.Drawing;
using System.Windows.Forms;

// This class has been copied and adapted (ImPlot removed) from the BFC.Bonsai.HexViewer package, itself adapted from
// the Bonsai.Ephys.Design package. Original source: https://github.com/bonsai-rx/ephys/blob/main/src/Bonsai.Ephys.Design/ImGuiControl.cs
// License: MIT License

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// An OpenGL control that hosts a Dear ImGui context and raises <see cref="Render"/> once per painted frame.
    /// </summary>
    internal class ImGuiControl : GLControl, IGLContext
    {
        static readonly object ConfigureEvent = new object();
        static readonly object RenderEvent = new object();
        ImGuiContextPtr guiContext;
        bool disposed;
        bool resizing;

        public ImGuiControl()
        {
            GraphicsContext.ShareContexts = false;
            Size = new Size(960, 540);
        }

        public event EventHandler Configure
        {
            add { Events.AddHandler(ConfigureEvent, value); }
            remove { Events.RemoveHandler(ConfigureEvent, value); }
        }

        /// <summary>Raised inside an active ImGui frame with the OpenGL context current.</summary>
        public event EventHandler Render
        {
            add { Events.AddHandler(RenderEvent, value); }
            remove { Events.RemoveHandler(RenderEvent, value); }
        }

        protected virtual void OnConfigure(EventArgs e)
        {
            if (Events[ConfigureEvent] is EventHandler handler) handler(this, e);
        }

        protected virtual void OnRender(EventArgs e)
        {
            if (Events[RenderEvent] is EventHandler handler) handler(this, e);
        }

        protected override unsafe void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!HasValidContext) return;

            var parentForm = FindForm();
            if (parentForm != null)
            {
                parentForm.ResizeBegin += (sender, args) => resizing = true;
                parentForm.ResizeEnd += (sender, args) => resizing = false;
                parentForm.FormClosing += (sender, args) => MakeCurrent();
            }

            guiContext = ImGui.CreateContext(null);
            ImGui.SetCurrentContext(guiContext);
            ImGuiImplOpenGL3.SetCurrentContext(guiContext);
            ImGuiImplWin32.SetCurrentContext(guiContext);

            var io = ImGui.GetIO();
            io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
            io.IniFilename = null;

            ImGuiImplWin32.InitForOpenGL(Handle.ToPointer());
            ImGuiImplOpenGL3.Init((string)null);
            OnConfigure(EventArgs.Empty);
        }

        public new virtual void MakeCurrent()
        {
            base.MakeCurrent();
            ImGui.SetCurrentContext(guiContext);
            ImGuiImplWin32.SetCurrentContext(guiContext);
            ImGuiImplOpenGL3.SetCurrentContext(guiContext);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!DesignMode && HasValidContext && !resizing && !disposed)
            {
                MakeCurrent();
                ImGuiImplOpenGL3.NewFrame();
                ImGuiImplWin32.NewFrame();
                ImGui.NewFrame();

                OnRender(EventArgs.Empty);

                ImGui.Render();
                GL.Viewport(0, 0, Width, Height);
                GL.ClearColor(Color.Black);
                GL.Clear(ClearBufferMask.ColorBufferBit);
                ImGuiImplOpenGL3.RenderDrawData(ImGui.GetDrawData());

                SwapBuffers();
            }

            base.OnPaint(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (!disposed && guiContext.Handle != null)
            {
                ImGuiImplWin32.SetCurrentContext(guiContext);
                if (ImGuiImplWin32.WndProcHandler(Handle, (uint)m.Msg, (nuint)m.WParam.ToInt64(), m.LParam) != 0)
                    return;
            }

            base.WndProc(ref m);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (HasValidContext && !disposed)
            {
                MakeCurrent();
                ImGuiImplOpenGL3.Shutdown();
                ImGuiImplWin32.Shutdown();
                ImGui.SetCurrentContext(null);
                ImGui.DestroyContext(guiContext);
                disposed = true;
            }

            base.OnHandleDestroyed(e);
        }

        bool IGLContext.IsCurrent => Context.IsCurrent;

        nint INativeContext.GetProcAddress(string procName) => ((IGraphicsContextInternal)Context).GetAddress(procName);

        bool INativeContext.IsExtensionSupported(string extensionName) => true;

        void IGLContext.SwapInterval(int interval) => Context.SwapInterval = interval;

        bool INativeContext.TryGetProcAddress(string procName, out nint procAddress)
        {
            procAddress = ((IGraphicsContextInternal)Context).GetAddress(procName);
            return procAddress != 0;
        }
    }
}
