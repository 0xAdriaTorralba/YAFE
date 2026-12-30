#if UNITY_IOS && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace YAFE.Export {

    /// An H.264 video (.mp4) with the encoder of iOS (Assets/Plugins/iOS/YAFEVideo.mm). No library in the app.
    public sealed class IosVideoWriter : IVideoWriter {

        [DllImport("__Internal")] [return: MarshalAs(UnmanagedType.U1)] static extern bool YAFE_Video_Begin(string path, int width, int height, int fps, int bitsPerSecond);
        [DllImport("__Internal")] [return: MarshalAs(UnmanagedType.U1)] static extern bool YAFE_Video_Ready();
        [DllImport("__Internal")] [return: MarshalAs(UnmanagedType.U1)] static extern bool YAFE_Video_Add(IntPtr rgba);
        [DllImport("__Internal")] static extern void YAFE_Video_Finish();
        [DllImport("__Internal")] static extern int YAFE_Video_State();
        [DllImport("__Internal")] static extern string YAFE_Video_Error();
        [DllImport("__Internal")] static extern void YAFE_Video_Cancel();

        const int Complete = 3, Failed = 4;
        readonly int bytes;

        public string Path { get; }
        public string Error { get; private set; }
        public bool Finished { get { return Check() == Complete; } }

        public IosVideoWriter(string path, int width, int height, int fps) {
            Path = path;
            bytes = width * height * 4;
            // A fractal has fine detail everywhere: 0.4 bits per pixel (25 Mbit/s for 1080p at 30 frames per second).
            if (!YAFE_Video_Begin(path, width, height, fps, (int)(0.4 * width * height * fps))) Error = YAFE_Video_Error() ?? "the encoder did not start";
        }

        int Check() {
            int state = YAFE_Video_State();
            if (state == Failed && Error == null) Error = YAFE_Video_Error() ?? "the encoder failed";
            return state;
        }

        public bool Ready { get { bool ready = YAFE_Video_Ready(); Check(); return ready; } }

        public unsafe void Add(Texture2D frame) {
            NativeArray<byte> data = frame.GetRawTextureData<byte>();
            if (data.Length < bytes) { Error = "a frame has another size"; return; }
            if (!YAFE_Video_Add((IntPtr)data.GetUnsafeReadOnlyPtr())) { Check(); if (Error == null) Error = "a frame was refused"; }
        }

        public void Finish() { YAFE_Video_Finish(); }
        public void Cancel() {
            YAFE_Video_Cancel();
            // A writer that failed leaves its file; the path is always a new file of the app (temporaryCachePath).
            try { System.IO.File.Delete(Path); } catch (Exception) { }
        }
        public void Dispose() { }
    }
}
#endif
