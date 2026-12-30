using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace YAFE.Export {

    /// Takes the frames of a video, in order. A frame is an RGBA32 texture (sRGB values, first row at the bottom).
    public interface IVideoWriter : IDisposable {
        /// The file, or the folder of an image sequence. It can change in Finish.
        string Path { get; }
        /// Null while all is well.
        string Error { get; }
        /// False while the encoder has no room for another frame (ask again in the next frame).
        bool Ready { get; }
        void Add(Texture2D frame);
        /// Closes the file. The video is complete when Finished is true; Error says if it failed.
        void Finish();
        bool Finished { get; }
        /// Stops and deletes what was written.
        void Cancel();
    }

    /// A QuickTime movie (.mov) with one JPEG per frame ("Motion JPEG"). Written here in C#, so it needs no library and no
    /// codec licence, and works on every desktop platform. Every frame is a key frame. The files are large: about 3 to 10
    /// times an H.264 file of the same picture.
    /// Layout: ftyp, mdat (64-bit size), moov. The movie header comes last, so the frames go to the disk as they come.
    /// The frames go to "<file>.part"; the file gets its name when it is complete. So a file that was there before stays
    /// when the video is stopped or fails. A complete movie is never deleted: when the name cannot be used (the older
    /// file is open in a player), it gets a free name, and Path says which one.
    public sealed class MjpegMovWriter : IVideoWriter {

        public const int Quality = 92;

        readonly FileStream file;
        readonly int width, height, fps;
        readonly long mdatStart;
        readonly string part;
        readonly List<uint> sizes = new List<uint>();
        readonly List<long> offsets = new List<long>();
        bool closed;

        public string Path { get; private set; }
        public string Error { get; private set; }
        public bool Ready { get { return true; } }
        public bool Finished { get; private set; }
        public int Frames { get { return sizes.Count; } }

        public MjpegMovWriter(string path, int width, int height, int fps) {
            if (width <= 0 || height <= 0 || width > 65535 || height > 65535) throw new ArgumentOutOfRangeException(nameof(width));
            if (fps <= 0) throw new ArgumentOutOfRangeException(nameof(fps));
            Path = path;
            this.width = width;
            this.height = height;
            this.fps = fps;
            part = FreeName(path + ".part");
            file = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 1 << 16);
            var head = new Atom("ftyp").Text("qt  ").U32(0x200).Text("qt  ");
            head.WriteTo(file);
            mdatStart = file.Position;
            // Size 1: the real size is in the 64 bits after the name. Finish writes it.
            var mdat = new byte[16];
            mdat[3] = 1;
            mdat[4] = (byte)'m'; mdat[5] = (byte)'d'; mdat[6] = (byte)'a'; mdat[7] = (byte)'t';
            file.Write(mdat, 0, mdat.Length);
        }

        /// The path, or "name 2.mov", "name 3.mov", ... when there is a file already.
        static string FreeName(string path) {
            string name = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path) ?? "", System.IO.Path.GetFileNameWithoutExtension(path));
            string free = path;
            for (int i = 2; File.Exists(free); i++) free = name + " " + i.ToString(CultureInfo.InvariantCulture) + System.IO.Path.GetExtension(path);
            return free;
        }

        public void Add(Texture2D frame) {
            if (frame.width != width || frame.height != height) { Error = "a frame has another size"; return; }
            AddJpeg(frame.EncodeToJPG(Quality));
        }

        public void AddJpeg(byte[] jpeg) {
            if (closed || Error != null) return;
            if (jpeg == null || jpeg.Length < 4) { Error = "a frame could not be encoded"; return; }
            try {
                offsets.Add(file.Position);
                sizes.Add((uint)jpeg.Length);
                file.Write(jpeg, 0, jpeg.Length);
            } catch (IOException e) { Error = e.Message; }
        }

        public void Finish() {
            if (closed) return;
            if (Error == null && sizes.Count == 0) Error = "no frames";
            if (Error != null) { Cancel(); return; }
            try {
                long end = file.Position;
                Movie().WriteTo(file);
                file.Position = mdatStart + 8;
                var size = new byte[8];
                Atom.Put64(size, 0, (ulong)(end - mdatStart));
                file.Write(size, 0, 8);
                file.Flush();
                file.Dispose();
                closed = true;
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                Error = e.Message;
                Cancel();
                return;
            }
            // From here the movie is complete.
            Finished = true;
            if (Named(Path) || Named(FreeName(Path))) return;
            Path = part;
        }

        bool Named(string path) {
            try {
                if (File.Exists(path)) File.Replace(part, path, null);
                else File.Move(part, path);
                Path = path;
                return true;
            } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) {
                UnityEngine.Debug.LogWarning("[YAFE-Video] " + path + ": " + e.Message);
                return false;
            }
        }

        public void Cancel() {
            // Dispose writes the rest of the buffer: on a full disk that fails again.
            if (!closed) { closed = true; try { file.Dispose(); } catch (Exception) { } }
            if (!Finished) try { File.Delete(part); } catch (Exception) { }
        }

        public void Dispose() { if (!Finished) Cancel(); }

        // One time unit is one frame.
        Atom Movie() {
            uint n = (uint)sizes.Count, scale = (uint)fps;
            var stsz = new Atom("stsz").U32(0).U32(0).U32(n);
            foreach (uint s in sizes) stsz.U32(s);
            var co64 = new Atom("co64").U32(0).U32(n);
            foreach (long o in offsets) co64.U64((ulong)o);
            var entry = new Atom("jpeg").U32(0).U16(0).U16(1)      // reserved, data reference 1
                .U16(0).U16(0).Text("YAFE").U32(0).U32(0x200)      // version, vendor, temporal and spatial quality
                .U16((ushort)width).U16((ushort)height)
                .U32(0x00480000).U32(0x00480000).U32(0).U16(1)     // 72 dpi, data size, one frame per sample
                .Pascal32("Photo - JPEG").U16(24).U16(0xFFFF);     // name, depth, no colour table
            return new Atom("moov")
                .Add(new Atom("mvhd").U32(0).U32(0).U32(0).U32(scale).U32(n).U32(0x00010000).U16(0x0100).Zero(10).Matrix().Zero(24).U32(2))
                .Add(new Atom("trak")
                    .Add(new Atom("tkhd").U32(3).U32(0).U32(0).U32(1).U32(0).U32(n).Zero(8).U16(0).U16(0).U16(0).U16(0).Matrix()
                        .U32((uint)width << 16).U32((uint)height << 16))
                    .Add(new Atom("mdia")
                        .Add(new Atom("mdhd").U32(0).U32(0).U32(0).U32(scale).U32(n).U16(0x7FFF).U16(0))
                        .Add(new Atom("hdlr").U32(0).Text("mhlr").Text("vide").Zero(12).Pascal("YAFE video"))
                        .Add(new Atom("minf")
                            .Add(new Atom("vmhd").U32(1).U16(0x40).U16(0x8000).U16(0x8000).U16(0x8000))
                            .Add(new Atom("hdlr").U32(0).Text("dhlr").Text("url ").Zero(12).Pascal("YAFE data"))
                            .Add(new Atom("dinf").Add(new Atom("dref").U32(0).U32(1).Add(new Atom("url ").U32(1))))
                            .Add(new Atom("stbl")
                                .Add(new Atom("stsd").U32(0).U32(1).Add(entry))
                                .Add(new Atom("stts").U32(0).U32(1).U32(n).U32(1))
                                .Add(new Atom("stsc").U32(0).U32(1).U32(1).U32(1).U32(1))
                                .Add(stsz)
                                .Add(co64)))));
        }

        // An atom of the QuickTime file format: size (big endian, with these 8 bytes), name, data.
        sealed class Atom {
            readonly string name;
            readonly MemoryStream data = new MemoryStream();

            public Atom(string name) { this.name = name; }

            public Atom U16(ushort v) { data.WriteByte((byte)(v >> 8)); data.WriteByte((byte)v); return this; }
            public Atom U32(uint v) { return U16((ushort)(v >> 16)).U16((ushort)v); }
            public Atom U64(ulong v) { return U32((uint)(v >> 32)).U32((uint)v); }
            public Atom Zero(int n) { for (int i = 0; i < n; i++) data.WriteByte(0); return this; }
            public Atom Text(string s) { foreach (char c in s) data.WriteByte((byte)c); return this; }
            public Atom Pascal(string s) { data.WriteByte((byte)s.Length); return Text(s); }
            public Atom Pascal32(string s) { return Pascal(s).Zero(31 - s.Length); }
            public Atom Matrix() { return U32(0x00010000).Zero(12).U32(0x00010000).Zero(12).U32(0x40000000); }
            public Atom Add(Atom child) { child.WriteTo(data); return this; }

            public void WriteTo(Stream to) {
                var head = new byte[8];
                uint size = (uint)(data.Length + 8);
                for (int i = 0; i < 4; i++) { head[i] = (byte)(size >> (24 - 8 * i)); head[4 + i] = (byte)name[i]; }
                to.Write(head, 0, 8);
                data.WriteTo(to);
            }

            public static void Put64(byte[] b, int at, ulong v) { for (int i = 0; i < 8; i++) b[at + i] = (byte)(v >> (56 - 8 * i)); }
        }
    }

    /// Numbered PNG files in a new folder: frame_00000.png, frame_00001.png, ... Nothing is lost, for an editing program or
    /// ffmpeg ("ffmpeg -framerate 30 -i frame_%05d.png video.mp4").
    public sealed class PngSequenceWriter : IVideoWriter {

        readonly List<string> written = new List<string>();
        readonly bool madeFolder;

        public string Path { get; }
        public string Error { get; private set; }
        public bool Ready { get { return true; } }
        public bool Finished { get; private set; }

        public PngSequenceWriter(string folder) {
            Path = folder;
            madeFolder = !Directory.Exists(folder);
            Directory.CreateDirectory(folder);
        }

        public static string FrameName(int i) { return "frame_" + i.ToString("D5", CultureInfo.InvariantCulture) + ".png"; }

        public void Add(Texture2D frame) {
            if (Finished || Error != null) return;
            byte[] png = frame.EncodeToPNG();
            if (png == null) { Error = "a frame could not be encoded"; return; }
            string file = System.IO.Path.Combine(Path, FrameName(written.Count));
            try {
                // Never over a file that was there before.
                using (var s = new FileStream(file, FileMode.CreateNew, FileAccess.Write)) {
                    written.Add(file);   // now, so a file that is not complete goes away too
                    s.Write(png, 0, png.Length);
                }
            } catch (IOException e) { Error = e.Message; }
        }

        public void Finish() {
            if (Error != null) { Cancel(); return; }
            Finished = true;
        }

        // Only the files of this export, and the folder when this export made it and it is empty.
        public void Cancel() {
            if (Finished) return;
            foreach (string f in written) try { File.Delete(f); } catch (Exception) { }
            written.Clear();
            try { if (madeFolder && Directory.GetFileSystemEntries(Path).Length == 0) Directory.Delete(Path); } catch (Exception) { }
        }

        public void Dispose() { if (!Finished) Cancel(); }
    }
}
