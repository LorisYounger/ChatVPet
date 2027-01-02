using LinePutScript.Localization.WPF;
using Microsoft.Win32;
using Panuon.WPF.UI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace VPet.Plugin.ChatVPet.TodoRecordpad;

public partial class TodoManagerWindow : WindowX
{
    private sealed class CategoryRowView
    {
        public string Value { get; init; } = "";
        public string Label { get; init; } = "";
        public int OpenCount { get; init; }
        public string ToolTipText { get; init; } = "";
        public bool IsSelected { get; init; }
        public bool IsEditable { get; init; }
        public Visibility ContextMenuVisibility => IsEditable ? Visibility.Visible : Visibility.Collapsed;
    }

    private sealed class TaskRowView
    {
        public TodoItem Item { get; init; } = null!;
        public string Title => Item.Title;
        public string Category => Item.Category;
        public string Detail => Item.Detail;
        public bool Done => Item.Done;
        public string IdLabel => "#" + Item.Id;
        public Brush PriorityBrush { get; init; } = Brushes.DodgerBlue;
        public string PriorityToolTip { get; init; } = "";
        public string TimeLine { get; init; } = "";
        public bool IsSelected { get; init; }
        public Visibility CategoryBadgeVisibility { get; init; }
        public Visibility ImageVisibility { get; init; }
        public Visibility DetailVisibility => string.IsNullOrWhiteSpace(Item.Detail) ? Visibility.Collapsed : Visibility.Visible;
    }

    private readonly TodoRecordpadPlugin plugin;
    private readonly TodoStore store;

    private string selectedCategory = "";
    private string statusFilter = "open";
    private string priorityFilter = "";
    private string? editingId;
    private byte[]? pendingImageBytes;
    private bool pendingRemoveImage;
    private bool editorDirty;
    private bool suppressEditorEvents;

    public bool AllowClose { get; set; }

