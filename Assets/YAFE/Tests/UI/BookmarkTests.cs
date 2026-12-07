using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using YAFE.UI;

namespace YAFE.Tests.UI {

    // The bookmark list: add, rename, delete, the limit, its JSON format and the checks on a file.
    public class BookmarkTests {

        // The header of a JPG file (JFIF segment, then a frame segment with the size): enough for the thumbnail check.
        static byte[] JpgHeader(int width, int height) {
            return new byte[] {
                0xFF, 0xD8,
                0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
                0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width,
                0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
                0xFF, 0xD9
            };
        }

        static byte[] PngHeader(int width, int height) {
            return new byte[] {
                0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52,
                (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
                (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
                8, 2, 0, 0, 0
            };
        }

        static readonly string Jpg = Convert.ToBase64String(JpgHeader(160, 160));

        static ViewLinkState Seahorse() {
            return new ViewLinkState {
                page = ViewLinkState.PageCpu2D, mx = -0.7453, my = 0.1127, mz = 0.0325,
                jx = 0.0, jy = 0.0, jz = 2.0, cr = -0.8, ci = 0.156,
                family = "Polynomial", algorithm = "Escape Algorithm", colormap = "Ultra Fractal", iterations = 600, degree = 2
            };
        }

        static string Hash(double mx = -0.7453) {
            var s = Seahorse();
            s.mx = mx;
            return ViewLink.Encode(s);
        }

        // ---- list ----

        [Test]
        public void AddPutsTheNewestFirstAndKeepsTheView() {
            var store = new BookmarkStore();
            var a = store.Add("First", Hash(-0.5), Jpg, 100);
            var b = store.Add("Second", Hash(-0.6), null, 200);
            Assert.IsNotNull(a);
            Assert.IsNotNull(b);
            Assert.AreEqual(2, store.Count);
            Assert.AreSame(b, store.Items[0]);
            Assert.AreSame(a, store.Items[1]);
            Assert.AreEqual("First", a.name);
            Assert.AreEqual(100, a.created);
            Assert.AreEqual(Jpg, a.thumb);
            Assert.AreEqual("", b.thumb);
            Assert.AreNotEqual(a.id, b.id);
            Assert.IsTrue(BookmarkStore.IsValidId(a.id), a.id);
            var view = BookmarkStore.StateOf(a);
            Assert.AreEqual(ViewLinkState.PageCpu2D, view.page);
            Assert.AreEqual(-0.5, view.mx);
            Assert.AreEqual(0.0325, view.mz);
            Assert.AreEqual(600, view.iterations);
        }

        [Test]
        public void AddRefusesAHashThatIsNotAView() {
            var store = new BookmarkStore();
            Assert.IsNull(store.Add("x", null, null, 1));
            Assert.IsNull(store.Add("x", "", null, 1));
            Assert.IsNull(store.Add("x", "hello", null, 1));
            Assert.IsNull(store.Add("x", "v=2&t=cpu2d&mx=0", null, 1));
            Assert.IsNull(store.Add("x", "v=1&t=nopage", null, 1));
            Assert.IsNull(store.Add("x", "v=1&t=cpu2d&cm=" + new string('a', BookmarkStore.MaxHashLength), null, 1));
            Assert.AreEqual(0, store.Count);
        }

        [Test]
        public void AddStoresTheCanonicalHash() {
            var store = new BookmarkStore();
            // Unknown keys are dropped and values are clamped, as for a shared link.
            var b = store.Add("x", "#v=1&t=gpu2d&mx=9&unknown=1&it=5", null, 1);
            Assert.IsNotNull(b);
            Assert.AreEqual("v=1&t=gpu2d&w=m&mx=2&it=10", b.hash);
        }

        [Test]
        public void AnEmptyNameGetsTheDefaultNameOfTheView() {
            var store = new BookmarkStore();
            var b = store.Add("   ", Hash(), null, 1);
            Assert.AreEqual("Mandelbrot -0.7453 + 0.1127i", b.name);
        }

        [Test]
        public void TheListStopsAtTheLimit() {
            var store = new BookmarkStore();
            for (int i = 0; i < BookmarkStore.MaxCount; i++) {
                Assert.IsNotNull(store.Add("b" + i, Hash(), null, i), "bookmark " + i);
            }
            Assert.IsTrue(store.IsFull);
            Assert.IsNull(store.Add("one more", Hash(), null, 1));
            Assert.AreEqual(BookmarkStore.MaxCount, store.Count);
            Assert.AreEqual(BookmarkStore.MaxCount, store.Items.Select(b => b.id).Distinct().Count(), "unique ids");
            Assert.IsTrue(store.Delete(store.Items[0].id));
            Assert.IsFalse(store.IsFull);
            Assert.IsNotNull(store.Add("fits again", Hash(), null, 1));
        }

        [Test]
        public void RenameChangesOnlyTheName() {
            var store = new BookmarkStore();
            var b = store.Add("Old", Hash(), Jpg, 5);
            string hash = b.hash;
            Assert.IsTrue(store.Rename(b.id, "  New\tname  "));
            Assert.AreEqual("New name", b.name);
            Assert.AreEqual(hash, b.hash);
            Assert.AreEqual(Jpg, b.thumb);
            Assert.IsFalse(store.Rename(b.id, "   "), "an empty name is refused");
            Assert.AreEqual("New name", b.name);
            Assert.IsFalse(store.Rename("no-such-id", "x"));
            Assert.IsFalse(store.Rename(null, "x"));
        }

        [Test]
        public void DeleteRemovesOneBookmark() {
            var store = new BookmarkStore();
            var a = store.Add("a", Hash(), null, 1);
            var b = store.Add("b", Hash(), null, 2);
            Assert.IsTrue(store.Delete(a.id));
            Assert.AreEqual(1, store.Count);
            Assert.AreSame(b, store.Items[0]);
            Assert.IsNull(store.Find(a.id));
            Assert.IsFalse(store.Delete(a.id), "already deleted");
            Assert.IsFalse(store.Delete(""));
        }

        [Test]
        public void SetThumbAcceptsOnlySmallImages() {
            var store = new BookmarkStore();
            var b = store.Add("a", Hash(), null, 1);
            Assert.IsTrue(store.SetThumb(b.id, Jpg));
            Assert.AreEqual(Jpg, b.thumb);
            Assert.IsFalse(store.SetThumb(b.id, "not base64 !!"));
            Assert.IsFalse(store.SetThumb(b.id, Convert.ToBase64String(new byte[64])), "not an image");
            Assert.IsFalse(store.SetThumb(b.id, new string('A', BookmarkStore.MaxThumbChars + 4)), "too large");
            Assert.AreEqual(Jpg, b.thumb, "a refused image keeps the old one");
            Assert.IsTrue(store.SetThumb(b.id, null));
            Assert.AreEqual("", b.thumb);
            Assert.IsFalse(store.SetThumb("no-such-id", Jpg));
        }

        [Test]
        public void PngThumbnailsAreAccepted() {
            Assert.IsTrue(BookmarkStore.IsValidThumb(Convert.ToBase64String(PngHeader(160, 160))));
            Assert.IsFalse(BookmarkStore.IsValidThumb(""));
            Assert.IsFalse(BookmarkStore.IsValidThumb(null));
        }

        [Test]
        public void TheImageSizeComesFromTheFileHeader() {
            Assert.IsTrue(BookmarkStore.TryReadImageSize(JpgHeader(160, 120), out int w, out int h));
            Assert.AreEqual(160, w);
            Assert.AreEqual(120, h);
            Assert.IsTrue(BookmarkStore.TryReadImageSize(PngHeader(256, 300), out w, out h));
            Assert.AreEqual(256, w);
            Assert.AreEqual(300, h);

            Assert.IsFalse(BookmarkStore.TryReadImageSize(null, out w, out h));
            Assert.IsFalse(BookmarkStore.TryReadImageSize(new byte[0], out w, out h));
            Assert.IsFalse(BookmarkStore.TryReadImageSize(new byte[64], out w, out h), "not an image");
            Assert.IsFalse(BookmarkStore.TryReadImageSize(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, out w, out h), "JPG without a frame");
            Assert.IsFalse(BookmarkStore.TryReadImageSize(JpgHeader(160, 160).Take(26).ToArray(), out w, out h), "cut in the frame");
            Assert.IsFalse(BookmarkStore.TryReadImageSize(PngHeader(160, 160).Take(20).ToArray(), out w, out h), "cut in the header");
            Assert.IsFalse(BookmarkStore.TryReadImageSize(JpgHeader(0, 160), out w, out h), "no width");
        }

        [Test]
        public void AThumbnailThatAsksForALargeTextureIsRefused() {
            int max = BookmarkStore.MaxThumbPixels;
            Assert.IsTrue(BookmarkStore.IsSmallImage(JpgHeader(max, max)));
            Assert.IsFalse(BookmarkStore.IsSmallImage(JpgHeader(max + 1, 100)));
            Assert.IsFalse(BookmarkStore.IsSmallImage(JpgHeader(100, 20000)));
            Assert.IsFalse(BookmarkStore.IsSmallImage(PngHeader(100000, 100000)));
            Assert.IsFalse(BookmarkStore.IsSmallImage(PngHeader(0x7FFFFFFF, 16)));
            Assert.IsFalse(BookmarkStore.IsValidThumb(Convert.ToBase64String(JpgHeader(8000, 8000))));
            var store = new BookmarkStore();
            var b = store.Add("a", Hash(), Convert.ToBase64String(PngHeader(4096, 4096)), 1);
            Assert.AreEqual("", b.thumb, "the bookmark is kept without the picture");
        }

        // ---- JSON ----

        [Test]
        public void JsonRoundTripKeepsEveryField() {
            var store = new BookmarkStore();
            store.Add("Plain", Hash(-0.5), Jpg, 1796600000L);
            store.Add("Quotes \" and \\ and {braces}", Hash(-0.6), null, 12);
            store.Add("Vall d'Elefants \u00e0\u00e9\u00ef \u2603", ViewLink.Encode(new ViewLinkState {
                page = ViewLinkState.PageGpu3D, type3D = "Mandelbulb", degree = 8,
                position = new[] { 1.35f, 1f, -1.72f }, rotation = new[] { 0f, 0f, 0f, 1f }
            }), null, 3);

            var back = BookmarkStore.FromJson(store.ToJson(), out var report);
            Assert.IsFalse(report.unreadable);
            Assert.AreEqual(0, report.dropped);
            Assert.AreEqual(0, report.repaired);
            Assert.AreEqual(store.Count, back.Count);
            for (int i = 0; i < store.Count; i++) {
                Assert.AreEqual(store.Items[i].id, back.Items[i].id, "id " + i);
                Assert.AreEqual(store.Items[i].name, back.Items[i].name, "name " + i);
                Assert.AreEqual(store.Items[i].hash, back.Items[i].hash, "hash " + i);
                Assert.AreEqual(store.Items[i].created, back.Items[i].created, "created " + i);
                Assert.AreEqual(store.Items[i].thumb, back.Items[i].thumb, "thumb " + i);
            }
            Assert.AreEqual(store.ToJson(), back.ToJson(), "a second round trip changes nothing");
        }

        [Test]
        public void JsonUsesTheSameNumbersOnEveryLocale() {
            var before = Thread.CurrentThread.CurrentCulture;
            try {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("es-ES"); // decimal comma
                var store = new BookmarkStore();
                store.Add("a", Hash(-0.7453), null, 1);
                string json = store.ToJson();
                StringAssert.Contains("mx=-0.7453", json);
                var back = BookmarkStore.FromJson(json, out _);
                Assert.AreEqual(-0.7453, BookmarkStore.StateOf(back.Items[0]).mx);
                Assert.AreEqual("Mandelbrot -0.7453 + 0.1127i", BookmarkText.DefaultName(Seahorse()));
                Assert.AreEqual("CPU 2D, Mandelbrot view, zoom 62x", BookmarkText.Subtitle(Seahorse()));
            } finally {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        [Test]
        public void AnEmptyTextIsAnEmptyList() {
            foreach (string json in new[] { null, "", "   \n" }) {
                var store = BookmarkStore.FromJson(json, out var report);
                Assert.AreEqual(0, store.Count);
                Assert.IsFalse(report.unreadable);
            }
        }

        [Test]
        public void TextThatIsNotTheFormatIsUnreadable() {
            string[] bad = {
                "not json", "{", "[]", "{}", "42", "{\"version\":2,\"bookmarks\":[]}",
                "{\"bookmarks\":[{\"hash\":\"v=1&t=cpu2d&mx=0\"}]}"
            };
            foreach (string json in bad) {
                var store = BookmarkStore.FromJson(json, out var report);
                Assert.AreEqual(0, store.Count, json);
                Assert.IsTrue(report.unreadable, json);
            }
        }

        [Test]
        public void EntriesWithoutAViewAreDropped() {
            string json = "{\"version\":1,\"bookmarks\":["
                + "{\"id\":\"a1\",\"name\":\"Good\",\"hash\":\"v=1&t=cpu2d&mx=0.25&my=0&mz=0.5\",\"created\":7,\"thumb\":\"\"},"
                + "{\"id\":\"a2\",\"name\":\"No hash\"},"
                + "{\"id\":\"a3\",\"name\":\"Other version\",\"hash\":\"v=9&t=cpu2d\"},"
                + "{\"id\":\"a4\",\"name\":\"Not a link\",\"hash\":\"javascript:alert(1)\"}"
                + "]}";
            var store = BookmarkStore.FromJson(json, out var report);
            Assert.IsFalse(report.unreadable);
            Assert.AreEqual(1, store.Count);
            Assert.AreEqual(3, report.dropped);
            Assert.AreEqual("a1", store.Items[0].id);
            Assert.AreEqual("Good", store.Items[0].name);
            Assert.AreEqual(7, store.Items[0].created);
        }

        [Test]
        public void BadIdsNamesAndThumbnailsAreRepaired() {
            string view = "v=1&t=gpu2d&mx=0.25&my=0&mz=0.5";
            string json = "{\"version\":1,\"bookmarks\":["
                + "{\"id\":\"same\",\"name\":\"One\",\"hash\":\"" + view + "\",\"created\":1,\"thumb\":\"" + Jpg + "\"},"
                + "{\"id\":\"same\",\"name\":\"Two\",\"hash\":\"" + view + "\",\"created\":2,\"thumb\":\"\"},"
                + "{\"id\":\"bad id!\",\"name\":\"  Three\\n lines \",\"hash\":\"" + view + "\",\"created\":-5,\"thumb\":\"\"},"
                + "{\"id\":\"\",\"name\":\"\",\"hash\":\"" + view + "\",\"created\":4,\"thumb\":\"@@@\"},"
                + "{\"id\":\"ok5\",\"name\":\"" + new string('n', 200) + "\",\"hash\":\"" + view + "\",\"created\":5,"
                + "\"thumb\":\"" + Convert.ToBase64String(new byte[32]) + "\"}"
                + "]}";
            var store = BookmarkStore.FromJson(json, out var report);
            Assert.AreEqual(5, store.Count);
            Assert.AreEqual(0, report.dropped);
            Assert.AreEqual(4, report.repaired);
            Assert.AreEqual(5, store.Items.Select(b => b.id).Distinct().Count(), "unique ids");
            foreach (var b in store.Items) Assert.IsTrue(BookmarkStore.IsValidId(b.id), b.id);
            Assert.AreEqual("same", store.Items[0].id);
            Assert.AreEqual(Jpg, store.Items[0].thumb);
            Assert.AreEqual("Two", store.Items[1].name);
            Assert.AreEqual("Three lines", store.Items[2].name);
            Assert.AreEqual(0, store.Items[2].created);
            Assert.AreEqual("Mandelbrot 0.25 + 0i", store.Items[3].name);
            Assert.AreEqual("", store.Items[3].thumb);
            Assert.AreEqual(BookmarkStore.MaxNameLength, store.Items[4].name.Length);
            Assert.AreEqual("ok5", store.Items[4].id);
            Assert.AreEqual("", store.Items[4].thumb, "bytes that are not an image");
        }

        [Test]
        public void AFileWithTooManyEntriesIsCut() {
            var entries = new List<string>();
            for (int i = 0; i < BookmarkStore.MaxCount + 7; i++) {
                entries.Add("{\"id\":\"id" + i + "\",\"name\":\"n" + i + "\",\"hash\":\"v=1&t=cpu2d&mx=0\",\"created\":" + i + ",\"thumb\":\"\"}");
            }
            var store = BookmarkStore.FromJson("{\"version\":1,\"bookmarks\":[" + string.Join(",", entries) + "]}", out var report);
            Assert.AreEqual(BookmarkStore.MaxCount, store.Count);
            Assert.AreEqual(7, report.dropped);
            Assert.AreEqual("n0", store.Items[0].name, "the first entries stay");
        }

        // ---- file ----

        string dir;

        [SetUp]
        public void MakeDirectory() {
            dir = Path.Combine(Path.GetTempPath(), "yafe-bookmark-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void RemoveDirectory() {
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void AMissingFileIsAnEmptyList() {
            var store = BookmarkFile.Load(dir, out var report);
            Assert.AreEqual(0, store.Count);
            Assert.IsTrue(report.missing);
            Assert.IsFalse(report.unreadable);
            Assert.IsFalse(File.Exists(Path.Combine(dir, BookmarkFile.BackupName)));
        }

        [Test]
        public void AListThatIsOnlyInTheTemporaryFileIsRead() {
            // The state after a save that stopped between "delete the old file" and "rename the new file".
            var store = new BookmarkStore();
            store.Add("One", Hash(-0.5), null, 10);
            File.WriteAllText(Path.Combine(dir, BookmarkFile.TempName), store.ToJson());
            var back = BookmarkFile.Load(dir, out var report);
            Assert.AreEqual(1, back.Count);
            Assert.AreEqual("One", back.Items[0].name);
            Assert.IsFalse(report.missing);
            Assert.IsFalse(report.unreadable);
            // The next save makes the list file again.
            Assert.IsTrue(BookmarkFile.Save(dir, back, out string error), error);
            Assert.IsTrue(File.Exists(BookmarkFile.PathIn(dir)));
            Assert.IsFalse(File.Exists(Path.Combine(dir, BookmarkFile.TempName)));
            Assert.AreEqual(1, BookmarkFile.Load(dir, out _).Count);
        }

        [Test]
        public void SaveAndLoadGiveTheSameList() {
            var store = new BookmarkStore();
            store.Add("One", Hash(-0.5), Jpg, 10);
            store.Add("Two", Hash(-0.6), null, 20);
            Assert.IsTrue(BookmarkFile.Save(dir, store, out string error), error);
            Assert.IsNull(error);
            Assert.IsTrue(File.Exists(BookmarkFile.PathIn(dir)));
            Assert.IsFalse(File.Exists(Path.Combine(dir, BookmarkFile.TempName)), "no temporary file stays");

            var back = BookmarkFile.Load(dir, out var report);
            Assert.IsFalse(report.missing);
            Assert.IsFalse(report.unreadable);
            Assert.AreEqual(store.ToJson(), back.ToJson());

            // A second save replaces the file.
            back.Delete(back.Items[0].id);
            Assert.IsTrue(BookmarkFile.Save(dir, back, out error), error);
            var third = BookmarkFile.Load(dir, out _);
            Assert.AreEqual(1, third.Count);
            Assert.AreEqual("One", third.Items[0].name);
        }

        [Test]
        public void SaveMakesTheDirectory() {
            string nested = Path.Combine(dir, "a", "b");
            var store = new BookmarkStore();
            store.Add("One", Hash(), null, 1);
            Assert.IsTrue(BookmarkFile.Save(nested, store, out string error), error);
            Assert.AreEqual(1, BookmarkFile.Load(nested, out _).Count);
        }

        [Test]
        public void AnUnreadableFileIsCopiedBeforeASaveCanReplaceIt() {
            string path = BookmarkFile.PathIn(dir);
            File.WriteAllText(path, "{ this is not the bookmark format");
            var store = BookmarkFile.Load(dir, out var report);
            Assert.AreEqual(0, store.Count);
            Assert.IsTrue(report.unreadable);
            string backup = Path.Combine(dir, BookmarkFile.BackupName);
            Assert.AreEqual(backup, report.backupPath);
            Assert.AreEqual("{ this is not the bookmark format", File.ReadAllText(backup));

            store.Add("New", Hash(), null, 1);
            Assert.IsTrue(BookmarkFile.Save(dir, store, out string error), error);
            Assert.AreEqual("{ this is not the bookmark format", File.ReadAllText(backup), "the copy stays");
            Assert.AreEqual(1, BookmarkFile.Load(dir, out var second).Count);
            Assert.IsFalse(second.unreadable);
        }

        [Test]
        public void SaveReportsAnErrorInsteadOfThrowing() {
            // A file where the directory must be: the write cannot work.
            string blocker = Path.Combine(dir, "blocker");
            File.WriteAllText(blocker, "x");
            var store = new BookmarkStore();
            store.Add("One", Hash(), null, 1);
            Assert.IsFalse(BookmarkFile.Save(Path.Combine(blocker, "sub"), store, out string error));
            Assert.IsNotNull(error);
            Assert.IsFalse(BookmarkFile.Save(dir, null, out error));
            Assert.IsNotNull(error);
        }

        // ---- text ----

        [Test]
        public void SanitizeMakesOneCleanLine() {
            Assert.AreEqual("", BookmarkText.Sanitize(null));
            Assert.AreEqual("", BookmarkText.Sanitize(" \t\r\n "));
            Assert.AreEqual("a b c", BookmarkText.Sanitize("  a \n\n b\u0000\u0007 \u2028 c  "));
            Assert.AreEqual("Seahorse Valley", BookmarkText.Sanitize("Seahorse Valley"));
            string longName = BookmarkText.Sanitize(new string('x', 500));
            Assert.AreEqual(BookmarkStore.MaxNameLength, longName.Length);
            // A character outside the basic plane is two chars: it is not cut in half.
            string emoji = new string('y', BookmarkStore.MaxNameLength - 1) + "\U0001F600";
            string cut = BookmarkText.Sanitize(emoji);
            Assert.AreEqual(BookmarkStore.MaxNameLength - 1, cut.Length);
            Assert.IsFalse(char.IsSurrogate(cut[cut.Length - 1]));
            // No trailing space after the cut.
            string spaced = new string('z', BookmarkStore.MaxNameLength - 1) + " tail";
            Assert.AreEqual(new string('z', BookmarkStore.MaxNameLength - 1), BookmarkText.Sanitize(spaced));
        }

        [Test]
        public void LogTextCannotOpenATag() {
            Assert.AreEqual("a (b)color=red) c", BookmarkText.ForLog("a <b>color=red> c"));
            Assert.AreEqual("", BookmarkText.ForLog(null));
        }

        [Test]
        public void DefaultNamesSayWhatTheViewIs() {
            var m = Seahorse();
            Assert.AreEqual("Mandelbrot -0.7453 + 0.1127i", BookmarkText.DefaultName(m));
            m.my = -0.1127;
            Assert.AreEqual("Mandelbrot -0.7453 - 0.1127i", BookmarkText.DefaultName(m));
            m.mx = -0.5; m.my = 0.0; m.mz = 2.0;
            Assert.AreEqual("Mandelbrot -0.5 + 0i", BookmarkText.DefaultName(m));
            m.my = -0.0000001;
            Assert.AreEqual("Mandelbrot -0.5 + 0i", BookmarkText.DefaultName(m), "a rounded zero has no minus sign");
            m.mx = -0.743643887037151; m.my = 0.13182590420533; m.mz = 1.5e-9;
            Assert.AreEqual("Mandelbrot -0.74364388704 + 0.13182590421i", BookmarkText.DefaultName(m));

            var j = Seahorse();
            j.juliaView = true;
            Assert.AreEqual("Julia c = -0.8 + 0.156i", BookmarkText.DefaultName(j));
            j.cr = null;
            Assert.AreEqual("Julia set", BookmarkText.DefaultName(j));

            var ship = Seahorse();
            ship.family = "Burning Ship";
            Assert.AreEqual("Burning Ship -0.7453 + 0.1127i", BookmarkText.DefaultName(ship));
            ship.juliaView = true;
            Assert.AreEqual("Burning Ship Julia c = -0.8 + 0.156i", BookmarkText.DefaultName(ship));

            var bulb = new ViewLinkState { page = ViewLinkState.PageGpu3D, type3D = "Mandelbulb" };
            Assert.AreEqual("Mandelbulb view", BookmarkText.DefaultName(bulb));
            bulb.type3D = null;
            Assert.AreEqual("3D fractal view", BookmarkText.DefaultName(bulb));
            Assert.AreEqual("Bookmark", BookmarkText.DefaultName(null));
        }

        [Test]
        public void SubtitlesNameThePageTheViewAndTheZoom() {
            var m = Seahorse();
            Assert.AreEqual("CPU 2D, Mandelbrot view, zoom 62x", BookmarkText.Subtitle(m));
            m.juliaView = true;
            Assert.AreEqual("CPU 2D, Julia view, zoom 1x", BookmarkText.Subtitle(m));
            m.page = ViewLinkState.PageGpu2D;
            m.family = "Burning Ship";
            m.jz = 0.8;
            Assert.AreEqual("GPU 2D, Burning Ship, Julia view, zoom 2.5x", BookmarkText.Subtitle(m));
            var bulb = new ViewLinkState { page = ViewLinkState.PageGpu3D, type3D = "Mandelbulb" };
            Assert.AreEqual("GPU 3D, Mandelbulb", BookmarkText.Subtitle(bulb));
            Assert.AreEqual("", BookmarkText.Subtitle(null));
        }

        [Test]
        public void MagnificationIsShortAtEveryDepth() {
            Assert.AreEqual("1x", BookmarkText.Magnification(2.0));
            Assert.AreEqual("1.3x", BookmarkText.Magnification(1.5));
            Assert.AreEqual("9.9x", BookmarkText.Magnification(2.0 / 9.9));
            Assert.AreEqual("10x", BookmarkText.Magnification(0.2));
            Assert.AreEqual("1333x", BookmarkText.Magnification(0.0015));
            Assert.AreEqual("1.3e+9x", BookmarkText.Magnification(1.5e-9));
            Assert.AreEqual("5e+12x", BookmarkText.Magnification(4e-13));
            Assert.AreEqual("1x", BookmarkText.Magnification(0.0));
            Assert.AreEqual("1x", BookmarkText.Magnification(double.NaN));
        }

        [Test]
        public void UniqueNameAddsANumber() {
            var taken = new List<string> { "Julia set", "Julia set (2)", "Other" };
            Assert.AreEqual("New", BookmarkText.UniqueName("New", taken));
            Assert.AreEqual("Julia set (3)", BookmarkText.UniqueName("Julia set", taken));
            Assert.AreEqual("Other (2)", BookmarkText.UniqueName(" Other ", taken));
            Assert.AreEqual("x", BookmarkText.UniqueName("x", null));
            string full = new string('q', BookmarkStore.MaxNameLength);
            string next = BookmarkText.UniqueName(full, new[] { full });
            Assert.AreEqual(BookmarkStore.MaxNameLength, next.Length);
            StringAssert.EndsWith(" (2)", next);
        }

        [Test]
        public void TextForTheUiFontIsAscii() {
            Assert.AreEqual("Seahorse Valley 1-2 (a) 'b'", BookmarkText.ForDisplay("Seahorse Valley 1-2 (a) 'b'"));
            Assert.AreEqual("Conjunt de Julia . dendrita", BookmarkText.ForDisplay("Conjunt de Julia \u00B7 dendrita"));
            Assert.AreEqual("Espiral a l'area", BookmarkText.ForDisplay("Espiral a l\u2019\u00E0rea"));
            Assert.AreEqual("Nino canon", BookmarkText.ForDisplay("Ni\u00F1o ca\u00F1\u00F3n"));
            Assert.AreEqual("Lodz \"x\" - y", BookmarkText.ForDisplay("\u0141\u00F3d\u017A \u201Cx\u201D \u2013 y"));
            Assert.AreEqual("a ? b", BookmarkText.ForDisplay("a \uD83D\uDE00 b"), "one mark for a character of two code units");
            Assert.AreEqual("??", BookmarkText.ForDisplay("\u4E2D\u2603"));
            Assert.AreEqual("more\u2026", BookmarkText.ForDisplay("more\u2026"), "the ellipsis is in the font");
            Assert.AreEqual("", BookmarkText.ForDisplay(null));
            Assert.AreEqual("", BookmarkText.ForDisplay(""));
            for (int c = 0; c <= 0xFFFF; c++) {
                char d = BookmarkText.DisplayChar((char)c);
                Assert.IsTrue((d >= ' ' && d <= '~') || d == '\u2026', "character " + c + " gives " + (int)d);
            }
            // Text without other characters is the same object: no copy.
            string plain = "Mandelbrot -0.75 + 0.1i";
            Assert.AreSame(plain, BookmarkText.ForDisplay(plain));
        }
    }
}
