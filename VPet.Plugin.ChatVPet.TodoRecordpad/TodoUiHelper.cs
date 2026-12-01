using LinePutScript.Localization.WPF;
using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VPet.Plugin.ChatVPet.TodoRecordpad;

internal static class TodoUiHelper
{
    internal sealed class PriorityOption(string value, string label)
    {
        public string Value { get; } = value;
        public string Label { get; } = label;
        public override string ToString() => Label;
    }

    public static Brush PriorityBrush(string? priority) => priority switch
    {
        "high" => new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
        "low" => new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8)),
        _ => new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6))
    };

    public static string PriorityLabel(string? priority) => priority switch
    {
        "high" => "高".Translate(),
        "low" => "低".Translate(),
        _ => "中".Translate()
    };

    public static PriorityOption[] CreatePriorityOptions() =>
    [
        new("high", "高".Translate()),
        new("normal", "中".Translate()),
        new("low", "低".Translate())
    ];

    public static void ApplyLiveTheme(Window window)
    {
        if (Application.Current?.Resources == null) return;
        window.Resources.MergedDictionaries.Clear();
        window.Resources.MergedDictionaries.Add(Application.Current.Resources);
    }

    public static BitmapImage LoadBitmap(byte[] imageBytes)
    {
        using var ms = new MemoryStream(imageBytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    public static void ShowImagePopup(Window owner, byte[] imageBytes, string? title)
    {
        var win = new TodoImageWindow(LoadBitmap(imageBytes), title) { Owner = owner };
        win.Show();
    }

    public static byte[]? TryReadClipboardPng()
    {
        try
        {
            if (System.Windows.Forms.Clipboard.ContainsImage())
            {
                using var img = System.Windows.Forms.Clipboard.GetImage();
                if (img != null)
                {
                    using var ms = new MemoryStream();
                    img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            if (Clipboard.ContainsImage())
            {
                var src = Clipboard.GetImage();
                if (src != null)
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(src));
                    using var ms = new MemoryStream();
                    enc.Save(ms);
                    return ms.ToArray();
                }
            }
            if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                if (files != null && files.Count == 1)
                {
                    string? path = files[0];
                    string ext = Path.GetExtension(path)?.ToLowerInvariant() ?? "";
                    if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" && File.Exists(path))
                    {
                        using var img = System.Drawing.Image.FromFile(path);
                        using var ms = new MemoryStream();
                        img.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                        return ms.ToArray();
                    }
                }
            }
        }
        catch { }
        return null;
    }
}
