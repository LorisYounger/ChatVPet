using ChatVPet.ChatProcess;
using LinePutScript;
using LinePutScript.Localization.WPF;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Controls;
using VPet_Simulator.Core;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.ChatVPet;

public partial class CVPPlugin : MainPlugin
{
    public VPetChatProcess VPetChatProcess = new();
    public OpenAIChatConfig? OpenAIConfig;
    public CVPTTalkAPI? TalkAPI;
    public Task Ready { get; private set; } = Task.CompletedTask;
    private GameHost? gameHost;
    private readonly object saveGate = new();
    private readonly string settingsPath;
    internal byte[]? CurrentTurnImage;
    public string CurrentLanguage =>
        !string.IsNullOrWhiteSpace(MW.Set.Language) && !string.Equals(MW.Set.Language, "null", StringComparison.OrdinalIgnoreCase)
            ? MW.Set.Language
            : LocalizeCore.CurrentCulture;
    public CVPPlugin(IMainWindow mainwin) : this(mainwin, ExtensionValue.BaseDirectory) { }
    public CVPPlugin(IMainWindow mainwin, string storageDirectory) : base(mainwin)
    {
        settingsPath = Path.Combine(storageDirectory, "ChatVPetProcess.Settings.json");
    }
    public override string PluginName => "ChatVPetProcess";

