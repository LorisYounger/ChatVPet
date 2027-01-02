using LinePutScript.Localization.WPF;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ChatVPet.ChatProcess;
using Microsoft.CognitiveServices.Speech;
using Panuon.WPF.UI;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;
using static VPet_Simulator.Core.GraphInfo;

namespace VPet.Plugin.ChatVPet
{
    public class CVPTTalkAPI : TalkBox
    {
        private sealed class ModeOption
        {
            public string PluginId { get; set; } = "";
            public string Label { get; set; } = "";
            public override string ToString() => Label;
        }

        public Button btnvoice;
        private WrittenFileLinks? fileLinks;
        private readonly ComboBox cbMode = new() { MinWidth = 76, Height = 24, FontSize = 12, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly Border imagePreviewHost;
        private readonly Image imagePreview;
        private readonly TextBlock imagePreviewLabel;
        private readonly TextBlock displayedOptions = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(5) };
        private readonly ScrollViewer optionsHost;
        private readonly Button retryReply = new() { Content = "重试结果回复".Translate(), Margin = new Thickness(0, 4, 0, 0), IsEnabled = false, Visibility = Visibility.Collapsed };
        private byte[]? pendingImage;
        private string selectedPluginId = "";
        private VPetChatProcess? lastRefreshedProcess;
        private int lastDialogueCount = -1;
        private int lastTurnRevision = -1;
        private bool lastTurnPending;

        public CVPTTalkAPI(CVPPlugin mainPlugin) : base(mainPlugin)
        {
            Plugin = mainPlugin;

            MainGrid.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(0, GridUnitType.Auto) });
            btnvoice = new Button()
            {
                Content = "\uEF50",
                FontFamily = (FontFamily)Application.Current.Resources["RemixIcon"],
                BorderThickness = new Thickness(2),
                BorderBrush = Function.ResourcesBrush(Function.BrushType.DARKPrimaryDarker),
                Background = Function.ResourcesBrush(Function.BrushType.SecondaryLight),
                ToolTip = "长按启用语音输入".Translate(),//TODO:未来做快捷键识别
                Cursor = Cursors.Hand,
                FontSize = 30,
                Margin = new Thickness(5, 0, 0, 0),
                Visibility = Plugin.AzureVoiceEnable ? Visibility.Visible : Visibility.Collapsed
            };

            btnvoice.PreviewMouseLeftButtonDown += async (_, _) => await VoiceRecognize();
            btnvoice.PreviewMouseLeftButtonUp += (_, _) => voiceHeld = false;
            btnvoice.LostMouseCapture += (_, _) => voiceHeld = false;
            ButtonHelper.SetCornerRadius(btnvoice, new CornerRadius(4));
            Grid.SetColumn(btnvoice, 3);
            MainGrid.Children.Add(btnvoice);

            PublicGrid.Margin = new Thickness(0, 3, 0, 1);
            PublicGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PublicGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PublicGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            PublicGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var actionBar = new DockPanel { LastChildFill = false };
            ApplyModeSelectorBaseStyle();
            cbMode.Margin = new Thickness(0, 0, 6, 0);
            cbMode.ToolTip = "选择默认聊天或直通指定插件".Translate();
            cbMode.DropDownOpened += (_, _) => Plugin.MW.Main.ToolBar?.CloseTimer?.Stop();
            cbMode.SelectionChanged += (_, _) =>
            {
                selectedPluginId = (cbMode.SelectedItem as ModeOption)?.PluginId ?? "";
                UpdateModeSelectorStyle();
                TextBoxHelper.SetWatermark(tbTalk, selectedPluginId.Length > 0
                    ? "直通 {0}...".Translate(((ModeOption)cbMode.SelectedItem).Label)
                    : "和桌宠说".Translate());
            };
            actionBar.Children.Add(cbMode);

            var captureBtn = CreateActionBarButton(
                "框选画面".Translate(),
                "框选屏幕区域附带发送".Translate(),
                new Thickness(0, 0, 6, 0));
            captureBtn.Click += (_, _) => CapturePendingRegion();
            actionBar.Children.Add(captureBtn);

