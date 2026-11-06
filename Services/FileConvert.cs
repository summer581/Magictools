using System.IO.Compression;
using System.Text;
using ImageMagick;

namespace MagicTools.Services;

public enum ConvertMode
{
    Image,
    Archive,
    Text,
    Document
}

public sealed class ConvertTarget
{
    public required string Id { get; init; }
    public required string Label { get; init; }
}

public static class FileConvert
{
    public static IReadOnlyList<ConvertTarget> Targets(ConvertMode mode) => mode switch
    {
        ConvertMode.Image =>
        [
            new() { Id = "png", Label = "PNG" },
            new() { Id = "jpg", Label = "JPG" },
            new() { Id = "webp", Label = "WEBP" },
            new() { Id = "bmp", Label = "BMP" },
            new() { Id = "gif", Label = "GIF" },
            new() { Id = "tiff", Label = "TIFF" },
            new() { Id = "ico", Label = "ICO" }
        ],
        ConvertMode.Archive =>
        [
            new() { Id = "extract", Label = "解压" },
            new() { Id = "zip", Label = "打成 ZIP" }
        ],
        ConvertMode.Document =>
        [
            new() { Id = "docx", Label = "DOCX" },
            new() { Id = "doc", Label = "DOC" },
            new() { Id = "pdf", Label = "PDF" }
        ],
        _ =>
        [
            new() { Id = "utf8", Label = "UTF-8" },
            new() { Id = "utf8bom", Label = "UTF-8 BOM" },
            new() { Id = "utf16", Label = "UTF-16" },
            new() { Id = "gbk", Label = "GB18030" }
        ]
    };

    public static bool Accepts(ConvertMode mode, string path)
    {
        if (Directory.Exists(path)) return mode == ConvertMode.Archive;
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return mode switch
        {
            ConvertMode.Image => ImageExts.Contains(ext) || ext is "pdf" or "svg" or "heic" or "psd" or "avif",
            ConvertMode.Archive => ext is "zip",
            ConvertMode.Document => ext is "doc" or "docx" or "pdf",
            ConvertMode.Text => TextExts.Contains(ext) || ext.Length is > 0 and <= 8,
            _ => false
        };
    }

    public static string Run(ConvertMode mode, string input, string target, int quality, string? folder)
    {
        Directory.CreateDirectory(folder ?? Path.GetDirectoryName(input)!);
        return mode switch
        {
            ConvertMode.Image => WriteImage(input, target, quality, folder),
            ConvertMode.Archive => target == "extract" ? ExtractZip(input, folder) : PackZip([input], folder),
            ConvertMode.Document => WriteDocument(input, target, folder),
            _ => WriteText(input, target, folder)
        };
    }

    public static string? DocumentEngine()
    {
        if (FindSoffice() != null) return "LibreOffice";
        if (Type.GetTypeFromProgID("Word.Application") != null) return "Microsoft Word";
        return null;
    }

    public static string PackMany(IEnumerable<string> files, string? folder)
    {
        var list = files.Where(File.Exists).ToList();
        if (list.Count == 0) throw new InvalidOperationException("没有可打包的文件");
        return PackZip(list, folder);
    }

    private static string WriteImage(string input, string ext, int quality, string? folder)
    {
        var output = UniquePath(input, ext, folder);
        using var image = new MagickImage(input);
        image.Quality = (uint)Math.Clamp(quality, 1, 100);
        if (ext is "jpg" or "jpeg") image.Format = MagickFormat.Jpeg;
        image.Write(output);
        return output;
    }

    private static string ExtractZip(string input, string? folder)
    {
        var name = Path.GetFileNameWithoutExtension(input);
        var root = folder ?? Path.GetDirectoryName(input)!;
        var dest = Path.Combine(root, name);
        var n = 2;
        while (Directory.Exists(dest)) dest = Path.Combine(root, name + " (" + n++ + ")");
        ZipFile.ExtractToDirectory(input, dest);
        return dest;
    }

    private static string PackZip(IReadOnlyList<string> files, string? folder)
    {
        var first = files[0];
        var root = folder ?? Path.GetDirectoryName(first)!;
        var baseName = files.Count == 1 ? Path.GetFileNameWithoutExtension(first) : "打包";
        var output = UniquePath(Path.Combine(root, baseName + ".bin"), "zip", root);
        if (File.Exists(output)) File.Delete(output);
        using var zip = ZipFile.Open(output, ZipArchiveMode.Create);
        foreach (var file in files)
        {
            if (file.Equals(output, StringComparison.OrdinalIgnoreCase)) continue;
            zip.CreateEntryFromFile(file, Path.GetFileName(file), CompressionLevel.Optimal);
        }
        return output;
    }

