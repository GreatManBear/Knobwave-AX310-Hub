using SkiaSharp;
namespace Knobwave.Ui;

/// Photos and animations (GIF, WebP) as the screen saver, from one folder on this PC, in a new order every time. They are read, turned upright and
/// scaled in the background, one ahead. Nothing is kept once the screen saver is over, and nothing leaves the PC.
sealed class Photos(Engine e)
{
    const double Fade = .8; const int Most = 60_000_000;
    static readonly string[] kinds = [".jpg", ".jpeg", ".png", ".webp", ".gif", ".bmp", ".heic", ".heif", ".avif", ".tif", ".tiff"];
    static readonly SKSamplingOptions smooth = new(SKFilterMode.Linear, SKMipmapMode.Linear);
    public static string Folder => Config.Current.PhotoFolder is { Length: > 0 } f ? Environment.ExpandEnvironmentVariables(f) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Knobwave");
    public static string FolderName => Config.Current.PhotoFolder is { Length: > 0 } ? Folder : "Pictures > Knobwave";
    /// The last still one, for the deck to keep while the PC is off.
    public static volatile byte[]? Left;

    /// One picture: the whole screen, and for an animation where its next frames come from.
    sealed record Shown(string File, SKImage Image, Reel? Reel) : IDisposable { public void Dispose() { Image.Dispose(); Reel?.Close(); } }
    Shown? now, next; SKImage? moving, old; double since, fadeAt, frameAt; int round; bool loading, running; double again; List<string> queue = [];
    /// Something to show? Without it the usual screen saver stays.
    public bool Any => now is not null; public bool Moves => now?.Reel is not null || old is not null; public string File => now?.File ?? "";
    public int WaitMs
    {
        get
        {
            if (!running) return 60000; if (old is not null) return 40; double t = Engine.Now, due = now?.Reel is null ? 1e12 : frameAt; // what is being loaded reports by itself
            if (next is null && !loading) due = Math.Min(due, Math.Max(again, now is null ? 0 : since + Stay - 4)); else if (next is not null && since + Stay > t) due = Math.Min(due, since + Stay); return (int)Math.Clamp((due - t) * 1000 + 1, 5, 3000);
        }
    }
    /// "One a night" as seconds. The folder is then looked at every ten minutes, for whether it is the next night yet.
    public const int Night = 86400; static bool Nightly => Config.Current.PhotoSeconds >= Night;
    static double Stay => Nightly ? 600 : Math.Max(5, Config.Current.PhotoSeconds);
    /// Which of n it is on this night: all of them once in a mixed order, then again in another one, never the same twice in a row. A night lasts from noon to noon.
    internal static int Tonight(int n, DateTime now)
    {
        if (n < 2) return 0; int day = DateOnly.FromDateTime(now.AddHours(-12)).DayNumber, round = day / n; var o = Order(round);
        if (n > 2 && o[0] == Order(round - 1)[^1]) (o[0], o[1]) = (o[1], o[0]); return o[day % n];
        int[] Order(int seed) { var all = Enumerable.Range(0, n).ToArray(); if (n > 2) new Random(seed * 7919 + n).Shuffle(all); return all; }
    }

