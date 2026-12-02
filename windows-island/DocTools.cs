using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using Path = System.IO.Path;

namespace NebulaIsland
{
    // Small document tools on the shelf (right click on a file).
    public partial class IslandWindow
    {
        static readonly string[] ImgExt = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic" };
        static bool IsImg(string f) => ImgExt.Contains(Path.GetExtension(f).ToLowerInvariant());
        static bool IsPdf(string f) => Path.GetExtension(f).Equals(".pdf", StringComparison.OrdinalIgnoreCase);

        static string OutPath(string src, string suffix, string ext)
        {
            var dir = Path.GetDirectoryName(src);
            try { var probe = Path.Combine(dir, ".nebula-probe"); File.WriteAllText(probe, ""); File.Delete(probe); }
            catch { dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); }
            var b = Path.GetFileNameWithoutExtension(src) + suffix;
            var p = Path.Combine(dir, b + ext);
            for (int k = 2; File.Exists(p); k++) p = Path.Combine(dir, b + $" ({k})" + ext);
            return p;
        }

        void AddDocTools(ContextMenu cm, string path)
        {
            var items = new List<MenuItem>();
            MenuItem It(string h, Func<List<string>> work)
            {
                var m = new MenuItem { Header = h };
                m.Click += async (s, e) => await RunDocTool(h, work);
                return m;
            }
            if (IsImg(path))
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext != ".png") items.Add(It("Сделать PNG", () => new() { ConvertImage(path, ".png") }));
                if (ext != ".jpg" && ext != ".jpeg") items.Add(It("Сделать JPG", () => new() { ConvertImage(path, ".jpg") }));
                items.Add(It("Сделать PDF", () => new() { ImagesToPdf(new() { path }, OutPath(path, "", ".pdf")) }));
                var imgs = shelf.Where(f => File.Exists(f) && IsImg(f)).ToList();
                if (imgs.Count > 1) items.Add(It($"Все картинки с полки → один PDF ({imgs.Count})", () => new() { ImagesToPdf(imgs, OutPath(imgs[0], " и ещё", ".pdf")) }));
            }
            if (IsPdf(path))
            {
                items.Add(It("Разделить на страницы", () => SplitPdf(path)));
                items.Add(It("Повернуть вправо", () => new() { RotatePdf(path, 90) }));
                items.Add(It("Повернуть влево", () => new() { RotatePdf(path, 270) }));
                var pdfs = shelf.Where(f => File.Exists(f) && IsPdf(f)).ToList();
                if (pdfs.Count > 1) items.Add(It($"Объединить все PDF с полки ({pdfs.Count})", () => new() { MergePdf(pdfs) }));
            }
            if (items.Count == 0) return;
            cm.Items.Insert(0, new Separator());
            for (int i = items.Count - 1; i >= 0; i--) cm.Items.Insert(0, items[i]);
        }

        async Task RunDocTool(string name, Func<List<string>> work)
        {
            ShowBanner("", "Делаю…", name, null, Color.FromRgb(124, 108, 255), 30);
            try
            {
                var outs = await Task.Run(work);
                foreach (var o in outs) if (!shelf.Contains(o)) shelf.Add(o);
                Store.Save("shelf.json", shelf); RenderShelf();
                var first = outs.FirstOrDefault();
                bannerAction = first == null ? null : () => { try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + first + "\""); } catch { } };
                ShowBanner("", "Готово", (outs.Count == 1 ? Path.GetFileName(first) : $"Файлов: {outs.Count}") + " · на полке", null, Color.FromRgb(52, 199, 89), 4);
            }
            catch (Exception e)
            {
                Log.Write("doc " + e);
                ShowBanner("", "Не получилось", e.Message.Length > 80 ? e.Message[..80] : e.Message, null, Color.FromRgb(255, 69, 58), 5);
            }
        }

        static BitmapSource LoadBmp(string f)
        {
            var b = new BitmapImage(); b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile; b.UriSource = new Uri(f); b.EndInit(); b.Freeze(); return b;
        }
        static string ConvertImage(string src, string ext)
        {
            BitmapSource bmp = LoadBmp(src);
            BitmapEncoder enc;
            if (ext == ".png") enc = new PngBitmapEncoder();
            else
            {
                // JPG has no transparency: put the picture on white
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new System.Windows.Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight)); dc.DrawImage(bmp, new System.Windows.Rect(0, 0, bmp.PixelWidth, bmp.PixelHeight)); }
                var rt = new RenderTargetBitmap(bmp.PixelWidth, bmp.PixelHeight, 96, 96, PixelFormats.Pbgra32); rt.Render(dv); bmp = rt;
                enc = new JpegBitmapEncoder { QualityLevel = 92 };
            }
            enc.Frames.Add(BitmapFrame.Create(bmp));
            var o = OutPath(src, "", ext);
            using (var fs = File.Create(o)) enc.Save(fs);
            return o;
        }
        static string ImagesToPdf(List<string> imgs, string outPath)
        {
            using var doc = new PdfDocument();
            foreach (var f in imgs)
            {
                // re-encode to PNG first so any format Windows can open works
                var bmp = LoadBmp(f);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                var ms = new MemoryStream(); enc.Save(ms); ms.Position = 0;
                using var xi = XImage.FromStream(ms);
                var page = doc.AddPage();
                double w = bmp.PixelWidth * 72.0 / 96, h = bmp.PixelHeight * 72.0 / 96;
                page.Width = XUnit.FromPoint(w); page.Height = XUnit.FromPoint(h);
                using var g = XGraphics.FromPdfPage(page);
                g.DrawImage(xi, 0, 0, w, h);
            }
            doc.Save(outPath);
            return outPath;
        }
        static List<string> SplitPdf(string src)
        {
            using var inp = PdfReader.Open(src, PdfDocumentOpenMode.Import);
            var outs = new List<string>();
            for (int i = 0; i < inp.PageCount; i++)
            {
                using var d = new PdfDocument(); d.AddPage(inp.Pages[i]);
                var o = OutPath(src, $" стр {i + 1}", ".pdf"); d.Save(o); outs.Add(o);
            }
            return outs;
        }
        static string RotatePdf(string src, int deg)
        {
            using var inp = PdfReader.Open(src, PdfDocumentOpenMode.Import);
            using var d = new PdfDocument();
            for (int i = 0; i < inp.PageCount; i++) { var p = d.AddPage(inp.Pages[i]); p.Rotate = (p.Rotate + deg) % 360; }
            var o = OutPath(src, " повёрнут", ".pdf"); d.Save(o); return o;
        }
        static string MergePdf(List<string> files)
        {
            using var d = new PdfDocument();
            foreach (var f in files)
            {
                using var inp = PdfReader.Open(f, PdfDocumentOpenMode.Import);
                for (int i = 0; i < inp.PageCount; i++) d.AddPage(inp.Pages[i]);
            }
            var o = OutPath(files[0], " объединённый", ".pdf"); d.Save(o); return o;
        }
    }
}