    private static string WriteDocument(string input, string target, string? folder)
    {
        var source = Path.GetExtension(input).TrimStart('.').ToLowerInvariant();
        if (source == target) throw new InvalidOperationException("已经是 " + target.ToUpperInvariant() + "，不用再转");
        var output = UniquePath(input, target, folder);
        if (DocumentConvert.TryConvert(input, source, target, output, out var builtinError))
            return output;
        var soffice = FindSoffice();
        if (soffice != null)
        {
            ConvertWithLibreOffice(soffice, input, target, output);
            return output;
        }
        if (Type.GetTypeFromProgID("Word.Application") != null)
        {
            ConvertWithWord(input, target, output);
            return output;
        }
        throw new InvalidOperationException(string.IsNullOrWhiteSpace(builtinError)
            ? "无法转换这个文档"
            : builtinError);
    }

    private static void ConvertWithLibreOffice(string soffice, string input, string target, string output)
    {
        var filter = target switch
        {
            "pdf" => "pdf:writer_pdf_Export",
            "docx" => "docx:MS Word 2007 XML",
            "doc" => "doc:MS Word 97",
            _ => target
        };
        var work = Path.Combine(Path.GetTempPath(), "magictools-lo", Guid.NewGuid().ToString("N"));
        var profile = Path.Combine(work, "profile");
        var outDir = Path.Combine(work, "out");
        Directory.CreateDirectory(profile);
        Directory.CreateDirectory(outDir);
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(soffice)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("--headless");
            psi.ArgumentList.Add("--norestore");
            psi.ArgumentList.Add("--nologo");
            psi.ArgumentList.Add("--nolockcheck");
            psi.ArgumentList.Add("-env:UserInstallation=" + new Uri(profile).AbsoluteUri);
            psi.ArgumentList.Add("--convert-to");
            psi.ArgumentList.Add(filter);
            psi.ArgumentList.Add("--outdir");
            psi.ArgumentList.Add(outDir);
            psi.ArgumentList.Add(input);
            using var process = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException("无法启动 LibreOffice");
            if (!process.WaitForExit(180000))
            {
                try { process.Kill(true); } catch { }
                throw new InvalidOperationException("LibreOffice 转换超时");
            }
            var produced = Directory.EnumerateFiles(outDir).FirstOrDefault()
                ?? throw new InvalidOperationException("LibreOffice 没有生成文件");
            File.Move(produced, output, true);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    private static void ConvertWithWord(string input, string target, string output)
    {
        object? app = null;
        object? doc = null;
        try
        {
            var type = Type.GetTypeFromProgID("Word.Application") ?? throw new InvalidOperationException("找不到 Word");
            app = Activator.CreateInstance(type) ?? throw new InvalidOperationException("无法启动 Word");
            dynamic word = app;
            word.Visible = false;
            word.DisplayAlerts = 0;
            doc = word.Documents.Open(input, false, true);
            dynamic document = doc;
            if (target == "pdf") document.ExportAsFixedFormat(output, 17);
            else document.SaveAs2(output, target == "docx" ? 12 : 0);
            document.Close(false);
            doc = null;
            word.Quit(false);
            app = null;
        }
        finally
        {
            if (doc != null) try { ((dynamic)doc).Close(false); } catch { }
            if (app != null) try { ((dynamic)app).Quit(false); } catch { }
        }
        if (!File.Exists(output)) throw new InvalidOperationException("Word 没有生成文件");
    }

    private static string? FindSoffice()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program", "soffice.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program", "soffice.exe")
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string WriteText(string input, string target, string? folder)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var reader = new StreamReader(input, detectEncodingFromByteOrderMarks: true);
        var text = reader.ReadToEnd();
        var encoding = target switch
        {
            "utf16" => new UnicodeEncoding(false, true),
            "gbk" => Encoding.GetEncoding("GB18030"),
            "utf8bom" => new UTF8Encoding(true),
            _ => new UTF8Encoding(false)
        };
        var suffix = target switch
        {
            "utf16" => "utf16",
            "gbk" => "gb18030",
            "utf8bom" => "utf8bom",
            _ => "utf8"
        };
        var output = UniquePath(input, Path.GetExtension(input).TrimStart('.'), folder, suffix);
        File.WriteAllText(output, text, encoding);
        return output;
    }

    private static string UniquePath(string input, string ext, string? folder, string? suffix = null)
    {
        var dir = folder ?? Path.GetDirectoryName(input)!;
        var name = Path.GetFileNameWithoutExtension(input);
        if (!string.IsNullOrEmpty(suffix)) name += "." + suffix;
        var path = Path.Combine(dir, name + "." + ext);
        if (!File.Exists(path) && !path.Equals(input, StringComparison.OrdinalIgnoreCase)) return path;
        var n = 2;
        while (File.Exists(path = Path.Combine(dir, name + " (" + n++ + ")." + ext))) { }
        return path;
    }

    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "jfif", "webp", "bmp", "gif", "tif", "tiff", "ico", "tga", "avif", "heic", "heif"
    };

    private static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase)
    {
        "txt", "md", "csv", "json", "xml", "log", "ini", "html", "css", "js", "cs", "py"
    };
}
