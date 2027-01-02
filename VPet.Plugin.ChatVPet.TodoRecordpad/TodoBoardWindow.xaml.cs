using LinePutScript.Localization.WPF;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.ChatVPet.TodoRecordpad;

public partial class TodoBoardWindow : Window
{
    private sealed class CategoryChipView
    {
        public string Value { get; init; } = "";
        public string Label { get; init; } = "";
        public bool IsActive { get; init; }
    }

    private sealed class BoardItemView
    {
        public TodoItem Item { get; init; } = null!;
        public string Title => Item.Title;
        public string Category => Item.Category;
        public string Detail => Item.Detail;
        public bool Done => Item.Done;
        public Brush PriorityBrush { get; init; } = Brushes.DodgerBlue;
        public string? ImagePath { get; init; }
        public bool IsEditing { get; init; }
        public TextWrapping TitleWrapping { get; init; }
        public TextTrimming TitleTrimming { get; init; }
        public Visibility ImageVisibility => ImagePath != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility DetailVisibility { get; init; }
    }

    private readonly TodoRecordpadPlugin plugin;
    private readonly TodoStore store;
    private readonly Window? hostWindow;

    private bool expanded;
    private string dockMode = "follow_pet";
    private bool showCompleted;
    private string selectedCategory = "";
    private string? editingId;
    private byte[]? pendingEditImage;
    private bool pendingRemoveImage;

    private double compactWidth;
    private double compactHeight;
    private double expandedWidth;
    private double expandedHeight;

    private bool isResizing;
    private Point resizeStartCursor;
    private Rect resizeStartRect;
    private Rect resizeWorkArea;

    public bool AllowClose { get; set; }

    internal TodoBoardWindow(IMainWindow mw, TodoRecordpadPlugin plugin, TodoStore store)
    {
        InitializeComponent();
        TodoUiHelper.ApplyLiveTheme(this);

        this.plugin = plugin;
        this.store = store;
        hostWindow = mw as Window;

        var ui = store.GetUiState();
        expanded = ui.Expanded;
        dockMode = string.IsNullOrEmpty(ui.DockMode) ? "follow_pet" : ui.DockMode;
        compactWidth = ui.CompactWidth;
        compactHeight = ui.CompactHeight;
        expandedWidth = ui.ExpandedWidth;
        expandedHeight = ui.ExpandedHeight;

        Topmost = ui.Topmost;
        Left = ui.X;
        Top = ui.Y;
        Width = expanded ? expandedWidth : compactWidth;
        Height = expanded ? expandedHeight : compactHeight;

        foreach (var opt in TodoUiHelper.CreatePriorityOptions())
            cbEditPriority.Items.Add(opt);
        cbEditPriority.SelectedIndex = 1;

        store.Changed += OnStoreChanged;
        if (hostWindow != null)
        {
            hostWindow.LocationChanged += OnHostMoved;
            hostWindow.SizeChanged += OnHostMoved;
        }
    }

    public void SyncPosition()
    {
        if (dockMode != "follow_pet" || hostWindow == null) return;
        double refX = hostWindow.Left + hostWindow.Width * 0.5;
        double refY = hostWindow.Top + hostWindow.Height * 0.5;
        var area = GetWorkAreaForPoint(refX, refY);
        double width = CurrentWidth();
        double height = CurrentHeight();
        double targetX = hostWindow.Left + hostWindow.Width + 8;
        if (targetX + width > area.Right && hostWindow.Left - width - 8 >= area.Left)
            targetX = hostWindow.Left - width - 8;
        Left = Math.Clamp(targetX, area.Left, Math.Max(area.Left, area.Right - width));
        Top = Math.Clamp(hostWindow.Top + 12, area.Top, Math.Max(area.Top, area.Bottom - height));
    }

    private double CurrentWidth() => ActualWidth > 0 ? ActualWidth : Width;
    private double CurrentHeight() => ActualHeight > 0 ? ActualHeight : Height;

    private Rect GetCurrentWorkArea() => GetWorkAreaForPoint(Left + CurrentWidth() * 0.5, Top + CurrentHeight() * 0.5);

