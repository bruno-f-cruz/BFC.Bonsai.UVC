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
    /// Opens cameras and makes sure each camera is open in at most one place (one node, one camera).
    /// </summary>
    public sealed class UvcDeviceRegistry
    {
        sealed class Entry
        {
            public Entry(string key, UvcDevice device) { Key = key; Device = device; }
            public string Key { get; }
            public UvcDevice Device { get; }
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

        /// <summary>Gets the registry using Media Foundation to list and open cameras.</summary>
        public static UvcDeviceRegistry Default { get; } =
            new UvcDeviceRegistry(new MediaFoundationEnumerator(), new MediaFoundationCameraBackendFactory());

        /// <summary>Lists the connected cameras with this registry's enumerator.</summary>
        public IReadOnlyList<UvcDeviceInfo> Enumerate() => UvcDeviceLocator.List(enumerator);

        (DateTime Read, IReadOnlyList<UvcDeviceInfo> Devices)? recent;

        /// <summary>
        /// Lists the connected cameras, reusing a list read in the last two seconds. For the property grid, which
        /// redraws every control property often; opening a camera always lists afresh.
        /// </summary>
        internal IReadOnlyList<UvcDeviceInfo> EnumerateRecent()
        {
            var cached = recent;
            if (cached.HasValue && DateTime.UtcNow - cached.Value.Read < TimeSpan.FromSeconds(2)) return cached.Value.Devices;
            var devices = Enumerate();
            recent = (DateTime.UtcNow, devices);
            return devices;
        }

        /// <summary>
        /// Opens the camera with the given <see cref="UvcDeviceInfo.DisplayName"/> (empty for the first camera).
        /// Throws if it is not connected or is already open.
        /// </summary>
        public UvcDeviceLease Acquire(string? deviceName, UvcSettings? settings = null) =>
            Acquire(UvcDeviceLocator.Find(deviceName, Enumerate()), settings);

        /// <summary>
        /// Opens the given camera. Throws if the camera is already open (each camera belongs to one node).
        /// </summary>
        public UvcDeviceLease Acquire(UvcDeviceInfo device, UvcSettings? settings = null)
        {
            if (device == null) throw new ArgumentNullException(nameof(device));
            var key = device.DevicePath.ToUpperInvariant();

            lock (gate)
            {
                if (entries.TryGetValue(key, out var existing) && !existing.Device.IsFaulted)
                    throw new InvalidOperationException(
                        $"Camera '{device.DisplayName}' is already in use by another node. Each camera can be opened by one node only.");

                var entry = new Entry(key, new UvcDevice(device, settings ?? new UvcSettings(), factory));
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
