using System.Runtime.InteropServices;

namespace Tracker.Desktop;

internal static class RecordingPermission
{
    internal static Task RequireMicrophoneAsync() => OperatingSystem.IsMacOS()
        ? MacMicrophone.RequireAsync()
        : Task.CompletedTask;

    private static class MacMicrophone
    {
        private const string ObjectiveC = "/usr/lib/libobjc.A.dylib";
        private const string PermissionDenied =
            "Allow Tracker to use the microphone in System Settings > Privacy & Security > Microphone, then try again.";
        private static readonly object Gate = new();
        private static readonly Lazy<nint> Framework = new(() => NativeLibrary.Load(
            "/System/Library/Frameworks/AVFoundation.framework/AVFoundation"));
        private static readonly Lazy<nint> CompletionBlock = new(CreateCompletionBlock);
        private static readonly BlockCallback Callback = PermissionCompleted;
        private static TaskCompletionSource<bool>? pending;

        internal static async Task RequireAsync()
        {
            nint mainBundle = Send(GetClass("NSBundle"), Selector("mainBundle"));
            nint usageKey = SendString(GetClass("NSString"), Selector("stringWithUTF8String:"),
                "NSMicrophoneUsageDescription");
            if (SendValue(mainBundle, Selector("objectForInfoDictionaryKey:"), usageKey) == 0)
                throw new IOException("Open Tracker from its macOS app bundle to record audio.");

            nint mediaTypeAddress = NativeLibrary.GetExport(Framework.Value, "AVMediaTypeAudio");
            nint audio = Marshal.ReadIntPtr(mediaTypeAddress);
            // Loading AVFoundation registers AVCaptureDevice with the Objective-C runtime.
            nint device = GetClass("AVCaptureDevice");
            nint status = SendValue(device, Selector("authorizationStatusForMediaType:"), audio);
            if (status == 3) // AVAuthorizationStatusAuthorized
                return;

            if (status != 0 || !await RequestAsync(device, audio)) // AVAuthorizationStatusNotDetermined
                throw new UnauthorizedAccessException(PermissionDenied);
        }

        private static Task<bool> RequestAsync(nint device, nint audio)
        {
            nint block = CompletionBlock.Value;
            TaskCompletionSource<bool> request;
            lock (Gate)
            {
                if (pending != null)
                    return pending.Task;

                request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                pending = request;
            }

            Request(device, Selector("requestAccessForMediaType:completionHandler:"), audio, block);
            return request.Task;
        }

        private static void PermissionCompleted(nint block, byte granted)
        {
            lock (Gate)
            {
                pending?.TrySetResult(granted != 0);
                pending = null;
            }
        }

        private static nint CreateCompletionBlock()
        {
            // AVFoundation copies its completion block. A global block and its descriptor
            // have process lifetime and are safe to invoke from Apple's background queue.
            nint system = NativeLibrary.Load("/usr/lib/libSystem.B.dylib");
            nint descriptor = Marshal.AllocHGlobal(Marshal.SizeOf<BlockDescriptor>());
            Marshal.StructureToPtr(new BlockDescriptor { Size = (nuint)Marshal.SizeOf<NativeBlock>() },
                descriptor, false);

            var block = new NativeBlock
            {
                Isa = NativeLibrary.GetExport(system, "_NSConcreteGlobalBlock"),
                Flags = 1 << 28, // BLOCK_IS_GLOBAL
                Invoke = Marshal.GetFunctionPointerForDelegate(Callback),
                Descriptor = descriptor
            };

            nint pointer = Marshal.AllocHGlobal(Marshal.SizeOf<NativeBlock>());
            Marshal.StructureToPtr(block, pointer, false);
            return pointer;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BlockDescriptor
        {
            internal nuint Reserved;
            internal nuint Size;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeBlock
        {
            internal nint Isa;
            internal int Flags;
            internal int Reserved;
            internal nint Invoke;
            internal nint Descriptor;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void BlockCallback(nint block, byte granted);

        [DllImport(ObjectiveC, EntryPoint = "objc_getClass")]
        private static extern nint GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(ObjectiveC, EntryPoint = "sel_registerName")]
        private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern nint Send(nint receiver, nint selector);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern nint SendValue(nint receiver, nint selector, nint value);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern nint SendString(nint receiver, nint selector,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string value);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern void Request(nint receiver, nint selector, nint audio, nint callback);
    }
}