    internal TodoManagerWindow(TodoRecordpadPlugin plugin, TodoStore store)
    {
        InitializeComponent();
        TodoUiHelper.ApplyLiveTheme(this);

        this.plugin = plugin;
        this.store = store;

        cbPriorityFilter.Items.Add(new TodoUiHelper.PriorityOption("", "全部优先级".Translate()));
        foreach (var opt in TodoUiHelper.CreatePriorityOptions())
        {
            cbPriorityFilter.Items.Add(opt);
            cbPriority.Items.Add(opt);
        }
        cbPriorityFilter.SelectedIndex = 0;
        cbPriority.SelectedIndex = 1;

        cbCategory.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) => MarkDirty()));

        store.Changed += OnStoreChanged;
        plugin.BoardVisibilityChanged += OnBoardVisibilityChanged;
    }

    public void FocusItem(string itemId)
    {
        var item = store.FindById(itemId);
        if (item == null) return;
        if (item.Done && statusFilter == "open")
            SetStatusFilter("all");
        if (selectedCategory.Length > 0 && !string.Equals(selectedCategory, item.Category, StringComparison.OrdinalIgnoreCase))
            selectedCategory = "";
        LoadItemIntoEditor(item);
        RefreshAll(syncEditorFromStore: false);
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateBoardToggleText();
        RefreshAll(syncEditorFromStore: false);
        if (editingId == null) StartNewItem();
    }

    private void Window_Closed(object? sender, EventArgs e)
    {
        store.Changed -= OnStoreChanged;
        plugin.BoardVisibilityChanged -= OnBoardVisibilityChanged;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) != ModifierKeys.Control) return;
        if (e.Key == Key.S)
        {
            e.Handled = true;
            SaveEditor();
        }
        else if (e.Key == Key.V && Keyboard.FocusedElement is not TextBox)
        {
            byte[]? png = TodoUiHelper.TryReadClipboardPng();
            if (png != null)
            {
                e.Handled = true;
                SetPendingEditorImage(png);
            }
        }
    }

    private void OnStoreChanged()
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(() => RefreshAll(syncEditorFromStore: true));
    }

    private void OnBoardVisibilityChanged(bool visible)
    {
        if (!Dispatcher.HasShutdownStarted)
            Dispatcher.InvokeAsync(UpdateBoardToggleText);
    }

    private void UpdateBoardToggleText()
    {
        btnToggleBoard.Content = plugin.IsBoardVisible ? "隐藏悬浮看板".Translate() : "显示悬浮看板".Translate();
    }

    private void SetStatusFilter(string status)
    {
        statusFilter = status;
        var activeStyle = (Style)FindResource("ActivePillBtn");
        var normalStyle = (Style)FindResource("PillBtn");
        btnStatusOpen.Style = status == "open" ? activeStyle : normalStyle;
        btnStatusAll.Style = status == "all" ? activeStyle : normalStyle;
        btnStatusDone.Style = status == "done" ? activeStyle : normalStyle;
        RefreshItemsList();
    }

    private void RefreshAll(bool syncEditorFromStore)
    {
        var (categories, allItems) = store.Snapshot("all");
        if (selectedCategory.Length > 0 && !categories.Any(c => string.Equals(c, selectedCategory, StringComparison.OrdinalIgnoreCase)))
        {
            selectedCategory = "";
            renameCategoryBox.Visibility = Visibility.Collapsed;
        }

        RefreshCategorySidebar(categories, allItems);
        RefreshCategoryComboBox(categories);
        RefreshItemsList();

        if (syncEditorFromStore && editingId != null)
        {
            var latest = store.FindById(editingId);
            if (latest == null)
                StartNewItem();
            else if (!editorDirty)
                LoadItemIntoEditor(latest);
        }
    }

    private void RefreshCategorySidebar(List<string> categories, List<TodoItem> allItems)
    {
        int allOpen = allItems.Count(x => !x.Done);
        var rows = new List<CategoryRowView>
        {
            new()
            {
                Value = "",
                Label = "全部".Translate(),
                OpenCount = allOpen,
                ToolTipText = "未完成 {0} / 共 {1}".Translate(allOpen, allItems.Count),
                IsSelected = selectedCategory.Length == 0,
                IsEditable = false
            }
        };

        foreach (string cat in categories)
        {
            int openCount = allItems.Count(x => !x.Done && string.Equals(x.Category, cat, StringComparison.OrdinalIgnoreCase));
            int totalCount = allItems.Count(x => string.Equals(x.Category, cat, StringComparison.OrdinalIgnoreCase));
            rows.Add(new CategoryRowView
            {
                Value = cat,
                Label = cat,
                OpenCount = openCount,
                ToolTipText = "未完成 {0} / 共 {1}".Translate(openCount, totalCount),
                IsSelected = string.Equals(selectedCategory, cat, StringComparison.OrdinalIgnoreCase),
                IsEditable = true
            });
        }

        icCategories.ItemsSource = rows;
        tbEmptyCategories.Visibility = categories.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool canManageSelected = selectedCategory.Length > 0;
        btnRenameCategory.IsEnabled = canManageSelected;
        btnDeleteCategory.IsEnabled = canManageSelected;
        btnRenameCategory.Opacity = canManageSelected ? 1 : 0.45;
        btnDeleteCategory.Opacity = canManageSelected ? 1 : 0.45;
    }

    private void RefreshCategoryComboBox(List<string> categories)
    {
        suppressEditorEvents = true;
        string currentText = cbCategory.Text;
        cbCategory.Items.Clear();
        foreach (string cat in categories)
            cbCategory.Items.Add(cat);
        cbCategory.Text = currentText;
        suppressEditorEvents = false;
    }

    private void RefreshItemsList()
    {
        string keyword = tbSearch.Text.Trim();
        var (_, filtered) = store.Snapshot(statusFilter, selectedCategory, keyword);
        if (priorityFilter.Length > 0)
            filtered = filtered.Where(x => string.Equals(x.Priority, priorityFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        var (_, categoryAll) = store.Snapshot("all", selectedCategory, keyword);
        if (priorityFilter.Length > 0)
            categoryAll = categoryAll.Where(x => string.Equals(x.Priority, priorityFilter, StringComparison.OrdinalIgnoreCase)).ToList();

        string scopeName = selectedCategory.Length > 0 ? selectedCategory : "全部".Translate();
        int openCount = categoryAll.Count(x => !x.Done);
        listHeaderText.Text = "{0} · 未完成 {1} / 共 {2}".Translate(scopeName, openCount, categoryAll.Count);

        tbDirectAdd.ToolTip = selectedCategory.Length > 0
            ? "回车直接添加到「{0}」分类（不经 AI）".Translate(selectedCategory)
            : "回车直接添加到「{0}」分类（不经 AI）".Translate(TodoStore.Uncategorized);

        icItems.ItemsSource = filtered.Select(item => new TaskRowView
        {
            Item = item,
            PriorityBrush = TodoUiHelper.PriorityBrush(item.Priority),
            PriorityToolTip = "优先级：{0}".Translate(TodoUiHelper.PriorityLabel(item.Priority)),
            TimeLine = item.Done && item.CompletedAt.HasValue
                ? "完成于 {0}".Translate(item.CompletedAt.Value.LocalDateTime.ToString("yyyy-MM-dd HH:mm"))
                : "创建于 {0}".Translate(item.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm")),
            IsSelected = string.Equals(editingId, item.Id, StringComparison.OrdinalIgnoreCase),
            CategoryBadgeVisibility = selectedCategory.Length == 0 ? Visibility.Visible : Visibility.Collapsed,
            ImageVisibility = store.GetImagePath(item.ImageFile) != null ? Visibility.Visible : Visibility.Collapsed
        }).ToList();

        tbEmptyList.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StartNewItem()
    {
        suppressEditorEvents = true;
        editingId = null;
        pendingImageBytes = null;
        pendingRemoveImage = false;
        editorDirty = false;

        editorHeaderText.Text = "新建待办".Translate();
        editorMetaText.Text = "直接写入所选分类，不经过 AI 总结".Translate();
        chkEditorDone.IsChecked = false;
        tbTitle.Text = "";
        cbCategory.Text = selectedCategory.Length > 0 ? selectedCategory : "";
        SelectPriority("normal");
        tbDetail.Text = "";
        UpdateEditorImageVisual(null);

        btnDeleteItem.Visibility = Visibility.Collapsed;
        btnResetEditor.Content = "清空".Translate();
        btnSaveEditor.Content = "创建待办".Translate();
        suppressEditorEvents = false;

        RefreshItemsList();
        tbTitle.Focus();
    }

    private void LoadItemIntoEditor(TodoItem item)
    {
        suppressEditorEvents = true;
        editingId = item.Id;
        pendingImageBytes = null;
        pendingRemoveImage = false;
        editorDirty = false;

        editorHeaderText.Text = "编辑待办 #{0}".Translate(item.Id);
        editorMetaText.Text = item.Done && item.CompletedAt.HasValue
            ? "创建 {0} · 完成 {1}".Translate(
                item.CreatedAt.LocalDateTime.ToString("MM-dd HH:mm"),
                item.CompletedAt.Value.LocalDateTime.ToString("MM-dd HH:mm"))
            : "创建于 {0}".Translate(item.CreatedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));

        chkEditorDone.IsChecked = item.Done;
        tbTitle.Text = item.Title;
        cbCategory.Text = item.Category;
        SelectPriority(item.Priority);
        tbDetail.Text = item.Detail;

        string? imgPath = store.GetImagePath(item.ImageFile);
        UpdateEditorImageVisual(imgPath != null ? File.ReadAllBytes(imgPath) : null);

        btnDeleteItem.Visibility = Visibility.Visible;
        btnResetEditor.Content = "还原".Translate();
        btnSaveEditor.Content = "保存修改".Translate();
        suppressEditorEvents = false;
    }

    private void SelectPriority(string? priority)
    {
        string target = string.IsNullOrWhiteSpace(priority) ? "normal" : priority.Trim().ToLowerInvariant();
        for (int i = 0; i < cbPriority.Items.Count; i++)
        {
            if (cbPriority.Items[i] is TodoUiHelper.PriorityOption opt && opt.Value == target)
            {
                cbPriority.SelectedIndex = i;
                return;
            }
        }
        cbPriority.SelectedIndex = 1;
    }

    private void MarkDirty()
    {
        if (!suppressEditorEvents) editorDirty = true;
    }

    private void SaveEditor()
    {
        string title = tbTitle.Text.Trim();
        if (title.Length == 0)
        {
            tbTitle.Focus();
            return;
        }

        string category = cbCategory.Text.Trim();
        if (category.Length == 0)
            category = selectedCategory.Length > 0 ? selectedCategory : TodoStore.Uncategorized;
        string priority = (cbPriority.SelectedItem as TodoUiHelper.PriorityOption)?.Value ?? "normal";
        string detail = tbDetail.Text;
        bool done = chkEditorDone.IsChecked == true;

        if (editingId == null)
        {
            var created = store.Add(title, category, detail, priority, pendingImageBytes, done);
            if (done && statusFilter == "open")
                SetStatusFilter("all");
            if (selectedCategory.Length > 0 && !string.Equals(selectedCategory, created.Category, StringComparison.OrdinalIgnoreCase))
                selectedCategory = created.Category;
            LoadItemIntoEditor(created);
            RefreshAll(syncEditorFromStore: false);
        }
        else
        {
            var existing = store.FindById(editingId);
            string action = existing != null && existing.Done != done
                ? (done ? "complete" : "reopen")
                : "edit";
            editorDirty = false;
            var updated = store.Update(
                editingId,
                action,
                title,
                category,
                detail,
                priority,
                pendingImageBytes,
                pendingRemoveImage);
            if (updated != null)
                LoadItemIntoEditor(updated);
            RefreshAll(syncEditorFromStore: false);
        }
    }

    private void CommitNewCategory()
    {
        string name = tbNewCategory.Text.Trim();
        if (name.Length == 0) return;
        store.AddCategory(name);
        selectedCategory = store.GetCategories()
            .FirstOrDefault(c => string.Equals(c, name, StringComparison.OrdinalIgnoreCase)) ?? name;
        tbNewCategory.Text = "";
        newCategoryBox.Visibility = Visibility.Collapsed;
        if (editingId == null && !editorDirty)
        {
            suppressEditorEvents = true;
            cbCategory.Text = selectedCategory;
            suppressEditorEvents = false;
        }
        RefreshAll(syncEditorFromStore: false);
    }

    private void BeginRenameSelectedCategory()
    {
        if (selectedCategory.Length == 0) return;
        newCategoryBox.Visibility = Visibility.Collapsed;
        tbRenameCategory.Text = selectedCategory;
        renameCategoryBox.Visibility = Visibility.Visible;
        tbRenameCategory.Focus();
        tbRenameCategory.SelectAll();
    }

    private void CommitRenameCategory()
    {
        if (selectedCategory.Length == 0) return;
        string newName = tbRenameCategory.Text.Trim();
        if (newName.Length == 0) return;
        if (store.RenameCategory(selectedCategory, newName))
        {
            selectedCategory = store.GetCategories()
                .FirstOrDefault(c => string.Equals(c, newName, StringComparison.OrdinalIgnoreCase)) ?? newName;
        }
        renameCategoryBox.Visibility = Visibility.Collapsed;
        RefreshAll(syncEditorFromStore: true);
    }

    private void DeleteSelectedCategory()
    {
        if (selectedCategory.Length == 0) return;
        string cat = selectedCategory;
        int count = store.CountItemsInCategory(cat);
        if (count > 0)
        {
            string msg = "分类「{0}」下有 {1} 条待办，删除分类后这些待办将移至「{2}」，确定删除吗？"
                .Translate(cat, count, TodoStore.Uncategorized);
            var res = MessageBoxX.Show(this, msg, "删除分类".Translate(),
                MessageBoxButton.YesNo, MessageBoxIcon.Question, DefaultButton.NoCancel);
            if (res != MessageBoxResult.Yes) return;
        }
        selectedCategory = "";
        renameCategoryBox.Visibility = Visibility.Collapsed;
        store.DeleteCategory(cat);
        RefreshAll(syncEditorFromStore: true);
    }

    private void SubmitDirectAdd()
    {
        string title = tbDirectAdd.Text.Trim();
        if (title.Length == 0) return;
        tbDirectAdd.Text = "";
        string cat = selectedCategory.Length > 0 ? selectedCategory : TodoStore.Uncategorized;
        var created = store.Add(title, cat, "", "normal", null);
        LoadItemIntoEditor(created);
        RefreshAll(syncEditorFromStore: false);
    }

    private void SetPendingEditorImage(byte[] bytes)
    {
        pendingImageBytes = bytes;
        pendingRemoveImage = false;
        MarkDirty();
        UpdateEditorImageVisual(bytes);
    }

    private void ViewCurrentEditorImage()
    {
        if (pendingImageBytes != null)
        {
            TodoUiHelper.ShowImagePopup(this, pendingImageBytes, tbTitle.Text);
            return;
        }
        if (pendingRemoveImage || editingId == null) return;
        var item = store.FindById(editingId);
        string? path = store.GetImagePath(item?.ImageFile);
        if (path != null)
            TodoUiHelper.ShowImagePopup(this, File.ReadAllBytes(path), item?.Title);
    }

    private void UpdateEditorImageVisual(byte[]? imageBytes)
    {
        if (imageBytes != null && imageBytes.Length > 0)
        {
            imagePreview.Source = TodoUiHelper.LoadBitmap(imageBytes);
            imagePreviewFrame.Visibility = Visibility.Visible;
            btnViewImage.Visibility = Visibility.Visible;
            btnRemoveImage.Visibility = Visibility.Visible;
            imageStatusText.Text = "点击缩略图查看大图".Translate();
        }
        else
        {
            imagePreview.Source = null;
            imagePreviewFrame.Visibility = Visibility.Collapsed;
            btnViewImage.Visibility = Visibility.Collapsed;
            btnRemoveImage.Visibility = Visibility.Collapsed;
            imageStatusText.Text = "无图片".Translate();
        }
    }

    // --- Event handlers wired from XAML ---

    private void TbSearch_TextChanged(object sender, TextChangedEventArgs e) => RefreshItemsList();
    private void BtnStatusOpen_Click(object sender, RoutedEventArgs e) => SetStatusFilter("open");
    private void BtnStatusAll_Click(object sender, RoutedEventArgs e) => SetStatusFilter("all");
    private void BtnStatusDone_Click(object sender, RoutedEventArgs e) => SetStatusFilter("done");
    private void BtnNewTodo_Click(object sender, RoutedEventArgs e) => StartNewItem();
    private void BtnToggleBoard_Click(object sender, RoutedEventArgs e) => plugin.ToggleBoard();

    private void CbPriorityFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        priorityFilter = (cbPriorityFilter.SelectedItem as TodoUiHelper.PriorityOption)?.Value ?? "";
        if (IsLoaded) RefreshItemsList();
    }

    private void BtnAddCategory_Click(object sender, RoutedEventArgs e)
    {
        renameCategoryBox.Visibility = Visibility.Collapsed;
        newCategoryBox.Visibility = newCategoryBox.Visibility == Visibility.Visible
            ? Visibility.Collapsed
            : Visibility.Visible;
        if (newCategoryBox.Visibility == Visibility.Visible)
        {
            tbNewCategory.Text = "";
            tbNewCategory.Focus();
        }
    }

    private void BtnConfirmNewCategory_Click(object sender, RoutedEventArgs e) => CommitNewCategory();

    private void TbNewCategory_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; CommitNewCategory(); }
        else if (e.Key == Key.Escape) { e.Handled = true; newCategoryBox.Visibility = Visibility.Collapsed; }
    }

    private void CategoryRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CategoryRowView row }) return;
        selectedCategory = row.Value;
        renameCategoryBox.Visibility = Visibility.Collapsed;
        if (editingId == null && !editorDirty)
        {
            suppressEditorEvents = true;
            cbCategory.Text = selectedCategory;
            suppressEditorEvents = false;
        }
        RefreshAll(syncEditorFromStore: false);
    }

    private void MenuRenameCategory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: CategoryRowView row } || !row.IsEditable) return;
        selectedCategory = row.Value;
        RefreshAll(syncEditorFromStore: false);
        BeginRenameSelectedCategory();
    }

    private void MenuDeleteCategory_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { CommandParameter: CategoryRowView row } || !row.IsEditable) return;
        selectedCategory = row.Value;
        RefreshAll(syncEditorFromStore: false);
        DeleteSelectedCategory();
    }

    private void BtnRenameCategory_Click(object sender, RoutedEventArgs e) => BeginRenameSelectedCategory();
    private void BtnConfirmRenameCategory_Click(object sender, RoutedEventArgs e) => CommitRenameCategory();
    private void BtnDeleteCategory_Click(object sender, RoutedEventArgs e) => DeleteSelectedCategory();

    private void TbRenameCategory_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; CommitRenameCategory(); }
        else if (e.Key == Key.Escape) { e.Handled = true; renameCategoryBox.Visibility = Visibility.Collapsed; }
    }

    private void BtnDirectAdd_Click(object sender, RoutedEventArgs e) => SubmitDirectAdd();

    private void TbDirectAdd_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; SubmitDirectAdd(); }
    }

    private void TaskRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskRowView row }) return;
        LoadItemIntoEditor(row.Item);
        RefreshItemsList();
    }

    private void TaskRowCheckBox_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not FrameworkElement { DataContext: TaskRowView row }) return;
        store.Update(row.Item.Id, row.Item.Done ? "reopen" : "complete", null, null, null, null);
    }

    private void EditorField_Changed(object sender, RoutedEventArgs e) => MarkDirty();

    private void BtnPickImage_Click(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Filter = "图片".Translate() + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" };
        if (picker.ShowDialog() != true) return;
        SetPendingEditorImage(File.ReadAllBytes(picker.FileName));
    }

    private void BtnPasteImage_Click(object sender, RoutedEventArgs e)
    {
        byte[]? png = TodoUiHelper.TryReadClipboardPng();
        if (png != null) SetPendingEditorImage(png);
    }

    private void BtnViewImage_Click(object sender, RoutedEventArgs e) => ViewCurrentEditorImage();
    private void ImagePreview_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => ViewCurrentEditorImage();

    private void BtnRemoveImage_Click(object sender, RoutedEventArgs e)
    {
        pendingImageBytes = null;
        pendingRemoveImage = true;
        MarkDirty();
        UpdateEditorImageVisual(null);
    }

    private void BtnDeleteItem_Click(object sender, RoutedEventArgs e)
    {
        if (editingId == null) return;
        var res = MessageBoxX.Show(this, "确定删除这条待办事项吗？".Translate(), "删除待办".Translate(),
            MessageBoxButton.YesNo, MessageBoxIcon.Question, DefaultButton.NoCancel);
        if (res != MessageBoxResult.Yes) return;

        string id = editingId;
        editingId = null;
        editorDirty = false;
        store.Update(id, "delete", null, null, null, null);
        StartNewItem();
    }

    private void BtnResetEditor_Click(object sender, RoutedEventArgs e)
    {
        if (editingId == null)
        {
            StartNewItem();
            return;
        }
        var item = store.FindById(editingId);
        if (item != null) LoadItemIntoEditor(item);
        else StartNewItem();
    }

    private void BtnSaveEditor_Click(object sender, RoutedEventArgs e) => SaveEditor();
}
