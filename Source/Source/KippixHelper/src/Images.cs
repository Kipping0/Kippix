using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KippixHelper
{
    /// <summary>
    /// Small, frozen thumbnails (covers, achievement icons, store pictures) decoded off the UI thread, so lists of
    /// hundreds of items draw and re-sort instantly instead of decoding full-size images every time.
    /// Pictures from the web are also kept on disk (ImageCache, newest 1500), so the Store shows them straight away next time.
    /// </summary>
    internal static class Images
    {
        // kept by size, not by count: 3000 covers 400 pixels across are 3 GB, more than a 32-bit Playnite has (issue #87)
        private static readonly PictureStore cache = new PictureStore(320);
        private const int MaxDiskFiles = 1500;

        /// <summary>Folder for downloaded pictures (set at start-up); null = don't keep them.</summary>
        public static string DiskCacheDir;
        private static int diskWrites;

        /// <summary>Loads (and caches) a picture at the given pixel width. Safe on any thread. Null if it can't be read.</summary>
        public static ImageSource Load(string path, int width)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string key = width + "|" + path;
            ImageSource hit;
            if (cache.TryGetValue(key, out hit)) return hit;
            ImageSource img = Decode(path, width);
            // a download that failed may work next time (busy CDN, brief drop-out): only remember it when it worked
            if (img == null && IsWeb(path)) return null;
            cache.Put(key, img);
            return img;
        }

        /// <summary>The picture if it's already decoded at this width (nothing is read); null otherwise.</summary>
        public static ImageSource Peek(string path, int width)
        {
            ImageSource hit;
            return !string.IsNullOrEmpty(path) && cache.TryGetValue(width + "|" + path, out hit) ? hit : null;
        }

        /// <summary>A file that has changed under the same name: it's read again next time.</summary>
        public static void Forget(string path)
        {
            if (!string.IsNullOrEmpty(path)) cache.Remove(k => k.EndsWith("|" + path, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Same, without keeping it in memory (big backgrounds, full screen pictures).</summary>
        public static ImageSource LoadUncached(string path, int width)
        {
            return string.IsNullOrEmpty(path) ? null : Decode(path, width);
        }

        private static bool IsWeb(string path)
        {
            return path.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        }

        private static ImageSource Decode(string path, int width)
        {
            try
            {
                byte[] bytes = IsWeb(path) ? WebBytes(path) : (File.Exists(path) ? File.ReadAllBytes(path) : null);
                if (bytes == null || bytes.Length == 0) return null;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bmp.DecodePixelWidth = width;
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();
                return bytes.Length > BigFile ? PixelsOnly(bmp) : bmp;
            }
            catch (Exception)
            {
                // a broken file in the disk cache: drop it so it downloads again next time
                try { string f = DiskFile(path); if (f != null && File.Exists(f)) File.Delete(f); } catch (Exception) { }
                return null;
            }
        }

        // a BitmapImage holds on to the whole file it came from: a 5 MB background shown 640 pixels across would stay 6 MB
        private const int BigFile = 512 * 1024;

        /// <summary>Just the decoded pixels, without the file behind them.</summary>
        private static BitmapSource PixelsOnly(BitmapSource bmp)
        {
            try
            {
                int stride = (bmp.PixelWidth * bmp.Format.BitsPerPixel + 7) / 8;
                var pixels = new byte[stride * bmp.PixelHeight];
                bmp.CopyPixels(pixels, stride, 0);
                var copy = BitmapSource.Create(bmp.PixelWidth, bmp.PixelHeight, bmp.DpiX, bmp.DpiY, bmp.Format, bmp.Palette, pixels, stride);
                copy.Freeze();
                return copy;
            }
            catch (Exception) { return bmp; }
        }

        private static byte[] WebBytes(string url)
        {
            string file = DiskFile(url);
            if (file != null)
            {
                try { if (File.Exists(file)) { File.SetLastWriteTimeUtc(file, DateTime.UtcNow); return File.ReadAllBytes(file); } } catch (Exception) { }
            }
            byte[] bytes;
            using (var web = new WebClient())
            {
                web.Headers[HttpRequestHeader.UserAgent] = "Mozilla/5.0 Kippix";
                bytes = web.DownloadData(url);
            }
            if (file != null && bytes != null && bytes.Length > 0)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    File.WriteAllBytes(file, bytes);
                    if (Interlocked.Increment(ref diskWrites) % 200 == 1) KippixShared.SafeWork.Queue(_ => TrimDisk());
                }
                catch (Exception) { }
            }
            return bytes;
        }

        private static string DiskFile(string url)
        {
            if (string.IsNullOrEmpty(DiskCacheDir) || !IsWeb(url)) return null;
            using (var sha = SHA1.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(url));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                string name = sb.ToString();
                return Path.Combine(DiskCacheDir, name.Substring(0, 2), name + ".img");
            }
        }

        /// <summary>Keeps the newest pictures (the ones used longest ago go first).</summary>
        private static void TrimDisk()
        {
            try
            {
                if (string.IsNullOrEmpty(DiskCacheDir) || !Directory.Exists(DiskCacheDir)) return;
                var files = new DirectoryInfo(DiskCacheDir).GetFiles("*.img", SearchOption.AllDirectories);
                if (files.Length <= MaxDiskFiles) return;
                foreach (var f in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxDiskFiles))
                    try { f.Delete(); } catch (Exception) { }
            }
            catch (Exception) { }
        }
    }

    /// <summary>
    /// Decoded pictures kept by how much memory they take: past the limit the ones used longest ago go first, down to three
    /// quarters of it. One used in the last few seconds stays whatever the size, so what's on screen is never read over and over.
    /// Safe on any thread. A null (a file that couldn't be read) is remembered too.
    /// </summary>
    internal sealed class PictureStore
    {
        private sealed class Kept { public ImageSource Picture; public long Bytes, Used; public int At; }
        private readonly Dictionary<string, Kept> kept = new Dictionary<string, Kept>(StringComparer.OrdinalIgnoreCase);
        private readonly long max;
        private long bytes, uses;
        private const int KeepMs = 15000;

        public PictureStore(int megabytes) { max = megabytes * 1024L * 1024; }

        public int Count { get { lock (kept) return kept.Count; } }

        public bool TryGetValue(string key, out ImageSource picture)
        {
            lock (kept)
            {
                Kept k;
                if (!kept.TryGetValue(key, out k)) { picture = null; return false; }
                k.Used = ++uses;
                k.At = Environment.TickCount;
                picture = k.Picture;
                return true;
            }
        }

        public void Put(string key, ImageSource picture)
        {
            var k = new Kept { Picture = picture, Bytes = SizeOf(picture), At = Environment.TickCount };
            lock (kept)
            {
                Kept old;
                if (kept.TryGetValue(key, out old)) bytes -= old.Bytes;   // (two threads decoded the same picture at once)
                k.Used = ++uses;
                kept[key] = k;
                bytes += k.Bytes;
                if (bytes > max) Trim();
            }
        }

        public void Remove(Func<string, bool> which)
        {
            lock (kept)
                foreach (string k in kept.Keys.Where(which).ToList()) { bytes -= kept[k].Bytes; kept.Remove(k); }
        }

        public void Clear() { lock (kept) { kept.Clear(); bytes = 0; } }

        /// <summary>(The caller holds the lock.)</summary>
        private void Trim()
        {
            long target = max / 4 * 3;
            int now = Environment.TickCount;
            foreach (var entry in kept.OrderBy(e => e.Value.Used).ToList())
            {
                if (bytes <= target || unchecked(now - entry.Value.At) < KeepMs) break;   // (in order of use: the rest are newer still)
                bytes -= entry.Value.Bytes;
                kept.Remove(entry.Key);
            }
        }

        /// <summary>A picture's decoded pixels, plus its file (a BitmapImage keeps its stream).</summary>
        private static long SizeOf(ImageSource picture)
        {
            try
            {
                var bmp = picture as BitmapSource;
                if (bmp == null) return 64;
                long size = (long)bmp.PixelWidth * bmp.PixelHeight * 4;
                var bi = bmp as BitmapImage;
                if (bi != null && bi.StreamSource != null) size += bi.StreamSource.Length;
                return size;
            }
            catch (Exception) { return 1024 * 1024; }
        }
    }
}