    private Rect GetWorkAreaForPoint(double dipX, double dipY)
    {
        try
        {
            var source = PresentationSource.FromVisual(this);
            Matrix toDevice = source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
            Matrix fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;

            var px = toDevice.Transform(new Point(dipX, dipY));
            var wa = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)Math.Round(px.X), (int)Math.Round(px.Y))).WorkingArea;
            var tl = fromDevice.Transform(new Point(wa.Left, wa.Top));
            var br = fromDevice.Transform(new Point(wa.Right, wa.Bottom));
            return new Rect(tl, br);
        }
        catch
        {
            return SystemParameters.WorkArea;
        }
    }

    private Point GetCursorDip()
    {
        var raw = System.Windows.Forms.Control.MousePosition;
        var source = PresentationSource.FromVisual(this);
        Matrix fromDevice = source?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        return fromDevice.Transform(new Point(raw.X, raw.Y));
    }

    private void ClampToWorkArea()
    {
        var area = GetCurrentWorkArea();
        double w = Math.Min(CurrentWidth(), area.Width);
        double h = Math.Min(CurrentHeight(), area.Height);
        if (Width > area.Width) Width = area.Width;
        if (Height > area.Height) Height = area.Height;
        Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - w));
        Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - h));
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateHeaderButtons();
        ApplyModeLayout(anchorResize: false);
        RefreshList();
        if (dockMode == "follow_pet") SyncPosition();
        else ClampToWorkArea();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!IsLoaded || isResizing) return;
        if (dockMode == "follow_pet") SyncPosition();
        else ClampToWorkArea();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (AllowClose) return;
        e.Cancel = true;
        Hide();
        store.UpdateUiState(s => s.Visible = false);
        plugin.NotifyBoardHidden();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        store.Changed -= OnStoreChanged;
        if (hostWindow != null)
        {
            hostWindow.LocationChanged -= OnHostMoved;
            hostWindow.SizeChanged -= OnHostMoved;
        }
    }

    private void OnHostMoved(object? sender, EventArgs e)
    {
        if (dockMode == "follow_pet" && IsVisible && !isResizing)
            SyncPosition();
    }

    private void OnStoreChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(RefreshList);
    }

    private void SaveUi()
    {
        double x = Left, y = Top;
        bool exp = expanded, top = Topmost;
        string mode = dockMode;
        double cw = compactWidth, ch = compactHeight;
        double ew = expandedWidth, eh = expandedHeight;
        store.UpdateUiState(s =>
        {
            s.Expanded = exp;
            s.DockMode = mode;
            s.Topmost = top;
            s.X = x;
            s.Y = y;
            s.CompactWidth = cw;
            s.CompactHeight = ch;
            s.ExpandedWidth = ew;
            s.ExpandedHeight = eh;
        });
    }

    private void UpdateHeaderButtons()
    {
        btnDock.Content = dockMode == "follow_pet" ? "🐾" : "📌";
        btnDock.ToolTip = dockMode == "follow_pet"
            ? "当前跟随桌宠（拖动标题栏或点击切换固定位置）".Translate()
            : "当前固定位置（点击切回跟随桌宠）".Translate();
        btnTopmost.Content = Topmost ? "★" : "☆";
        btnTopmost.ToolTip = Topmost ? "取消置顶".Translate() : "置顶显示".Translate();
        btnExpand.Content = expanded ? "▲" : "▼";
        btnExpand.ToolTip = expanded ? "折叠为常驻提示".Translate() : "展开完整看板".Translate();
    }

    private void SetExpanded(bool nextExpanded)
    {
        if (expanded == nextExpanded) return;
        expanded = nextExpanded;
        if (!expanded) editingId = null;
        ApplyModeLayout(anchorResize: true);
        UpdateHeaderButtons();
        RefreshList();
        if (dockMode == "follow_pet") SyncPosition();
        SaveUi();
    }

    private void ApplyModeLayout(bool anchorResize)
    {
        var area = GetCurrentWorkArea();
        double oldLeft = Left;
        double oldTop = Top;
        double oldRight = oldLeft + CurrentWidth();
        double oldBottom = oldTop + CurrentHeight();

        double minW = expanded ? TodoUiState.MinExpandedWidth : TodoUiState.MinCompactWidth;
        double minH = expanded ? TodoUiState.MinExpandedHeight : TodoUiState.MinCompactHeight;
        double targetW = Math.Clamp(expanded ? expandedWidth : compactWidth, minW, Math.Max(minW, area.Width));
        double targetH = Math.Clamp(expanded ? expandedHeight : compactHeight, minH, Math.Max(minH, area.Height));

        MinWidth = minW;
        MinHeight = minH;

        filterHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        quickAddHost.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        if (!expanded) editorCard.Visibility = Visibility.Collapsed;

        isResizing = true;
        try
        {
            if (anchorResize && dockMode != "follow_pet")
            {
                bool anchorRight = (oldLeft + oldRight) * 0.5 > (area.Left + area.Right) * 0.5;
                bool anchorBottom = (oldTop + oldBottom) * 0.5 > (area.Top + area.Bottom) * 0.5;

                double newLeft = anchorRight ? oldRight - targetW : oldLeft;
                double newTop = anchorBottom ? oldBottom - targetH : oldTop;

                Left = Math.Clamp(newLeft, area.Left, Math.Max(area.Left, area.Right - targetW));
                Top = Math.Clamp(newTop, area.Top, Math.Max(area.Top, area.Bottom - targetH));
            }
            Width = targetW;
            Height = targetH;
        }
        finally
        {
            isResizing = false;
        }
    }

    private void RefreshList()
    {
        var (categories, allOpen) = store.Snapshot("open");
        headerTitle.Text = $"TODO ({allOpen.Count})";

        if (selectedCategory.Length > 0 && !categories.Any(c => string.Equals(c, selectedCategory, StringComparison.OrdinalIgnoreCase)))
            selectedCategory = "";

        if (expanded)
        {
            var chips = new List<CategoryChipView>
            {
                new() { Value = "", Label = "全部".Translate(), IsActive = selectedCategory.Length == 0 }
            };
            foreach (string cat in categories)
            {
                chips.Add(new CategoryChipView
                {
                    Value = cat,
                    Label = cat,
                    IsActive = string.Equals(selectedCategory, cat, StringComparison.OrdinalIgnoreCase)
                });
            }
            icCategoryChips.ItemsSource = chips;
        }
        else
        {
            icCategoryChips.ItemsSource = null;
        }

        var items = expanded
            ? store.Snapshot(showCompleted ? "all" : "open", selectedCategory).Items
            : allOpen;

        icItems.ItemsSource = items.Select(item => new BoardItemView
        {
            Item = item,
            PriorityBrush = TodoUiHelper.PriorityBrush(item.Priority),
            ImagePath = store.GetImagePath(item.ImageFile),
            IsEditing = string.Equals(editingId, item.Id, StringComparison.OrdinalIgnoreCase),
            TitleWrapping = expanded ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TitleTrimming = expanded ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            DetailVisibility = expanded && !string.IsNullOrWhiteSpace(item.Detail) ? Visibility.Visible : Visibility.Collapsed
        }).ToList();

        tbEmptyBoard.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        string editCatText = cbEditCategory.Text;
        cbEditCategory.Items.Clear();
        foreach (string cat in categories) cbEditCategory.Items.Add(cat);
        cbEditCategory.Text = editCatText;

        if (editingId != null && store.FindById(editingId) == null)
        {
            editingId = null;
            editorCard.Visibility = Visibility.Collapsed;
        }
    }

    private void OpenEditor(TodoItem item)
    {
        if (!expanded)
            SetExpanded(true);
        editingId = item.Id;
        pendingEditImage = null;
        pendingRemoveImage = false;
        tbEditTitle.Text = item.Title;
        cbEditCategory.Text = item.Category;
        SelectEditPriority(item.Priority);
        tbEditDetail.Text = item.Detail;
        UpdateEditImageButtons(store.GetImagePath(item.ImageFile) != null);
        editorCard.Visibility = Visibility.Visible;
        RefreshList();
    }

    private void SelectEditPriority(string? priority)
    {
        string target = string.IsNullOrWhiteSpace(priority) ? "normal" : priority.Trim().ToLowerInvariant();
        for (int i = 0; i < cbEditPriority.Items.Count; i++)
        {
            if (cbEditPriority.Items[i] is TodoUiHelper.PriorityOption opt && opt.Value == target)
            {
                cbEditPriority.SelectedIndex = i;
                return;
            }
        }
        cbEditPriority.SelectedIndex = 1;
    }

    private void UpdateEditImageButtons(bool hasImage)
    {
        btnViewEditImage.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
        btnRemoveEditImage.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
        editImageStatus.Text = hasImage ? "已附带图片".Translate() : "无图片".Translate();
    }

    private void SubmitQuickAdd()
    {
        string text = tbQuickAdd.Text.Trim();
        if (text.Length == 0) return;
        tbQuickAdd.Text = "";
        string cat = selectedCategory.Length > 0 ? selectedCategory : TodoStore.Uncategorized;
        store.Add(text, cat, "", "normal", null);
    }

    // --- 8-direction resize handling ---

    private void ResizeThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        isResizing = true;
        resizeStartCursor = GetCursorDip();
        resizeStartRect = new Rect(Left, Top, CurrentWidth(), CurrentHeight());
        resizeWorkArea = GetCurrentWorkArea();
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!isResizing || sender is not Thumb { Tag: string dir }) return;

        Point cur = GetCursorDip();
        double dx = cur.X - resizeStartCursor.X;
        double dy = cur.Y - resizeStartCursor.Y;

        double minW = expanded ? TodoUiState.MinExpandedWidth : TodoUiState.MinCompactWidth;
        double minH = expanded ? TodoUiState.MinExpandedHeight : TodoUiState.MinCompactHeight;

        double newLeft = resizeStartRect.Left;
        double newTop = resizeStartRect.Top;
        double newW = resizeStartRect.Width;
        double newH = resizeStartRect.Height;

        if (dir.Contains('R'))
        {
            double maxW = Math.Max(minW, resizeWorkArea.Right - resizeStartRect.Left);
            newW = Math.Clamp(resizeStartRect.Width + dx, minW, maxW);
        }
        else if (dir.Contains('L'))
        {
            double maxW = Math.Max(minW, resizeStartRect.Right - resizeWorkArea.Left);
            newW = Math.Clamp(resizeStartRect.Width - dx, minW, maxW);
            newLeft = resizeStartRect.Right - newW;
        }

        if (dir.Contains('B'))
        {
            double maxH = Math.Max(minH, resizeWorkArea.Bottom - resizeStartRect.Top);
            newH = Math.Clamp(resizeStartRect.Height + dy, minH, maxH);
        }
        else if (dir.Contains('T'))
        {
            double maxH = Math.Max(minH, resizeStartRect.Bottom - resizeWorkArea.Top);
            newH = Math.Clamp(resizeStartRect.Height - dy, minH, maxH);
            newTop = resizeStartRect.Bottom - newH;
        }

        Left = newLeft;
        Top = newTop;
        Width = newW;
        Height = newH;

        if (expanded)
        {
            expandedWidth = newW;
            expandedHeight = newH;
        }
        else
        {
            compactWidth = newW;
            compactHeight = newH;
        }
    }

    private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        isResizing = false;
        if (dockMode == "follow_pet") SyncPosition();
        else ClampToWorkArea();
        SaveUi();
    }

    // --- Event handlers wired from XAML ---

    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        dockMode = "pinned";
        UpdateHeaderButtons();
        DragMove();
        ClampToWorkArea();
        SaveUi();
    }

    private void BtnOpenManager_Click(object sender, RoutedEventArgs e) => plugin.ShowManager(editingId);

    private void BtnDock_Click(object sender, RoutedEventArgs e)
    {
        dockMode = dockMode == "follow_pet" ? "pinned" : "follow_pet";
        UpdateHeaderButtons();
        if (dockMode == "follow_pet") SyncPosition();
        else ClampToWorkArea();
        SaveUi();
    }

    private void BtnTopmost_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        SaveUi();
        UpdateHeaderButtons();
    }

    private void BtnExpand_Click(object sender, RoutedEventArgs e) => SetExpanded(!expanded);

    private void BtnHide_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        store.UpdateUiState(s => s.Visible = false);
        plugin.NotifyBoardHidden();
    }

    private void BtnShowDone_Click(object sender, RoutedEventArgs e)
    {
        showCompleted = !showCompleted;
        btnShowDone.Content = showCompleted ? "显示全部".Translate() : "仅未完成".Translate();
        btnShowDone.Style = (Style)FindResource(showCompleted ? "ActiveChipBtn" : "ChipBtn");
        RefreshList();
    }

    private void CategoryChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CategoryChipView chip }) return;
        selectedCategory = chip.Value;
        RefreshList();
    }

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: BoardItemView row }) return;
        store.Update(row.Item.Id, row.Item.Done ? "reopen" : "complete", null, null, null, null);
    }

    private void ItemImageBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: BoardItemView row } || row.ImagePath == null) return;
        TodoUiHelper.ShowImagePopup(this, File.ReadAllBytes(row.ImagePath), row.Item.Title);
    }

    private void ItemRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: BoardItemView row }) return;
        OpenEditor(row.Item);
    }

    private void BtnPickImage_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "图片".Translate() + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" };
        if (picker.ShowDialog() != true) return;
        pendingEditImage = File.ReadAllBytes(picker.FileName);
        pendingRemoveImage = false;
        UpdateEditImageButtons(true);
    }

    private void BtnPasteImage_Click(object sender, RoutedEventArgs e)
    {
        byte[]? png = TodoUiHelper.TryReadClipboardPng();
        if (png == null) return;
        pendingEditImage = png;
        pendingRemoveImage = false;
        UpdateEditImageButtons(true);
    }

    private void BtnViewEditImage_Click(object sender, RoutedEventArgs e)
    {
        if (pendingEditImage != null)
        {
            TodoUiHelper.ShowImagePopup(this, pendingEditImage, tbEditTitle.Text);
            return;
        }
        if (editingId == null) return;
        var item = store.FindById(editingId);
        string? path = store.GetImagePath(item?.ImageFile);
        if (path != null) TodoUiHelper.ShowImagePopup(this, File.ReadAllBytes(path), item?.Title);
    }

    private void BtnRemoveEditImage_Click(object sender, RoutedEventArgs e)
    {
        pendingEditImage = null;
        pendingRemoveImage = true;
        UpdateEditImageButtons(false);
    }

    private void BtnOpenInManager_Click(object sender, RoutedEventArgs e)
    {
        string? id = editingId;
        editingId = null;
        editorCard.Visibility = Visibility.Collapsed;
        plugin.ShowManager(id);
    }

    private void BtnDeleteEdit_Click(object sender, RoutedEventArgs e)
    {
        if (editingId == null) return;
        string id = editingId;
        editingId = null;
        editorCard.Visibility = Visibility.Collapsed;
        store.Update(id, "delete", null, null, null, null);
    }

    private void BtnCancelEdit_Click(object sender, RoutedEventArgs e)
    {
        editingId = null;
        editorCard.Visibility = Visibility.Collapsed;
        RefreshList();
    }

    private void BtnSaveEdit_Click(object sender, RoutedEventArgs e)
    {
        if (editingId == null || string.IsNullOrWhiteSpace(tbEditTitle.Text)) return;
        string id = editingId;
        editingId = null;
        editorCard.Visibility = Visibility.Collapsed;
        string priority = (cbEditPriority.SelectedItem as TodoUiHelper.PriorityOption)?.Value ?? "normal";
        store.Update(
            id,
            "edit",
            tbEditTitle.Text,
            cbEditCategory.Text,
            tbEditDetail.Text,
            priority,
            pendingEditImage,
            pendingRemoveImage);
    }

    private void BtnQuickAdd_Click(object sender, RoutedEventArgs e) => SubmitQuickAdd();

    private void TbQuickAdd_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SubmitQuickAdd();
        }
    }
}