    public void Run(bool on)
    {
        if (on == running) return; running = on; round++; loading = false; again = 0; queue = []; if (on) return;
        now?.Dispose(); next?.Dispose(); moving?.Dispose(); old?.Dispose(); now = next = null; moving = old = null;
    }
    public bool Tick()
    {
        if (!running) return false; double t = Engine.Now; bool changed = false;
        if (old is not null) { changed = true; if (t - fadeAt >= Fade) { old.Dispose(); old = null; } }
        if (now?.Reel is { } reel && t >= frameAt && reel.Take() is { } f) { moving?.Dispose(); moving = f.Image; frameAt = Math.Max(frameAt + f.Seconds, t); changed = true; }
        if (next is null && !loading && t >= again && (now is null || t - since > Stay - 4)) Load();
        if (next is not null && (now is null || t - since >= Stay && now.Reel is not { Whole: false }))
        {
            if (now is not null) { old = moving ?? now.Image; fadeAt = t; if (moving is not null) now.Image.Dispose(); now.Reel?.Close(); }
            now = next; next = null; moving = null; since = t; frameAt = t + (now.Reel?.First ?? 0); changed = true;
        }
        return changed;
    }
    void Load()
    {
        loading = true; int mine = round; string at = File; var left = queue;
        _ = Task.Run(() =>
        {
            Shown? got = null; bool only = false;
            try
            {
                for (int turn = 0; turn < (Nightly ? 20 : 2) && got is null && !only; turn++) // what is left of a round may be only the one that is showing, or nothing readable: then a new round. For a night there is only one at a time, so a broken one leads to the next
                {
                    if (left.Count == 0) { left = List(); if (left.Count == 0) break; only = left.Count == 1 && left[0] == at; }
                    for (int i = 0; got is null && left.Count > 0 && i < 50; i++) { string f = left[^1]; left.RemoveAt(left.Count - 1); if (f != at) got = Open(f); }
                }
            }
            catch (Exception x) { Log.Write("photos: " + x.Message); }
            e.Post(() =>
            {
                if (mine != round) { got?.Dispose(); return; }
                loading = false; queue = left; next = got; if (got is null) { again = Engine.Now + (left.Count > 0 ? .5 : 20); if (now is not null && !only && left.Count == 0 && !System.IO.File.Exists(at)) { now.Dispose(); moving?.Dispose(); now = null; moving = null; e.Redraw(); } else since = Engine.Now; }
            });
        });
    }
    public static bool Has => List().Count > 0;
    static List<string> List(bool one = false)
    {
        if (!Directory.Exists(Folder)) return []; var all = Directory.EnumerateFiles(Folder, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(f => kinds.Contains(Path.GetExtension(f).ToLowerInvariant())).Take(20000).ToArray(); if (one || Nightly) { all = [.. all.Where(f => !unreadable.ContainsKey(f) && !(one && f.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))).Order(StringComparer.OrdinalIgnoreCase)]; return all.Length == 0 ? [] : [all[Tonight(all.Length, DateTime.Now)]]; } Random.Shared.Shuffle(all); return [.. all];
    }

