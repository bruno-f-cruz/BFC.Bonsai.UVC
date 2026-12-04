using System;
using System.Collections.Generic;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// Exclusive ownership of an open <see cref="UvcDevice"/>. Disposing it closes the camera.
    /// </summary>
    public sealed class UvcDeviceLease : IDisposable
    {
        readonly Action release;
        int released;

        internal UvcDeviceLease(UvcDevice device, Action release)
        {
            Device = device;
            this.release = release;
        }

        /// <summary>Gets the leased device.</summary>
        public UvcDevice Device { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref released, 1) == 0) release();
        }
    }

    /// <summary>
    /// Opens cameras by serial and makes sure each camera is open in at most one place (one node, one camera).
    /// </summary>
    public sealed class UvcDeviceRegistry
    {
        sealed class Entry
        {
            public Entry(string key, UvcDevice device) { Key = key; Device = device; }
            public string Key { get; }
            public UvcDevice Device { get; }
            public int Count;
        }

        readonly object gate = new object();
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        readonly IDeviceEnumerator enumerator;
        readonly ICameraBackendFactory factory;

        /// <summary>Initializes a new instance of the <see cref="UvcDeviceRegistry"/> class.</summary>
        public UvcDeviceRegistry(IDeviceEnumerator enumerator, ICameraBackendFactory factory)
        {
            this.enumerator = enumerator;
            this.factory = factory;
        }

        /// <summary>Gets the registry using the system DirectShow enumerator and OpenCV backend.</summary>
        public static UvcDeviceRegistry Default { get; } =
            new UvcDeviceRegistry(new DirectShowPnpEnumerator(), new DirectShowCameraBackendFactory());

        /// <summary>
        /// Opens the camera with the given serial. Throws if it is not connected, the serial is ambiguous,
        /// or the camera is already open (each camera belongs to one node).
        /// </summary>
        public UvcDeviceLease Acquire(string serial, UvcSettings? settings = null)
        {
            var info = UvcDeviceLocator.Find(serial, enumerator);
            var key = info.Serial.ToUpperInvariant();

            lock (gate)
            {
                if (entries.TryGetValue(key, out var existing) && !existing.Device.IsFaulted)
                    throw new InvalidOperationException(
                        $"Camera '{info.Serial}' is already in use by another node. Each camera can be opened by one node only.");

                var entry = new Entry(key, new UvcDevice(info, settings ?? new UvcSettings(), factory));
                entries[key] = entry;
                return Lease(entry);
            }
        }

        UvcDeviceLease Lease(Entry entry) => new UvcDeviceLease(entry.Device, () => Release(entry));

        void Release(Entry entry)
        {
            lock (gate)
            {
                if (entries.TryGetValue(entry.Key, out var current) && ReferenceEquals(current, entry))
                    entries.Remove(entry.Key);
            }

            entry.Device.Dispose();
        }
    }
}
