using System;
using System.Collections.Generic;
using OpenCV.Net;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// The range of values a camera control accepts, as reported by the device.
    /// </summary>
    public sealed class ControlRange
    {
        /// <summary>Initializes a new instance of the <see cref="ControlRange"/> class.</summary>
        public ControlRange(int min, int max, int step, int defaultValue, bool supportsAuto, int? current = null, bool? currentAuto = null)
        {
            Current = current;
            CurrentAuto = currentAuto;
            Min = min;
            Max = max;
            Step = step;
            Default = defaultValue;
            SupportsAuto = supportsAuto;
        }

        /// <summary>Gets the minimum value.</summary>
        public int Min { get; }

        /// <summary>Gets the maximum value.</summary>
        public int Max { get; }

        /// <summary>Gets the step between valid values.</summary>
        public int Step { get; }

        /// <summary>Gets the device default value.</summary>
        public int Default { get; }

        /// <summary>Gets the value the camera had when it was opened, if it could be read.</summary>
        public int? Current { get; }

        /// <summary>Gets whether the control was in automatic mode when the camera was opened, if it could be read.</summary>
        public bool? CurrentAuto { get; }

        /// <summary>Gets a value indicating whether the control has an automatic mode.</summary>
        public bool SupportsAuto { get; }
    }

    /// <summary>
    /// Abstracts an open camera so the device logic can be tested without hardware.
    /// All members are called from the single capture thread that opened the backend.
    /// </summary>
    public interface ICameraBackend : IDisposable
    {
        /// <summary>Gets the ranges of the controls the camera supports, keyed by manual setting name (e.g. Focus).</summary>
        IReadOnlyDictionary<string, ControlRange> Ranges { get; }

        /// <summary>Gets the stream modes the camera reports; empty when unknown (nothing is then validated).</summary>
        IReadOnlyList<VideoFormat> Modes { get; }

        /// <summary>Blocks until the next frame is available; returns null if no frame could be read.</summary>
        IplImage? QueryFrame();

        /// <summary>Sets a control. When <paramref name="auto"/> is true the camera controls the value itself.</summary>
        void SetControl(string name, int value, bool auto);

        /// <summary>Reconfigures the capture stream; null arguments keep the camera default.</summary>
        void ConfigureStream(int? width, int? height, int? frameRate, string? pixelFormat);
    }

    /// <summary>
    /// Opens camera backends.
    /// </summary>
    public interface ICameraBackendFactory
    {
        /// <summary>Opens the camera described by <paramref name="device"/>.</summary>
        ICameraBackend Open(ArducamDeviceInfo device);
    }
}
