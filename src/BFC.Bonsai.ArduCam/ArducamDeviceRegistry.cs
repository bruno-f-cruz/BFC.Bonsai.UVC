using System;
using System.Collections.Generic;

namespace BFC.Bonsai.ArduCam
{
    /// <summary>
    /// A reference to a shared <see cref="ArducamDevice"/>. Disposing it releases the reference.
    /// </summary>
    public sealed class ArducamDeviceLease : IDisposable
    {
        readonly Action release;
        int released;

        internal ArducamDeviceLease(ArducamDevice device, Action release)
        {
            Device = device;
            this.release = release;
        }

        /// <summary>Gets the leased device.</summary>
        public ArducamDevice Device { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref released, 1) == 0) release();
        }
    }

    /// <summary>
    /// Shares one open <see cref="ArducamDevice"/> per camera serial, reference counted.
    /// </summary>
    public sealed class ArducamDeviceRegistry
    {
        sealed class Entry
        {
            public Entry(string key, ArducamDevice device) { Key = key; Device = device; }
            public string Key { get; }
            public ArducamDevice Device { get; }
            public int Count;
        }

        readonly object gate = new object();
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        readonly IDeviceEnumerator enumerator;
        readonly ICameraBackendFactory factory;

        /// <summary>Initializes a new instance of the <see cref="ArducamDeviceRegistry"/> class.</summary>
        public ArducamDeviceRegistry(IDeviceEnumerator enumerator, ICameraBackendFactory factory)
        {
            this.enumerator = enumerator;
            this.factory = factory;
        }

        /// <summary>Gets the registry using the system DirectShow enumerator and OpenCV backend.</summary>
        public static ArducamDeviceRegistry Default { get; } =
            new ArducamDeviceRegistry(new DirectShowPnpEnumerator(), new DirectShowCameraBackendFactory());

        /// <summary>
        /// Opens (or shares) the camera with the given serial. Throws if it is not connected or the serial is ambiguous.
        /// Sharing a camera between callers requires they use the same settings object.
        /// </summary>
        public ArducamDeviceLease Acquire(string serial, ArducamSettings? settings = null)
        {
            var info = ArducamDeviceLocator.Find(serial, enumerator);
            var key = info.Serial.ToUpperInvariant();

            lock (gate)
            {
                if (entries.TryGetValue(key, out var existing) && !existing.Device.IsFaulted)
                {
                    if (settings != null && !ReferenceEquals(settings, existing.Device.Settings))
                        throw new InvalidOperationException(
                            $"Camera '{info.Serial}' is already in use by another node with different settings.");
                    existing.Count++;
                    return Lease(existing);
                }

                var entry = new Entry(key, new ArducamDevice(info, settings ?? new ArducamSettings(), factory)) { Count = 1 };
                entries[key] = entry;
                return Lease(entry);
            }
        }

        ArducamDeviceLease Lease(Entry entry) => new ArducamDeviceLease(entry.Device, () => Release(entry));

        void Release(Entry entry)
        {
            lock (gate)
            {
                if (--entry.Count > 0) return;
                if (entries.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry))
                    entries.Remove(entry.Key);
            }

            entry.Device.Dispose();
        }
    }
}