            var imageButton = CreateActionBarButton(
                "图片".Translate(),
                "选择图片附带发送（也支持 Ctrl+V 粘贴）".Translate(),
                new Thickness(0));
            imageButton.Click += (_, _) =>
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Filter = "图片".Translate() + "|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp" };
                if (picker.ShowDialog() != true) return;
                SetPendingImage(File.ReadAllBytes(picker.FileName), "已附加图片，发送时一并上传".Translate());
            };
            actionBar.Children.Add(imageButton);
            Grid.SetRow(actionBar, 0);
            PublicGrid.Children.Add(actionBar);

            imagePreview = new Image
            {
                MaxHeight = 56,
                MaxWidth = 120,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 8, 0)
            };
            var removeImgBtn = CreateActionBarButton("移除".Translate(), null, new Thickness(0));
            removeImgBtn.Padding = new Thickness(8, 0, 8, 0);
            removeImgBtn.Click += (_, _) => ClearPendingImage();
            var previewRow = new DockPanel();
            DockPanel.SetDock(removeImgBtn, Dock.Right);
            previewRow.Children.Add(removeImgBtn);
            var previewLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            previewLeft.Children.Add(imagePreview);
            imagePreviewLabel = new TextBlock
            {
                Text = "已附加图片，发送时一并上传".Translate(),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.85
            };
            previewLeft.Children.Add(imagePreviewLabel);
            previewRow.Children.Add(previewLeft);
            imagePreviewHost = new Border
            {
                Background = Function.ResourcesBrush(Function.BrushType.SecondaryLighter),
                BorderBrush = Function.ResourcesBrush(Function.BrushType.SecondaryDark),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = previewRow
            };
            Grid.SetRow(imagePreviewHost, 1);
            PublicGrid.Children.Add(imagePreviewHost);

            optionsHost = new ScrollViewer
            {
                Content = displayedOptions,
                MaxHeight = 160,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Visibility = Visibility.Collapsed
            };
            Grid.SetRow(optionsHost, 2);
            PublicGrid.Children.Add(optionsHost);

            Grid.SetRow(retryReply, 3);
            PublicGrid.Children.Add(retryReply);
            retryReply.Click += async (_, _) =>
            {
                var turn = Plugin.VPetChatProcess.Dialogues.Select(x => x.Turn)
                    .LastOrDefault(x => x?.PendingReply == true);
                if (turn != null) await RetryTurn(turn.TurnId);
            };

            tbTalk.PreviewKeyDown += TbTalk_PreviewKeyDown;
            DataObject.AddPastingHandler(tbTalk, TbTalk_Pasting);
            RefreshPlugins();

            IsVisibleChanged += async (_, _) =>
            {
                if (!IsVisible || !IsEnabled) return;
                RefreshPlugins();
                try
                {
                    await Plugin.Ready;
                    await Task.Run(Plugin.EnsureSave);
                    await RefreshSavedConversation();
                }
                catch (Exception ex) { Plugin.MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message); }
            };
        }

        private static Button CreateActionBarButton(string content, string? tooltip, Thickness margin)
        {
            var btn = new Button
            {
                Content = content,
                Height = 24,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Padding = new Thickness(10, 0, 10, 0),
                Margin = margin,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                Foreground = Function.ResourcesBrush(Function.BrushType.PrimaryText),
                Background = Function.ResourcesBrush(Function.BrushType.SecondaryLight),
                BorderBrush = Function.ResourcesBrush(Function.BrushType.DARKPrimary),
                BorderThickness = new Thickness(1.5)
            };
            ButtonHelper.SetCornerRadius(btn, new CornerRadius(5));
            ButtonHelper.SetHoverBackground(btn, Function.ResourcesBrush(Function.BrushType.Secondary));
            ButtonHelper.SetHoverForeground(btn, Function.ResourcesBrush(Function.BrushType.PrimaryText));
            return btn;
        }

        private void ApplyModeSelectorBaseStyle()
        {
            if (Application.Current?.TryFindResource("StandardComboBoxStyle") is Style style)
                cbMode.Style = style;
            cbMode.Height = 24;
            cbMode.MinWidth = 76;
            cbMode.FontSize = 12;
            cbMode.FontWeight = FontWeights.SemiBold;
            cbMode.Cursor = Cursors.Hand;
            cbMode.Padding = new Thickness(8, 0, 18, 0);
            cbMode.VerticalAlignment = VerticalAlignment.Center;
            cbMode.VerticalContentAlignment = VerticalAlignment.Center;
            cbMode.BorderThickness = new Thickness(1.5);
            ComboBoxHelper.SetCornerRadius(cbMode, new CornerRadius(5));
            ComboBoxHelper.SetFocusedBorderBrush(cbMode, Function.ResourcesBrush(Function.BrushType.DARKPrimaryDarker));
            ComboBoxHelper.SetItemsHeight(cbMode, 26);
            ComboBoxHelper.SetItemsPadding(cbMode, new Thickness(10, 0, 10, 0));
            ComboBoxHelper.SetItemsCornerRadius(cbMode, new CornerRadius(4));
            DropDownHelper.SetMinHeight(cbMode, 0);
            DropDownHelper.SetMaxHeight(cbMode, 220);
            DropDownHelper.SetCornerRadius(cbMode, new CornerRadius(5));
            VirtualizingPanel.SetScrollUnit(cbMode, ScrollUnit.Item);
            ScrollViewer.SetCanContentScroll(cbMode, false);
            UpdateModeSelectorStyle();
        }

        private void UpdateModeSelectorStyle()
        {
            bool direct = selectedPluginId.Length > 0;
            cbMode.Foreground = Function.ResourcesBrush(Function.BrushType.PrimaryText);
            cbMode.Background = Function.ResourcesBrush(direct ? Function.BrushType.Primary : Function.BrushType.SecondaryLight);
            cbMode.BorderBrush = Function.ResourcesBrush(direct ? Function.BrushType.DARKPrimaryDarker : Function.BrushType.DARKPrimary);
            ComboBoxHelper.SetHoverBackground(cbMode, Function.ResourcesBrush(direct ? Function.BrushType.PrimaryDark : Function.BrushType.Secondary));
            ComboBoxHelper.SetHoverBorderBrush(cbMode, Function.ResourcesBrush(direct ? Function.BrushType.DARKPrimaryDarker : Function.BrushType.DARKPrimaryDark));
        }

        public void RefreshPlugins()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.InvokeAsync(RefreshPlugins);
                return;
            }
            string current = selectedPluginId;
            cbMode.Items.Clear();
            cbMode.Items.Add(new ModeOption { PluginId = "", Label = "聊天".Translate() });
            foreach (var plugin in ChatPluginHost.Discover(Plugin.MW))
                cbMode.Items.Add(new ModeOption { PluginId = plugin.PluginId, Label = plugin.DisplayName });
            int index = 0;
            for (int i = 1; i < cbMode.Items.Count; i++)
            {
                if (cbMode.Items[i] is ModeOption opt && string.Equals(opt.PluginId, current, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }
            cbMode.SelectedIndex = index;
        }

        private void SetPendingImage(byte[] imageBytes, string label)
        {
            pendingImage = imageBytes;
            using var ms = new MemoryStream(imageBytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            imagePreview.Source = bmp;
            imagePreviewLabel.Text = label;
            imagePreviewHost.Visibility = Visibility.Visible;
            Plugin.MW.Main.ToolBar?.CloseTimer?.Stop();
            if (string.IsNullOrWhiteSpace(tbTalk.Text))
            {
                tbTalk.Text = selectedPluginId.Length > 0 ? "整理这张图片".Translate() : "看看这张图片".Translate();
                tbTalk.SelectAll();
            }
            else
            {
                tbTalk.CaretIndex = tbTalk.Text.Length;
            }
            tbTalk.Focus();
        }

        private void ClearPendingImage()
        {
            pendingImage = null;
            imagePreview.Source = null;
            imagePreviewHost.Visibility = Visibility.Collapsed;
            var toolBar = Plugin.MW.Main.ToolBar;
            if (toolBar != null && string.IsNullOrEmpty(tbTalk.Text) && !toolBar.IsMouseOver)
                toolBar.CloseTimer?.Start();
        }

        private void TbTalk_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control
                && TryAttachClipboardImage())
            {
                e.Handled = true;
            }
        }

        private void TbTalk_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (TryAttachClipboardImage())
            {
                e.CancelCommand();
                e.Handled = true;
            }
        }

        private bool TryAttachClipboardImage()
        {
            try
            {
                byte[]? png = ReadClipboardImagePng();
                if (png == null || png.Length == 0) return false;
                SetPendingImage(png, "已附加剪贴板图片，发送时一并上传".Translate());
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[]? ReadClipboardImagePng()
        {
            if (System.Windows.Forms.Clipboard.ContainsImage())
            {
                using var drawingImage = System.Windows.Forms.Clipboard.GetImage();
                if (drawingImage != null)
                {
                    using var ms = new MemoryStream();
                    drawingImage.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            if (Clipboard.ContainsImage())
            {
                var source = Clipboard.GetImage();
                if (source != null)
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(source));
                    using var ms = new MemoryStream();
                    encoder.Save(ms);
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
            return null;
        }

        private void CapturePendingRegion()
        {
            var toolBar = Plugin.MW.Main.ToolBar;
            toolBar?.CloseTimer?.Stop();
            try
            {
                var png = RegionCaptureWindow.Capture();
                if (png == null || png.Length == 0) return;
                SetPendingImage(png, "已附加选区截图，发送时一并上传".Translate());
            }
            catch (Exception ex)
            {
                Plugin.MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message);
            }
            finally
            {
                if (toolBar != null)
                {
                    toolBar.Visibility = Visibility.Visible;
                    if (pendingImage != null || tbTalk.Text.Length > 0)
                        toolBar.CloseTimer?.Stop();
                }
            }
        }

        private void SetDisplayedOptions(string text)
        {
            displayedOptions.Text = text;
            optionsHost.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SetRetryEnabled(bool enabled)
        {
            retryReply.IsEnabled = enabled;
            retryReply.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        }

        public async Task RetryTurn(string turnId)
        {
            if (!IsEnabled) return;
            IsEnabled = false;
            SetRetryEnabled(false);
            try
            {
                await Plugin.Ready;
                await Task.Run(() =>
                {
                    Plugin.EnsureSave();
                    var process = Plugin.VPetChatProcess;
                    if (!process.Dialogues.Any(x => x.Turn?.TurnId == turnId)) return;
                    process.RetryReply(turnId, response => Present(process, response));
                });
            }
            catch (Exception ex) { Plugin.MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message); }
            finally { IsEnabled = true; await RefreshSavedConversation(); }
        }

        private async Task RefreshSavedConversation()
        {
            var process = Plugin.VPetChatProcess;
            var snapshot = await Task.Run(process.ReadMemories);
            if (!Plugin.IsCurrentProcess(process)) return;
            int count = snapshot.History.Length;
            int revSum = snapshot.History.Sum(x => x.Turn?.ReceiptRevision ?? 0);
            bool anyPending = snapshot.History.Any(x => x.Turn?.PendingReply == true);
            if (ReferenceEquals(process, lastRefreshedProcess)
                && count == lastDialogueCount
                && revSum == lastTurnRevision
                && anyPending == lastTurnPending)
                return;
            lastRefreshedProcess = process;
            lastDialogueCount = count;
            lastTurnRevision = revSum;
            lastTurnPending = anyPending;
            var turns = snapshot.History.Select(x => x.Turn).Where(x => x != null).ToList();
            SetDisplayedOptions(turns.SelectMany(x => x!.Receipts).LastOrDefault(x => x.DisplayedItems.Count > 0)?.Facts ?? "");
            SetRetryEnabled(anyPending);
        }

        private bool voiceHeld;
        private bool voiceWorking;
        private async Task VoiceRecognize()
        {
            if (!Plugin.AzureVoiceEnable) return;
            voiceHeld = true;
            if (voiceWorking) return;
            voiceWorking = true;
            try
            {
                var key = Plugin.AzureKey;
                var region = Plugin.AzureRegion;
                var language = Plugin.AzureRecognitionLanguage;
                using var recognizer = await Task.Run(() =>
                {
                    var config = SpeechConfig.FromSubscription(key, region);
                    config.SpeechRecognitionLanguage = language;
                    return new SpeechRecognizer(config);
                });
                while (voiceHeld && Plugin.AzureVoiceEnable)
                {
                    var result = await recognizer.RecognizeOnceAsync();
                    if (!Plugin.AzureVoiceEnable) break;
                    if (result.Reason == ResultReason.Canceled)
                    {
                        var cancellation = CancellationDetails.FromResult(result);
                        if (cancellation.Reason == CancellationReason.Error)
                            Plugin.MW.Main.LabelDisplayShow("语音输入失败：{0}".Translate(cancellation.ErrorCode));
                        break;
                    }
                    if (!string.IsNullOrEmpty(result.Text)) tbTalk.AppendText(result.Text);
                }
            }
            catch (Exception ex) { Plugin.MW.Main.LabelDisplayShow("语音输入失败：{0}".Translate(ex.Message)); }
            finally { voiceWorking = false; }
        }
        protected CVPPlugin Plugin;
        public override string APIName => "ChatVPetProcess";
        private Task<bool> lastSpeech = Task.FromResult(true);
        public bool LastSpeechCompleted => lastSpeech.IsCompletedSuccessfully && lastSpeech.Result;
        public override void Responded(string content)
        {
            var image = Interlocked.Exchange(ref pendingImage, null);
            if (image != null) _ = Dispatcher.InvokeAsync(ClearPendingImage);
            RespondWithImage(content, image);
        }

        public void RespondWithImage(string content, byte[]? image)
        {
            if (string.IsNullOrWhiteSpace(content) && image == null) return;
            var (directPluginId, cleanContent) = ChatPluginRouting.Resolve(
                content, selectedPluginId, ChatPluginHost.Discover(Plugin.MW), image != null);
            if (string.IsNullOrWhiteSpace(cleanContent)) return;
            _ = Dispatcher.InvokeAsync(() => IsEnabled = false);
            bool hasPendingReply = false;
            try
            {
                Plugin.Ready.GetAwaiter().GetResult();
                var previousProcess = Plugin.VPetChatProcess;
                Plugin.EnsureSave();
                var process = Plugin.VPetChatProcess;
                Plugin.SyncPlugins(process);
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (!ReferenceEquals(previousProcess, process)) SetDisplayedOptions("");
                    SetRetryEnabled(false);
                });
                process.HostState = Plugin.SampleState();
                process.SystemDescription = Plugin.RenderSystemPrompt();
                string observation = "";
                if (image != null)
                    observation = Plugin.ObserveAttachedImage(cleanContent, image);
                Plugin.CurrentTurnImage = image;
                try
                {
                    process.Ask(cleanContent, observation, response => Present(process, response), new ProcessControl(),
                        directPluginId: directPluginId, hasAttachedImage: image != null);
                }
                finally { Plugin.CurrentTurnImage = null; }
                _ = Task.Run(() =>
                {
                    try { process.CompressHistory(); }
                    catch (Exception) { }
                });
            }
            catch (Exception ex)
            {
                Plugin.MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message);
                hasPendingReply = Plugin.VPetChatProcess.Dialogues.LastOrDefault()?.Turn?.PendingReply == true;
            }
            finally
            {
                _ = Dispatcher.InvokeAsync(() =>
                {
                    if (hasPendingReply) SetRetryEnabled(true);
                    IsEnabled = true;
                });
            }
        }

        private void Present(VPetChatProcess process, ProcessResponse response)
        {
            if (!Plugin.IsCurrentProcess(process)) return;
            if (response.DisplayedList != null) Dispatcher.Invoke(() => SetDisplayedOptions(response.DisplayedList));
            if (string.IsNullOrEmpty(response.Reply))
            {
                if (response.WrittenFiles.Length > 0) Dispatcher.Invoke(() =>
                {
                    if (fileLinks?.Tag as string == response.TurnId)
                        foreach (string path in response.WrittenFiles) fileLinks.AddFile(path);
                });
                return;
            }
            // Operations can run while the initial speech is playing; subsequent replies remain ordered.
            lastSpeech.GetAwaiter().GetResult();
            if (!Plugin.IsCurrentProcess(process)) return;
            var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool shown = false;
            var bar = Plugin.MW.Main.MsgBar;
            void OnEnd() { if (shown) ended.TrySetResult(true); }
            void OnLoaded(object sender, RoutedEventArgs e) => shown = true;
            void OnUnloaded(object sender, RoutedEventArgs e)
            {
                if (shown && bar.Visibility == Visibility.Visible) ended.TrySetResult(false); // Replaced by another host message.
            }
            var marker = Dispatcher.Invoke(() =>
            {
                string tokenText = !Plugin.ShowToken
                    ? ""
                    : Plugin.HasChatCacheUsage
                        ? "聊天 {0}, 操作 {1}, 日记 {2} Token, 缓存 {3}/{4} 输入Token".Translate(Plugin.ChatTokens, Plugin.ToolTokens, Plugin.SummaryTokens, Plugin.ChatCachedTokens, Plugin.ChatPromptTokens)
                        : "聊天 {0}, 操作 {1}, 日记 {2} Token, 缓存未报告".Translate(Plugin.ChatTokens, Plugin.ToolTokens, Plugin.SummaryTokens);
                var text = new TextBlock { Text = tokenText, FontSize = 20 };
                var panel = new StackPanel();
                fileLinks = new WrittenFileLinks { Tag = response.TurnId };
                foreach (string path in response.WrittenFiles) fileLinks.AddFile(path);
                panel.Children.Add(fileLinks);
                panel.Children.Add(text);
                panel.Loaded += OnLoaded; panel.Unloaded += OnUnloaded;
                return panel;
            });
            bar.EndAction += OnEnd;
            string? graph = null;
            if (!response.SuppressSayAnimation && response.Expression != null)
            {
                graph = Plugin.MW.Core.Graph!.FindGraphs(response.Expression, AnimatType.A_Start, Plugin.MW.Core.Save!.Mode)
                    ?.FirstOrDefault(g => g.GraphInfo.Type == GraphType.Say && string.Equals(g.GraphInfo.Name, response.Expression, StringComparison.OrdinalIgnoreCase))?.GraphInfo.Name;
            }
            Plugin.MW.Main.Say(response.Reply, marker, graph);
            lastSpeech = FinishSpeech();
            if (response.QuitAfterSpeech) lastSpeech.GetAwaiter().GetResult();

            async Task<bool> FinishSpeech()
            {
                try
                {
                    if (!await ended.Task.WaitAsync(TimeSpan.FromMinutes(2)).ConfigureAwait(false)) return false;
                    var until = DateTime.UtcNow.AddMinutes(2);
                    while (Plugin.MW.Main.PlayingVoice && DateTime.UtcNow < until) await Task.Delay(100).ConfigureAwait(false);
                    return !Plugin.MW.Main.PlayingVoice;
                }
                catch (TimeoutException) { return false; }
                finally
                {
                    bar.EndAction -= OnEnd;
                    if (!Dispatcher.HasShutdownStarted)
                        await Dispatcher.InvokeAsync(() => { marker.Loaded -= OnLoaded; marker.Unloaded -= OnUnloaded; });
                }
            }
        }

        public override void Setting() => Plugin.Setting();
    }
}
