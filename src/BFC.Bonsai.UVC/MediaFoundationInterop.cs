using System;
using System.Runtime.InteropServices;

namespace BFC.Bonsai.UVC
{
    /// <summary>
    /// The minimal Media Foundation surface the frame reader needs. Method order follows the Windows SDK 10.0.19041
    /// headers (mfobjects.h, mfidl.h, mfreadwrite.h): COM calls by vtable slot, so every method is declared in order.
    /// Interfaces that derive from IMFAttributes repeat its 30 methods as placeholders, and the attribute calls are
    /// made through an <see cref="IMFAttributes"/> cast of the same object.
    /// </summary>
    static class MF
    {
        public const int Version = 0x00020070; // MF_SDK_VERSION 0x0002 << 16 | MF_API_VERSION 0x0070
        public const int FirstVideoStream = unchecked((int)0xFFFFFFFC); // MF_SOURCE_READER_FIRST_VIDEO_STREAM
        public const int CurrentTypeIndex = unchecked((int)0xFFFFFFFF); // MF_SOURCE_READER_CURRENT_TYPE_INDEX

        // Source reader stream flags (MF_SOURCE_READER_FLAG).
        public const int ReaderError = 0x1;
        public const int ReaderEndOfStream = 0x2;
        public const int ReaderStreamTick = 0x100;

        public static readonly Guid MediaTypeVideo = new Guid("73646976-0000-0010-8000-00AA00389B71");
        public static readonly Guid VideoFormatRgb32 = new Guid("00000016-0000-0010-8000-00AA00389B71"); // D3DFMT_X8R8G8B8

        public static readonly Guid MT_MAJOR_TYPE = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        public static readonly Guid MT_SUBTYPE = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        public static readonly Guid MT_FRAME_SIZE = new Guid("1652c33d-d6b2-4012-b834-72030849a37d");
        public static readonly Guid MT_FRAME_RATE = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
        public static readonly Guid MT_FRAME_RATE_RANGE_MIN = new Guid("d2e7558c-dc1f-403f-9a72-d28bb1eb3b5e");
        public static readonly Guid MT_FRAME_RATE_RANGE_MAX = new Guid("e3371d41-b4cf-4a05-bd4e-20b88bb2c4d6");
        public static readonly Guid MT_DEFAULT_STRIDE = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");