    public override void LoadPlugin()
    {
        try { new ChatFiles("chatvpet_process").CreateDocumentFolder(); }
        catch (Exception ex) { MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message); }
        Ready = Task.Run(() =>
        {
            string path = settingsPath;
            OpenAIConfig = File.Exists(path) ? JsonConvert.DeserializeObject<OpenAIChatConfig>(File.ReadAllText(path))! : new OpenAIChatConfig();
            EnsureSave();
        });
        TalkAPI = new CVPTTalkAPI(this);
        MW.TalkAPI.Add(TalkAPI);
        var settings = new MenuItem { Header = "ChatVPetProcess" };
        settings.Click += (_, _) => Setting();
        MW.Main.ToolBar.MenuMODConfig.Items.Add(settings);
        var diary = new MenuItem { Header = "桌宠日记".Translate() };
        diary.Click += async (_, _) =>
        {
            try { await Ready; await Task.Run(EnsureSave); new winDiary(this).ShowDialog(); }
            catch (Exception ex) { MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message); }
        };
        MW.Main.ToolBar.MenuMODConfig.Items.Add(diary);

    }

    public void EnsureSave()
    {
        lock (saveGate)
        {
            if (gameHost?.IsCurrentSave == true) return;
            var process = new VPetChatProcess();
            var host = new GameHost(MW, process, "chatvpet_process");
            var line = host.Save.Data["chatvpet_process"];
            string? history = line[(gstr)"history"];
            if (!string.IsNullOrEmpty(history))
            {
                var data = JObject.Parse(history);
                process.Dialogues = data["dialogues"]!.ToObject<List<Dialogue>>()!;
                process.DiaryEntries = data["diaries"]!.ToObject<List<DiaryEntry>>()!;
                process.Summaries = data["summaries"]?.ToObject<List<ConversationSummary>>() ?? [];
                if (process.DiaryEntries.Count > 0) DiaryEntry.EnsureCounterAbove(process.DiaryEntries.Max(x => x.Id));
            }
            VPetChatProcess = process;
            process.Checkpoint = () => line[(gstr)"history"] = JsonConvert.SerializeObject(new
            {
                dialogues = process.Dialogues, diaries = process.DiaryEntries, summaries = process.Summaries
            });
            process.RecoverInterruptedTurns();
            string committed = line[(gstr)"last_receipt"] ?? "";
            if (committed.Length > 0) process.ReceiveReceipt(JsonConvert.DeserializeObject<HostReceipt>(committed)!);
            process.AllowTool = host.IsToolAllowed;
            process.ScreenshotFunction = turn => host.IsCurrentSave ? ObserveScreenshot(turn)
                : new HostReceipt { Status = "skipped", Facts = "已切换存档。" };
            process.QuitFunction = _ => FinishQuit(host);
            ReloadKnowledge();
            process.SetLanguage(CurrentLanguage);
            host.RegisterTools();
            SyncPlugins(process);
            ConfigureModels();
            gameHost = host;
        }
    }

    internal void SyncPlugins(VPetChatProcess process)
    {
        process.RegisterPluginManifests(
            ChatPluginHost.BuildManifests(MW, CurrentLanguage),
            (pluginId, toolCode, turn, args) => ChatPluginHost.TryExecute(MW, pluginId, toolCode, turn, args, CurrentTurnImage, out var receipt)
                ? receipt
                : new HostReceipt { Status = "skipped", Facts = "插件未就绪。" });
    }

    public override void GameLoaded() => TalkAPI?.RefreshPlugins();

    internal bool IsCurrentProcess(VPetChatProcess process) => process == VPetChatProcess && gameHost?.IsCurrentSave == true;

    internal void ImportCloud(string file, VPetChatProcess target)
    {
        var data = JObject.Parse(File.ReadAllText(file));
        var settings = data["settings"] ?? throw new InvalidDataException("缺少模型设置。");
        var chat = (string?)settings["Model"] ?? throw new InvalidDataException("缺少聊天模型。");
        var tool = (string?)settings["ToolModel"] ?? throw new InvalidDataException("缺少 ToolCall 模型。");
        var dialogues = data["dialogues"]!.ToObject<List<Dialogue>>()!;
        var diaries = data["diaries"]!.ToObject<List<DiaryEntry>>()!;
        var summaries = data["summaries"]!.ToObject<List<ConversationSummary>>()!;
        lock (saveGate)
        {
            EnsureSave();
            if (target != VPetChatProcess) throw new InvalidOperationException("目标存档已经切换。");
            VPetChatProcess.ImportConversation(dialogues, diaries, summaries);
            OpenAIConfig!.Model = chat;
            OpenAIConfig.ToolModel = tool;
            OpenAIConfig.UseChatVPetPrompt = (bool?)settings["UseChatVPetPrompt"] == true;
            if ((bool?)settings["UseChatVPetVision"] is bool visionByChatVPet) OpenAIConfig.UseChatVPetVision = visionByChatVPet;
            if ((string?)settings["EmbeddingModel"] is string embedding) OpenAIConfig.EmbeddingModel = embedding;
            MW.Save();
            ConfigureModels();
        }
    }

    public void ReloadKnowledge()
    {
        var process = VPetChatProcess;
        process.KnowledgeDataBases.Clear();
        string petName = string.IsNullOrWhiteSpace(MW.Core.Save?.Name) ? "萝莉斯" : MW.Core.Save.Name.Trim();
        process.AddKnowledgeDataBase(Properties.Resources.VpetKnowledgeDataBase.Replace("\r", "").Replace("{0}", petName).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        process.AddKnowledgeDataBase(KnowledgeDataBase.Split('\n', StringSplitOptions.RemoveEmptyEntries));
        foreach (var item in MW.Foods) process.AddKnowledgeDataBase($"物品: {item.TranslateName}; {item.Description}");
        foreach (var work in MW.Core.Graph!.GraphConfig.Works) process.AddKnowledgeDataBase($"活动: {work.NameTrans}; {work.Type}; {work.Time}分钟");
        // Numeric game state is exposed only by read_state/list_items, never as cached knowledge.
    }

    internal string RenderSystemPrompt(bool? useChatVPetPrompt = null) =>
        ChatProtocol.RenderSystem(MW.Core.Save!.Name, MW.Core.Save!.HostName,
            useChatVPetPrompt ?? OpenAIConfig?.UseChatVPetPrompt == true, CurrentLanguage);

    private string ResolveCurrentActivity()
    {
        string lang = ChatProtocol.NormalizeLanguage(CurrentLanguage);
        return MW.Main.State switch
        {
            Main.WorkingState.Work => !string.IsNullOrWhiteSpace(MW.Main.NowWork?.NameTrans)
                ? MW.Main.NowWork.NameTrans
                : (MW.Main.NowWork?.Name ?? (lang == ChatProtocol.English ? "Working" : "工作")),
            Main.WorkingState.Sleep => lang == ChatProtocol.English ? "Sleeping" : (lang == ChatProtocol.TraditionalChinese ? "睡覺" : "睡觉"),
            Main.WorkingState.Travel => lang == ChatProtocol.English ? "Traveling" : "旅行",
            _ => lang == ChatProtocol.English ? "Idle" : (lang == ChatProtocol.TraditionalChinese ? "空閒" : "空闲")
        };
    }

    public string SampleState() =>
        ChatProtocol.FormatState(DateTime.Now, MW.Set.EnableFunction, MW.Core.Save!.Mode.ToString(),
            MW.Core.Save!.Likability, CurrentLanguage, MW.Core.Save!.HostName, ResolveCurrentActivity());

    public override void Save()
    {
        if (OpenAIConfig == null) return;
        File.WriteAllText(settingsPath + ".tmp", JsonConvert.SerializeObject(OpenAIConfig, Formatting.Indented), Encoding.UTF8);
        File.Move(settingsPath + ".tmp", settingsPath, true);
    }

    public override async void Setting()
    {
        try { await Ready; await Task.Run(EnsureSave); new winSetting(this).ShowDialog(); }
        catch (Exception ex) { MW.Main.LabelDisplayShow("ChatVPet: " + ex.Message); }
    }
    public override void EndGame()
    {
        chatApi?.Dispose(); toolApi?.Dispose(); embeddingApi?.Dispose(); rerankApi?.Dispose(); searchApi?.Dispose();
    }
}
