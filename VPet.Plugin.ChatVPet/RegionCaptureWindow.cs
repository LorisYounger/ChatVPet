#nullable enable
using LinePutScript.Localization.WPF;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VPet_Simulator.Core;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace VPet.Plugin.ChatVPet;

internal sealed class RegionCaptureWindow : Window
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool MoveWindow(IntPtr hWnd, int x, int y, int width, int height, bool repaint);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private readonly Bitmap frozenScreen;
    private readonly System.Drawing.Rectangle virtualBounds;
    private readonly Canvas overlay;
    private readonly Rectangle maskTop;
    private readonly Rectangle maskBottom;
    private readonly Rectangle maskLeft;
    private readonly Rectangle maskRight;
    private readonly Border selectionFrame;
    private readonly TextBlock sizeBadge;
    private readonly Border sizeBadgeHost;
    private readonly Border actionBarHost;
    private Point dragStart;
    private Rect selection;
    private bool dragging;

    public byte[]? CroppedPng { get; private set; }

    private RegionCaptureWindow(Bitmap frozenScreen, System.Drawing.Rectangle virtualBounds, string? prompt)
    {
        this.frozenScreen = frozenScreen;
        this.virtualBounds = virtualBounds;

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.Cross;
        Background = Brushes.Black;

        var hBitmap = frozenScreen.GetHbitmap();
        BitmapSource frozenSource;
        try
        {
            frozenSource = Imaging.CreateBitmapSourceFromHBitmap(hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            frozenSource.Freeze();
        }
        finally
        {
            DeleteObject(hBitmap);
        }

        var root = new Grid();
        root.Children.Add(new System.Windows.Controls.Image { Source = frozenSource, Stretch = Stretch.Fill });

        overlay = new Canvas { Background = Brushes.Transparent };
        Brush dimBrush = new SolidColorBrush(Color.FromArgb(0x66, 0, 0, 0));
        maskTop = new Rectangle { Fill = dimBrush, IsHitTestVisible = false };
        maskBottom = new Rectangle { Fill = dimBrush, IsHitTestVisible = false };
        maskLeft = new Rectangle { Fill = dimBrush, IsHitTestVisible = false };
        maskRight = new Rectangle { Fill = dimBrush, IsHitTestVisible = false };
        overlay.Children.Add(maskTop);
        overlay.Children.Add(maskBottom);
        overlay.Children.Add(maskLeft);
        overlay.Children.Add(maskRight);

        selectionFrame = new Border
        {
            BorderBrush = Function.ResourcesBrush(Function.BrushType.DARKPrimary),
            BorderThickness = new Thickness(2),
            Background = Brushes.Transparent,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        overlay.Children.Add(selectionFrame);

        sizeBadge = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold
        };
        sizeBadgeHost = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x1E, 0x29, 0x3B)),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Child = sizeBadge,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        overlay.Children.Add(sizeBadgeHost);

        var actionPanel = new StackPanel { Orientation = Orientation.Horizontal };
        var cancelBtn = CreateActionButton("✕", "取消 (Esc)".Translate(), Color.FromRgb(0xEF, 0x44, 0x44));
        cancelBtn.Click += (_, _) => { DialogResult = false; Close(); };
        var confirmBtn = CreateActionButton("✓", "确认 (Enter)".Translate(), Color.FromRgb(0x22, 0xC5, 0x5E));
        confirmBtn.Margin = new Thickness(4, 0, 0, 0);
        confirmBtn.Click += (_, _) => Confirm();
        actionPanel.Children.Add(cancelBtn);
        actionPanel.Children.Add(confirmBtn);
        actionBarHost = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x0F, 0x17, 0x2A)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 3, 4, 3),
            Cursor = Cursors.Arrow,
            Visibility = Visibility.Collapsed,
            Child = actionPanel
        };
        overlay.Children.Add(actionBarHost);
        root.Children.Add(overlay);

        var hintPanel = new StackPanel { Orientation = Orientation.Vertical };
        if (!string.IsNullOrWhiteSpace(prompt))
        {
            hintPanel.Children.Add(new TextBlock
            {
                Text = prompt,
                Foreground = Brushes.White,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 640,
                Margin = new Thickness(0, 0, 0, 4)
            });
        }
        hintPanel.Children.Add(new TextBlock
        {
            Text = "拖动框选画面，点右下角 ✓ 或双击/Enter 确认，✕/Esc 取消".Translate(),
            Foreground = new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)),
            FontSize = 12
        });
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x0F, 0x17, 0x2A)),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 18, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Child = hintPanel
        });

        Content = root;

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            MoveWindow(hwnd, virtualBounds.Left, virtualBounds.Top, virtualBounds.Width, virtualBounds.Height, true);
        };
        Loaded += (_, _) =>
        {
            UpdateMasks();
            Activate();
            Focus();
        };
        SizeChanged += (_, _) => UpdateMasks();
        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseRightButtonUp += (_, _) => { DialogResult = false; Close(); };
        KeyDown += OnKeyDown;
    }

    public static byte[]? Capture(string? prompt = null)
    {
        var bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;

        using var screen = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(screen))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);
        }

        var win = new RegionCaptureWindow(screen, bounds, prompt);
        return win.ShowDialog() == true ? win.CroppedPng : null;
    }

    private static Button CreateActionButton(string symbol, string tooltip, Color foreground) => new()
    {
        Content = symbol,
        ToolTip = tooltip,
        Width = 30,
        Height = 26,
        FontSize = 15,
        FontWeight = FontWeights.Bold,
        Foreground = new SolidColorBrush(foreground),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Cursor = Cursors.Hand,
        Focusable = false,
        Padding = new Thickness(0)
    };

    private static bool IsInsideElement(DependencyObject source, DependencyObject target)
    {
        for (var cur = source; cur != null; cur = VisualTreeHelper.GetParent(cur))
            if (ReferenceEquals(cur, target)) return true;
        return false;
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject dep && IsInsideElement(dep, actionBarHost))
            return;
        var pos = e.GetPosition(overlay);
        if (e.ClickCount >= 2 && selection.Width >= 4 && selection.Height >= 4 && selection.Contains(pos))
        {
            Confirm();
            return;
        }
        dragging = true;
        dragStart = pos;
        selection = new Rect(pos, new System.Windows.Size(0, 0));
        CaptureMouse();
        UpdateMasks();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!dragging) return;
        var pos = e.GetPosition(overlay);
        double x = Math.Clamp(pos.X, 0, overlay.ActualWidth);
        double y = Math.Clamp(pos.Y, 0, overlay.ActualHeight);
        selection = new Rect(
            Math.Min(dragStart.X, x),
            Math.Min(dragStart.Y, y),
            Math.Abs(x - dragStart.X),
            Math.Abs(y - dragStart.Y));
        UpdateMasks();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!dragging) return;
        dragging = false;
        ReleaseMouseCapture();
        UpdateMasks();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
        else if (e.Key == Key.Enter && selection.Width >= 4 && selection.Height >= 4)
        {
            Confirm();
        }
    }

    private void UpdateMasks()
    {
        double w = overlay.ActualWidth;
        double h = overlay.ActualHeight;
        if (w <= 0 || h <= 0) return;

        if (selection.Width < 2 || selection.Height < 2)
        {
            Canvas.SetLeft(maskTop, 0);
            Canvas.SetTop(maskTop, 0);
            maskTop.Width = w;
            maskTop.Height = h;
            maskBottom.Width = maskLeft.Width = maskRight.Width = 0;
            maskBottom.Height = maskLeft.Height = maskRight.Height = 0;
            selectionFrame.Visibility = Visibility.Collapsed;
            sizeBadgeHost.Visibility = Visibility.Collapsed;
            actionBarHost.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(maskTop, 0);
        Canvas.SetTop(maskTop, 0);
        maskTop.Width = w;
        maskTop.Height = selection.Top;

        Canvas.SetLeft(maskBottom, 0);
        Canvas.SetTop(maskBottom, selection.Bottom);
        maskBottom.Width = w;
        maskBottom.Height = Math.Max(0, h - selection.Bottom);

        Canvas.SetLeft(maskLeft, 0);
        Canvas.SetTop(maskLeft, selection.Top);
        maskLeft.Width = selection.Left;
        maskLeft.Height = selection.Height;

        Canvas.SetLeft(maskRight, selection.Right);
        Canvas.SetTop(maskRight, selection.Top);
        maskRight.Width = Math.Max(0, w - selection.Right);
        maskRight.Height = selection.Height;

        Canvas.SetLeft(selectionFrame, selection.Left);
        Canvas.SetTop(selectionFrame, selection.Top);
        selectionFrame.Width = selection.Width;
        selectionFrame.Height = selection.Height;
        selectionFrame.Visibility = Visibility.Visible;

        var px = ToPixelRect();
        sizeBadge.Text = $"{px.Width} × {px.Height}";
        Canvas.SetLeft(sizeBadgeHost, selection.Left);
        Canvas.SetTop(sizeBadgeHost, selection.Top >= 28 ? selection.Top - 26 : selection.Bottom + 4);
        sizeBadgeHost.Visibility = Visibility.Visible;

        if (!dragging && selection.Width >= 4 && selection.Height >= 4)
        {
            actionBarHost.Visibility = Visibility.Visible;
            actionBarHost.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
            double barW = Math.Max(74, actionBarHost.DesiredSize.Width);
            double barH = Math.Max(34, actionBarHost.DesiredSize.Height);
            double barLeft = Math.Clamp(selection.Right - barW, 4, Math.Max(4, w - barW - 4));
            double barTop = selection.Bottom + 6 + barH <= h
                ? selection.Bottom + 6
                : Math.Max(4, selection.Bottom - barH - 6);
            Canvas.SetLeft(actionBarHost, barLeft);
            Canvas.SetTop(actionBarHost, barTop);
        }
        else
        {
            actionBarHost.Visibility = Visibility.Collapsed;
        }
    }

    private System.Drawing.Rectangle ToPixelRect()
    {
        double w = Math.Max(1, overlay.ActualWidth);
        double h = Math.Max(1, overlay.ActualHeight);
        int left = Math.Clamp((int)Math.Round(selection.Left / w * virtualBounds.Width), 0, frozenScreen.Width - 1);
        int top = Math.Clamp((int)Math.Round(selection.Top / h * virtualBounds.Height), 0, frozenScreen.Height - 1);
        int right = Math.Clamp((int)Math.Round(selection.Right / w * virtualBounds.Width), left + 1, frozenScreen.Width);
        int bottom = Math.Clamp((int)Math.Round(selection.Bottom / h * virtualBounds.Height), top + 1, frozenScreen.Height);
        return System.Drawing.Rectangle.FromLTRB(left, top, right, bottom);
    }

    private void Confirm()
    {
        var rect = ToPixelRect();
        if (rect.Width < 4 || rect.Height < 4) return;
        using var cropped = frozenScreen.Clone(rect, frozenScreen.PixelFormat);
        using var ms = new MemoryStream();
        cropped.Save(ms, ImageFormat.Png);
        CroppedPng = ms.ToArray();
        DialogResult = true;
        Close();
    }
}