        public static readonly Guid DEVSOURCE_ATTRIBUTE_SOURCE_TYPE = new Guid("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
        public static readonly Guid DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID = new Guid("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
        public static readonly Guid DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME = new Guid("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");
        public static readonly Guid DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK = new Guid("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f");

        public static readonly Guid SOURCE_READER_ENABLE_ADVANCED_VIDEO_PROCESSING = new Guid("0f81da2c-b537-4672-a8b2-a681b17307a3");
        public static readonly Guid SOURCE_READER_DISCONNECT_MEDIASOURCE_ON_SHUTDOWN = new Guid("56b67165-219e-456d-a22e-2d3004c7fe56");

        public static readonly Guid SampleExtension_DeviceTimestamp = new Guid("8f3e35e7-2dcd-4887-8622-2a58baa652b0");
        public static readonly Guid SampleExtension_Discontinuity = new Guid("9cdf01d9-a0f0-43ba-b077-eaa06cbd728a");
        public static readonly Guid SampleExtension_CaptureMetadata = new Guid("2ebe23a8-faf5-444a-a6a2-eb810880ab5d");
        public static readonly Guid CAPTURE_METADATA_FRAME_RAWSTREAM = new Guid("9252077b-2680-49b9-ae02-b19075973b70");

        [DllImport("mfplat.dll")] public static extern int MFStartup(int version, int flags);
        [DllImport("mfplat.dll")] public static extern int MFShutdown();
        [DllImport("mfplat.dll")] public static extern int MFCreateAttributes(out IMFAttributes attributes, int initialSize);
        [DllImport("mfplat.dll")] public static extern int MFCreateMediaType(out IMFMediaType mediaType);
        [DllImport("mf.dll")] public static extern int MFCreateDeviceSource(IMFAttributes attributes, out IMFMediaSource source);
        [DllImport("mf.dll")] public static extern int MFEnumDeviceSources(IMFAttributes attributes, out IntPtr activates, out int count);
        [DllImport("mfreadwrite.dll")] public static extern int MFCreateSourceReaderFromMediaSource(
            [MarshalAs(UnmanagedType.IUnknown)] object source, IMFAttributes attributes, out IMFSourceReaderEx reader);
        [DllImport("ole32.dll")] public static extern void CoTaskMemFree(IntPtr ptr);

        public static void Check(int hr)
        {
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
        }

        public static IMFAttributes Attributes(object instance) => (IMFAttributes)instance;

        public static int? GetUInt32(object instance, Guid key) =>
            Attributes(instance).GetUINT32(ref key, out var value) == 0 ? value : (int?)null;

        public static long? GetUInt64(object instance, Guid key) =>
            Attributes(instance).GetUINT64(ref key, out var value) == 0 ? value : (long?)null;

        public static Guid? GetGuid(object instance, Guid key) =>
            Attributes(instance).GetGUID(ref key, out var value) == 0 ? value : (Guid?)null;

        public static string? GetString(object instance, Guid key)
        {
            if (Attributes(instance).GetAllocatedString(ref key, out var text, out _) != 0) return null;
            try { return Marshal.PtrToStringUni(text); }
            finally { CoTaskMemFree(text); }
        }

        public static byte[]? GetBlob(object instance, Guid key)
        {
            var attributes = Attributes(instance);
            if (attributes.GetBlobSize(ref key, out var size) != 0) return null;
            var data = new byte[size];
            return attributes.GetBlob(ref key, data, size, out _) == 0 ? data : null;
        }

        /// <summary>Returns the four characters of a FOURCC subtype GUID (e.g. MJPG, YUY2, NV12), or null for any other GUID.</summary>
        public static string? FourCC(Guid subType)
        {
            var bytes = subType.ToByteArray();
            for (var i = 0; i < 4; i++)
            {
                var c = bytes[i];
                if (c < 0x20 || c > 0x7E) return null;
            }
            // The rest of the GUID must be the standard FOURCC base (0000-0010-8000-00AA00389B71).
            var tail = new Guid("00000000-0000-0010-8000-00aa00389b71").ToByteArray();
            for (var i = 4; i < 16; i++)
                if (bytes[i] != tail[i]) return null;
            return new string(new[] { (char)bytes[0], (char)bytes[1], (char)bytes[2], (char)bytes[3] });
        }

        /// <summary>
        /// Opens the video capture source with the given symbolic link (as listed by MFEnumDeviceSources).
        /// The caller must have called MFStartup, and must Shutdown and release the source.
        /// </summary>
        public static IMFMediaSource CreateVideoSource(string symbolicLink)
        {
            Check(MFCreateAttributes(out var attributes, 2));
            try
            {
                var typeKey = DEVSOURCE_ATTRIBUTE_SOURCE_TYPE;
                var vidcap = DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_GUID;
                Check(attributes.SetGUID(ref typeKey, ref vidcap));
                var linkKey = DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK;
                Check(attributes.SetString(ref linkKey, symbolicLink));
                Check(MFCreateDeviceSource(attributes, out var source));
                return source;
            }
            finally
            {
                Marshal.ReleaseComObject(attributes);
            }
        }

        /// <summary>Runs <paramref name="action"/> with the opened source of a camera, then shuts the source down.</summary>
        public static T WithVideoSource<T>(string symbolicLink, Func<IMFMediaSource, T> action)
        {
            Check(MFStartup(Version, 0));
            try
            {
                var source = CreateVideoSource(symbolicLink);
                try { return action(source); }
                finally
                {
                    source.Shutdown();
                    Marshal.ReleaseComObject(source);
                }
            }
            finally
            {
                MFShutdown();
            }
        }

        /// <summary>Splits a packed UINT64 attribute (frame size, frame rate) into its high and low halves.</summary>
        public static (int High, int Low) Split(long packed) => ((int)(packed >> 32), (int)(packed & 0xFFFFFFFF));

        public static long Pack(int high, int low) => ((long)high << 32) | (uint)low;
    }

    [ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFAttributes
    {
        [PreserveSig] int GetItem(ref Guid key, IntPtr value);
        [PreserveSig] int GetItemType(ref Guid key, out int type);
        [PreserveSig] int CompareItem(ref Guid key, IntPtr value, out bool result);
        [PreserveSig] int Compare(IMFAttributes theirs, int matchType, out bool result);
        [PreserveSig] int GetUINT32(ref Guid key, out int value);
        [PreserveSig] int GetUINT64(ref Guid key, out long value);
        [PreserveSig] int GetDouble(ref Guid key, out double value);
        [PreserveSig] int GetGUID(ref Guid key, out Guid value);
        [PreserveSig] int GetStringLength(ref Guid key, out int length);
        [PreserveSig] int GetString(ref Guid key, IntPtr value, int size, out int length);
        [PreserveSig] int GetAllocatedString(ref Guid key, out IntPtr value, out int length);
        [PreserveSig] int GetBlobSize(ref Guid key, out int size);
        [PreserveSig] int GetBlob(ref Guid key, [Out] byte[] buffer, int size, out int written);
        [PreserveSig] int GetAllocatedBlob(ref Guid key, out IntPtr buffer, out int size);
        [PreserveSig] int GetUnknown(ref Guid key, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object value);
        [PreserveSig] int SetItem(ref Guid key, IntPtr value);
        [PreserveSig] int DeleteItem(ref Guid key);
        [PreserveSig] int DeleteAllItems();
        [PreserveSig] int SetUINT32(ref Guid key, int value);
        [PreserveSig] int SetUINT64(ref Guid key, long value);
        [PreserveSig] int SetDouble(ref Guid key, double value);
        [PreserveSig] int SetGUID(ref Guid key, ref Guid value);
        [PreserveSig] int SetString(ref Guid key, [MarshalAs(UnmanagedType.LPWStr)] string value);
        [PreserveSig] int SetBlob(ref Guid key, byte[] buffer, int size);
        [PreserveSig] int SetUnknown(ref Guid key, [MarshalAs(UnmanagedType.IUnknown)] object value);
        [PreserveSig] int LockStore();
        [PreserveSig] int UnlockStore();
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetItemByIndex(int index, out Guid key, IntPtr value);
        [PreserveSig] int CopyAllItems(IMFAttributes destination);
    }

    [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaType
    {
        // IMFAttributes (30 slots), called through an IMFAttributes cast.
        void A00(); void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09();
        void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19();
        void A20(); void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29();
        [PreserveSig] int GetMajorType(out Guid majorType);
        [PreserveSig] int IsCompressedFormat(out bool compressed);
        [PreserveSig] int IsEqual(IMFMediaType other, out int flags);
        [PreserveSig] int GetRepresentation(Guid representation, out IntPtr value);
        [PreserveSig] int FreeRepresentation(Guid representation, IntPtr value);
    }

    [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSample
    {
        // IMFAttributes (30 slots), called through an IMFAttributes cast.
        void A00(); void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09();
        void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19();
        void A20(); void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29();
        [PreserveSig] int GetSampleFlags(out int flags);
        [PreserveSig] int SetSampleFlags(int flags);
        [PreserveSig] int GetSampleTime(out long time);
        [PreserveSig] int SetSampleTime(long time);
        [PreserveSig] int GetSampleDuration(out long duration);
        [PreserveSig] int SetSampleDuration(long duration);
        [PreserveSig] int GetBufferCount(out int count);
        [PreserveSig] int GetBufferByIndex(int index, out IMFMediaBuffer buffer);
        [PreserveSig] int ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
        [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
        [PreserveSig] int RemoveBufferByIndex(int index);
        [PreserveSig] int RemoveAllBuffers();
        [PreserveSig] int GetTotalLength(out int length);
        [PreserveSig] int CopyToBuffer(IMFMediaBuffer buffer);
    }

    [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaBuffer
    {
        [PreserveSig] int Lock(out IntPtr buffer, out int maxLength, out int currentLength);
        [PreserveSig] int Unlock();
        [PreserveSig] int GetCurrentLength(out int length);
        [PreserveSig] int SetCurrentLength(int length);
        [PreserveSig] int GetMaxLength(out int length);
    }

    [ComImport, Guid("7DC9D5F9-9ED9-44ec-9BBF-0600BB589FBB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMF2DBuffer
    {
        [PreserveSig] int Lock2D(out IntPtr scanline0, out int pitch);
        [PreserveSig] int Unlock2D();
        [PreserveSig] int GetScanline0AndPitch(out IntPtr scanline0, out int pitch);
        [PreserveSig] int IsContiguousFormat(out bool contiguous);
        [PreserveSig] int GetContiguousLength(out int length);
        [PreserveSig] int ContiguousCopyTo(IntPtr destination, int length);
        [PreserveSig] int ContiguousCopyFrom(IntPtr source, int length);
    }

    [ComImport, Guid("7FEE9E9A-4A89-47a6-899C-B6A53A70FB67"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFActivate
    {
        // IMFAttributes (30 slots), called through an IMFAttributes cast.
        void A00(); void A01(); void A02(); void A03(); void A04(); void A05(); void A06(); void A07(); void A08(); void A09();
        void A10(); void A11(); void A12(); void A13(); void A14(); void A15(); void A16(); void A17(); void A18(); void A19();
        void A20(); void A21(); void A22(); void A23(); void A24(); void A25(); void A26(); void A27(); void A28(); void A29();
        [PreserveSig] int ActivateObject(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int ShutdownObject();
        [PreserveSig] int DetachObject();
    }

    [ComImport, Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFMediaSource
    {
        // IMFMediaEventGenerator
        void GetEvent(); void BeginGetEvent(); void EndGetEvent(); void QueueEvent();
        [PreserveSig] int GetCharacteristics(out int characteristics);
        void CreatePresentationDescriptor(); void Start(); void Stop(); void Pause();
        [PreserveSig] int Shutdown();
    }

    [ComImport, Guid("7b981cf0-560e-4116-9875-b099895f23d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMFSourceReaderEx
    {
        // IMFSourceReader
        [PreserveSig] int GetStreamSelection(int streamIndex, out bool selected);
        [PreserveSig] int SetStreamSelection(int streamIndex, bool selected);
        [PreserveSig] int GetNativeMediaType(int streamIndex, int mediaTypeIndex, out IMFMediaType mediaType);
        [PreserveSig] int GetCurrentMediaType(int streamIndex, out IMFMediaType mediaType);
        [PreserveSig] int SetCurrentMediaType(int streamIndex, IntPtr reserved, IMFMediaType mediaType);
        [PreserveSig] int SetCurrentPosition(ref Guid timeFormat, IntPtr position);
        [PreserveSig] int ReadSample(int streamIndex, int controlFlags, out int actualStreamIndex, out int streamFlags, out long timestamp, out IMFSample? sample);
        [PreserveSig] int Flush(int streamIndex);
        [PreserveSig] int GetServiceForStream(int streamIndex, ref Guid service, ref Guid iid, out IntPtr instance);
        [PreserveSig] int GetPresentationAttribute(int streamIndex, ref Guid attribute, IntPtr value);
        // IMFSourceReaderEx
        [PreserveSig] int SetNativeMediaType(int streamIndex, IMFMediaType mediaType, out int streamFlags);
        [PreserveSig] int AddTransformForStream(int streamIndex, [MarshalAs(UnmanagedType.IUnknown)] object transform);
        [PreserveSig] int RemoveAllTransformsForStream(int streamIndex);
        [PreserveSig] int GetTransformForStream(int streamIndex, int transformIndex, out Guid category, out IntPtr transform);
    }
}