    /// The picture to leave on the deck: the last one shown. Without photos in the screen saver it is tonight's, a new one every night.
    public static byte[]? Leave()
    {
        bool own = !Config.Current.SaverPhotos; if (own) Left = null;
        try { for (int go = 0; go < 4 && Left is null; go++) foreach (string f in List(own).Where(f => !f.EndsWith(".gif", StringComparison.OrdinalIgnoreCase)).Take(4)) { Open(f)?.Dispose(); if (Left is not null) break; } } catch (Exception x) { Log.Write("photos: " + x.Message); }
        return Left;
    }

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> unreadable = new();
    static Shown? Open(string file)
    {
        if (unreadable.ContainsKey(file)) return null;
        try
        {
            using var data = SKData.Create(file); var codec = data is null ? null : SKCodec.Create(data);
            if (codec is null) { using var other = Foreign(file); return other is null ? null : Still(file, other, SKEncodedOrigin.TopLeft); } // iPhone photos and what else Windows can read
            var info = codec.Info; if (codec.FrameCount > 1 && (long)info.Width * info.Height <= 4_000_000) { var reel = new Reel(codec); if (reel.Begin() is { } first) return new(file, first, reel); reel.Close(); return null; }
            using (codec)
            {
                float k = Math.Min(1, Math.Max(800f, 480f) * 1.25f / Math.Min(info.Width, info.Height)); var size = codec.GetScaledDimensions(k); if ((long)size.Width * size.Height > Most) return null;
                using var b = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul)); if (codec.GetPixels(b.Info, b.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
                b.SetImmutable(); using var img = SKImage.FromBitmap(b); return Still(file, img, codec.EncodedOrigin);
            }
        }
        catch (Exception x) { unreadable[file] = true; Log.Write($"a {Path.GetExtension(file)} file left out, it cannot be read (0x{x.HResult:X8})"); return null; } // no names of someone's photos in the log
    }
    static Shown Still(string file, SKImage img, SKEncodedOrigin turned)
    {
        var done = Full(img, turned); using (var jpg = done.Encode(SKEncodedImageFormat.Jpeg, 88)) if (jpg.Size <= Deck.Protocol.MostBytes) Left = jpg.ToArray(); return new(file, done, null);
    }
    static SKImage? Foreign(string file)
    {
        using var s = System.IO.File.OpenRead(file).AsRandomAccessStream(); var d = global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(s).AsTask().GetAwaiter().GetResult(); double k = Math.Min(1, 1000.0 / Math.Min(d.PixelWidth, d.PixelHeight));
        var to = new global::Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = (uint)(d.PixelWidth * k), ScaledHeight = (uint)(d.PixelHeight * k), InterpolationMode = global::Windows.Graphics.Imaging.BitmapInterpolationMode.Fant };
        var p = d.GetPixelDataAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied, to, global::Windows.Graphics.Imaging.ExifOrientationMode.RespectExifOrientation, global::Windows.Graphics.Imaging.ColorManagementMode.ColorManageToSRgb).AsTask().GetAwaiter().GetResult().DetachPixelData();
        bool side = d.OrientedPixelWidth != d.PixelWidth; int w = (int)(side ? to.ScaledHeight : to.ScaledWidth), h = (int)(side ? to.ScaledWidth : to.ScaledHeight); return SKImage.FromPixelCopy(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), p, w * 4);
    }

    static SKSurface Screen() => SKSurface.Create(new SKImageInfo(800, 480, SKColorType.Bgra8888, SKAlphaType.Opaque));
    /// Where it goes: the whole screen if hardly anything is cut off, otherwise all of it in the middle.
    internal static (SKRect At, bool Fills) Place(float w, float h)
    {
        float wide = 800 / w, high = 480 / h; bool fills = Math.Min(wide, high) / Math.Max(wide, high) >= .7f; float k = fills ? Math.Max(wide, high) : Math.Min(wide, high); return (SKRect.Create(400 - w * k / 2, 240 - h * k / 2, w * k, h * k), fills);
    }
    static SKImage Full(SKImage img, SKEncodedOrigin turned)
    {
        if (turned != SKEncodedOrigin.TopLeft) { using var up = Upright(img, turned); return Full(up, SKEncodedOrigin.TopLeft); }
        using var s = Screen(); s.Canvas.Clear(SKColors.Black); var (at, fills) = Place(img.Width, img.Height); if (!fills) Behind(s.Canvas, img); s.Canvas.DrawImage(img, at, smooth); return s.Snapshot();
    }
    /// The same picture, blurred and darker, beside one that is too narrow.
    static void Behind(SKCanvas c, SKImage img)
    {
        using var tiny = SKSurface.Create(new SKImageInfo(100, 60, SKColorType.Bgra8888, SKAlphaType.Opaque)); float k = Math.Max(100f / img.Width, 60f / img.Height), w = img.Width * k, h = img.Height * k; tiny.Canvas.Clear(SKColors.Black); tiny.Canvas.DrawImage(img, SKRect.Create(50 - w / 2, 30 - h / 2, w, h), smooth); using var t = tiny.Snapshot();
        using var blur = SKImageFilter.CreateBlur(36, 36, SKShaderTileMode.Clamp); using var p = new SKPaint { ImageFilter = blur }; c.DrawImage(t, new SKRect(-40, -24, 840, 504), new SKSamplingOptions(SKFilterMode.Linear), p); c.DrawRect(0, 0, 800, 480, Draw.Fill(SKColors.Black.WithAlpha(0x90)));
    }
    static SKImage Upright(SKImage img, SKEncodedOrigin o)
    {
        int w = img.Width, h = img.Height; bool side = o >= SKEncodedOrigin.LeftTop; using var s = SKSurface.Create(new SKImageInfo(side ? h : w, side ? w : h, SKColorType.Bgra8888, SKAlphaType.Premul));
        s.Canvas.SetMatrix(o switch
        {
            SKEncodedOrigin.TopRight => new(-1, 0, w, 0, 1, 0, 0, 0, 1), SKEncodedOrigin.BottomRight => new(-1, 0, w, 0, -1, h, 0, 0, 1), SKEncodedOrigin.BottomLeft => new(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new(0, 1, 0, 1, 0, 0, 0, 0, 1), SKEncodedOrigin.RightTop => new(0, -1, h, 1, 0, 0, 0, 0, 1), SKEncodedOrigin.RightBottom => new(0, -1, h, -1, 0, w, 0, 0, 1), SKEncodedOrigin.LeftBottom => new(0, 1, 0, -1, 0, w, 0, 0, 1), _ => SKMatrix.Identity
        });
        s.Canvas.DrawImage(img, 0, 0); return s.Snapshot();
    }

    /// The frames of an animation, each made while the one before it is on the screen, so only one is waiting at any time.
    sealed class Reel(SKCodec codec)
    {
        readonly SKCodecFrameInfo[] frames = codec.FrameInfo; readonly SKBitmap work = new(new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul)); SKImage? behind; int at; Task<SKImage?>? making; bool closed;
        double Seconds(int i) => Math.Max(.02, frames[i].Duration <= 10 ? .1 : frames[i].Duration / 1000.0); // browsers play "as fast as possible" at ten a second too
        public double First => Seconds(0);
        /// Has it been shown to its end at least once?
        public bool Whole { get; private set; }
        public SKImage? Begin()
        {
            var first = Frame(0); making = Task.Run(() => Frame(1)); return first;
        }
        SKImage? Frame(int i)
        {
            lock (work)
            {
                if (closed) return null; int needs = frames[i].RequiredFrame; bool follows = i > 0 && needs == i - 1; if (!follows) work.Erase(SKColors.Transparent);
                if (codec.GetPixels(work.Info, work.GetPixels(), follows ? new SKCodecOptions(i, i - 1) : new SKCodecOptions(i)) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return null;
                work.NotifyPixelsChanged(); using var img = SKImage.FromPixels(work.PeekPixels()); var (to, fills) = Place(img.Width, img.Height);
                if (!fills && behind is null) { using var b = Screen(); Behind(b.Canvas, img); behind = b.Snapshot(); }
                using var s = Screen(); s.Canvas.Clear(SKColors.Black); if (behind is not null) s.Canvas.DrawImage(behind, 0, 0); s.Canvas.DrawImage(img, to, new SKSamplingOptions(SKFilterMode.Linear)); s.Canvas.Flush(); return s.Snapshot();
            }
        }
        /// The next frame, if it is ready.
        public (SKImage Image, double Seconds)? Take()
        {
            if (making is not { IsCompleted: true } m) return null; int i = (at + 1) % frames.Length; at = i; if (i == frames.Length - 1) Whole = true; int then = (i + 1) % frames.Length; making = Task.Run(() => Frame(then));
            return m.Status == TaskStatus.RanToCompletion && m.Result is { } img ? (img, Seconds(i)) : null;
        }
        public void Close() { var last = making; making = null; Task.Run(() => { try { last?.Result?.Dispose(); } catch (AggregateException) { } lock (work) { closed = true; behind?.Dispose(); work.Dispose(); codec.Dispose(); } }); }
    }

    public void Paint(SKCanvas c)
    {
        if (now is null) return; var img = moving ?? now.Image;
        if (old is not null) { c.DrawImage(old, 0, 0); var p = Draw.Fill(SKColors.White.WithAlpha((byte)(255 * Math.Clamp((Engine.Now - fadeAt) / Fade, 0, 1)))); c.DrawImage(img, 0, 0, p); } else c.DrawImage(img, 0, 0);
    }
}
