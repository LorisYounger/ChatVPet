#nullable enable
using Microsoft.Win32;
using LinePutScript.Localization.WPF;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VPet.Plugin.ChatVPet;

public partial class ChatFolderEditor : UserControl
{
    private ChatFiles? files;

    public ChatFolderEditor()
    {
        InitializeComponent();
        Folders.SelectionChanged += (_, _) => UpdateButtons();
        UpdateButtons();
    }

    private IEnumerable<string> Paths => Folders.Items.Cast<string>();

    internal void LoadFolders(ChatFiles files)
    {
        this.files = files;
        ReadAnywhere.IsChecked = files.ReadAnywhere;
        ShowFolders(files.Folders, 0);
    }

    private void ShowFolders(IEnumerable<string> paths, int selectedIndex)
    {
        Folders.Items.Clear();
        foreach (string path in paths) Folders.Items.Add(path);
        Folders.SelectedIndex = Math.Min(selectedIndex, Folders.Items.Count - 1);
        if (Folders.SelectedItem != null) Folders.ScrollIntoView(Folders.SelectedItem);
    }

    private void SaveFolders(List<string> paths, int selectedIndex)
    {
        if (files == null) return;
        try { files.SaveFolders(paths); }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            MessageBox.Show(Window.GetWindow(this), ex.Message, "允许写入文件的目录".Translate());
            return;
        }
        ShowFolders(paths, selectedIndex);
    }

    private void ReadAnywhere_Click(object sender, RoutedEventArgs e)
    {
        if (files == null) return;
        bool enabled = ReadAnywhere.IsChecked == true;
        try { files.ReadAnywhere = enabled; }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            ReadAnywhere.IsChecked = !enabled;
            MessageBox.Show(Window.GetWindow(this), ex.Message, ReadAnywhere.Content.ToString());
        }
    }

    private void AddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var paths = Paths.ToList();
        int index = -1;
        foreach (string path in dialog.FolderNames)
        {
            index = paths.FindIndex(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) continue;
            index = paths.Count;
            paths.Add(path);
        }
        SaveFolders(paths, index);
    }

    private void SetDefault(object sender, RoutedEventArgs e)
    {
        var paths = Paths.ToList();
        string path = paths[Folders.SelectedIndex];
        paths.RemoveAt(Folders.SelectedIndex);
        paths.Insert(0, path);
        SaveFolders(paths, 0);
    }

    private void RemoveFolder(object sender, RoutedEventArgs e)
    {
        int index = Folders.SelectedIndex;
        var paths = Paths.ToList();
        paths.RemoveAt(index);
        SaveFolders(paths, index);
    }

    private void UpdateButtons()
    {
        DefaultButton.IsEnabled = Folders.SelectedIndex > 0;
        RemoveButton.IsEnabled = Folders.SelectedIndex >= 0;
    }
}
