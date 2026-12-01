using ChatVPet.ChatProcess;
using LinePutScript.Localization.WPF;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.ChatVPet.TodoRecordpad;

public sealed class TodoRecordpadPlugin : MainPlugin, IChatVPetPlugin
{
    public TodoStore Store { get; }
    private TodoBoardWindow? boardWindow;
    private TodoManagerWindow? managerWindow;

    internal event Action<bool>? BoardVisibilityChanged;

    public TodoRecordpadPlugin(IMainWindow mainwin) : this(mainwin, null) { }

    public TodoRecordpadPlugin(IMainWindow mainwin, string? storageDirectory) : base(mainwin)
    {
        Store = new TodoStore(storageDirectory);
    }

    public override string PluginName => "ChatVPetTodoRecordpad";
    public string PluginId => "todo";
    public string DisplayName => "TODO";
    public string[] Prefixes => ["TODO:", "TODO：", "/todo", "待办:", "待办："];
    public bool AllowNaturalRecall => true;

    internal bool IsBoardVisible => boardWindow?.IsVisible == true;

    public override void LoadPlugin()
    {
        var rootMenu = new MenuItem { Header = "TODO 记录板".Translate() };
        var openManagerItem = new MenuItem { Header = "打开管理窗口".Translate() };
        openManagerItem.Click += (_, _) => ShowManager();
        var toggleBoardItem = new MenuItem { Header = "显示 / 隐藏悬浮看板".Translate() };
        toggleBoardItem.Click += (_, _) => ToggleBoard();
        rootMenu.Items.Add(openManagerItem);
        rootMenu.Items.Add(toggleBoardItem);
        MW.Main.ToolBar.MenuMODConfig.Items.Add(rootMenu);
    }

    public override void GameLoaded()
    {
        if (Store.GetUiState().Visible)
            ShowBoard();
    }

    public override void Setting() => ShowManager();

    public override void EndGame()
    {
        if (managerWindow != null)
        {
            managerWindow.AllowClose = true;
            managerWindow.Close();
            managerWindow = null;
        }
        if (boardWindow != null)
        {
            boardWindow.AllowClose = true;
            boardWindow.Close();
            boardWindow = null;
        }
    }

    internal void ShowManager(string? focusItemId = null)
    {
        MW.Dispatcher.InvokeAsync(() =>
        {
            if (managerWindow == null)
            {
                managerWindow = new TodoManagerWindow(this, Store);
                managerWindow.Closed += (_, _) => managerWindow = null;
            }
            if (managerWindow.WindowState == WindowState.Minimized)
                managerWindow.WindowState = WindowState.Normal;
            managerWindow.Show();
            managerWindow.Activate();
            if (!string.IsNullOrWhiteSpace(focusItemId))
                managerWindow.FocusItem(focusItemId);
        });
    }

    internal void ToggleBoard()
    {
        MW.Dispatcher.InvokeAsync(() =>
        {
            if (boardWindow?.IsVisible == true)
            {
                boardWindow.Hide();
                Store.UpdateUiState(ui => ui.Visible = false);
                BoardVisibilityChanged?.Invoke(false);
            }
            else
            {
                ShowBoardCore();
                Store.UpdateUiState(ui => ui.Visible = true);
            }
        });
    }

    internal void NotifyBoardHidden() => BoardVisibilityChanged?.Invoke(false);

    private void ShowBoard() => MW.Dispatcher.InvokeAsync(ShowBoardCore);

    private void ShowBoardCore()
    {
        if (boardWindow == null)
        {
            boardWindow = new TodoBoardWindow(MW, this, Store);
            boardWindow.Closed += (_, _) =>
            {
                if (boardWindow?.AllowClose == true)
                    boardWindow = null;
            };
        }
        boardWindow.Show();
        boardWindow.SyncPosition();
        BoardVisibilityChanged?.Invoke(true);
    }

    public ChatPluginManifest BuildManifest(string language)
    {
        string lang = ChatProtocol.NormalizeLanguage(language);
        string Pick(string hans, string hant, string en) => lang switch
        {
            ChatProtocol.TraditionalChinese => hant,
            ChatProtocol.English => en,
            _ => hans
        };
        string[] OtherEmbeddings(string hans, string hant, string en) => lang switch
        {
            ChatProtocol.TraditionalChinese => [hans, en],
            ChatProtocol.English => [hans, hant],
            _ => [hant, en]
        };

        var categories = Store.GetCategories();
        string categoryList = FormatCategoriesForPrompt(categories, 120);
        string catHintHans = categories.Count > 0
            ? $"当前已有分类：{categoryList}。优先归入最合适的已有分类，确实都不匹配时再新建一个简短分类名，勿造近义重复分类。"
            : "当前暂无已有分类，请按内容新建一个简短贴切的分类名。";
        string catHintHant = categories.Count > 0
            ? $"目前已有分類：{categoryList}。優先歸入最合適的已有分類，確實都不匹配時再新建一個簡短分類名，勿造近義重複分類。"
            : "目前尚無已有分類，請依內容新建一個簡短貼切的分類名。";
        string catHintEn = categories.Count > 0
            ? $"Existing categories: {categoryList}. Prefer the best-fitting existing category; only create a concise new category when none fit."
            : "No categories exist yet; create a concise fitting category name.";

        const string listHans = "查询 TODO 待办记录板：按状态、分类或关键词查看剩余未完成事项、已完成记录和现有分类列表。";
        const string listHant = "查詢 TODO 待辦記錄板：依狀態、分類或關鍵詞查看剩餘未完成事項、已完成記錄與現有分類清單。";
        const string listEn = "List TODO board items: view remaining open tasks, completed items, categories, or search by keyword.";

        const string addHans = "新增 TODO 待办事项：把用户的需求、BUG 反馈或截图要点整理出简短标题、分类和说明后加入记录板。";
        const string addHant = "新增 TODO 待辦事項：把使用者的需求、BUG 回饋或截圖要點整理出簡短標題、分類與說明後加入記錄板。";
        const string addEn = "Add a TODO item: distill user requests, bug reports, or screenshot details into a concise title, category, and detail note.";

        const string updateHans = "修改或完成 TODO 待办事项：按 id 修改标题、分类、说明、优先级，或标记完成、重新打开、删除条目。";
        const string updateHant = "修改或完成 TODO 待辦事項：依 id 修改標題、分類、說明、優先級，或標記完成、重新開啟、刪除項目。";
        const string updateEn = "Update or complete a TODO item: edit title, category, detail, or priority by id, or mark done, reopen, or delete.";

        string instruction = Pick(
            $"管理轻量 TODO 记录板。收到待办、需求或截图描述时，提炼简短清晰的标题与必要细节后调 todo_add；{catHintHans}不确定是否重复时先调 todo_list。hasAttachedImage=true 且新增待办时默认 attach_image=true 保存原图。问还剩什么没做只调 todo_list 并汇总进 finish。修改、完成或删除前先调 todo_list 拿准 id 再调 todo_update。",
            $"管理輕量 TODO 記錄板。收到待辦、需求或截圖描述時，提煉簡短清晰的標題與必要細節後調 todo_add；{catHintHant}不確定是否重複時先調 todo_list。hasAttachedImage=true 且新增待辦時預設 attach_image=true 儲存原圖。問還剩什麼沒做只調 todo_list 並彙整進 finish。修改、完成或刪除前先調 todo_list 拿準 id 再調 todo_update。",
            $"Manage the TODO board. Distill requests or screenshots into a concise title and detail then call todo_add. {catHintEn} Call todo_list first to check duplicates or open items. Pass attach_image=true by default when hasAttachedImage=true. Resolve exact id via todo_list before todo_update.");

        return new ChatPluginManifest
        {
            PluginId = PluginId,
            DisplayName = DisplayName,
            Instruction = instruction,
            AllowNaturalRecall = AllowNaturalRecall,
            Tools =
            [
                new ChatPluginTool
                {
                    Code = "todo_list",
                    ReadOnly = true,
                    Description = Pick(listHans, listHant, listEn),
                    Keywords =
                    [
                        "todo", "待办", "待辦", "记录板", "記錄板", "任务", "任務", "清单", "清單", "bug", "剩余", "剩餘", "没做", "沒做", "没写", "沒寫",
                        "list", "tasks", "open", "remaining", "backlog", "issues", "bugs"
                    ],
                    EmbeddingTexts = OtherEmbeddings(listHans, listHant, listEn),
                    Args =
                    [
                        new() { Name = "status", Description = Pick("状态筛选：open（未完成，默认）/ done / all", "狀態篩選：open（未完成，預設）/ done / all", "Status filter: open (default), done, or all") },
                        new() { Name = "category", Description = Pick("分类名筛选，省略表示全部分类", "分類名篩選，省略表示全部分類", "Category filter; omit for all categories") },
                        new() { Name = "keyword", Description = Pick("标题或说明关键词筛选，省略表示不限", "標題或說明關鍵詞篩選，省略表示不限", "Keyword filter on title or detail; omit for none") }
                    ]
                },
                new ChatPluginTool
                {
                    Code = "todo_add",
                    Description = Pick(addHans, addHant, addEn),
                    Keywords =
                    [
                        "todo", "待办", "待辦", "记一下", "記一下", "添加", "新增", "bug", "需求", "反馈", "回饋", "任务", "任務", "记录", "記錄",
                        "add", "create", "new", "task", "issue", "bug", "feature", "record"
                    ],
                    EmbeddingTexts = OtherEmbeddings(addHans, addHant, addEn),
                    Args =
                    [
                        new() { Name = "title", IsRequired = true, Description = Pick("简短清晰的任务标题", "簡短清晰的任務標題", "Concise, clear task title") },
                        new() { Name = "category", Description = Pick("分类名：优先从用户已有分类中挑选最合适项；若无合适分类则新建一个简短分类名", "分類名：優先從使用者已有分類中挑選最合適項；若無合適分類則新建一個簡短分類名", "Category name: pick the best-fitting existing user category, or create a concise new one only if none fit") },
                        new() { Name = "detail", Description = Pick("补充说明或复现步骤，无则省略", "補充說明或重現步驟，無則省略", "Optional detail or reproduction notes") },
                        new() { Name = "priority", Description = Pick("优先级：low / normal（默认）/ high", "優先級：low / normal（預設）/ high", "Priority: low, normal (default), or high") },
                        new() { Name = "attach_image", Type = "boolean", Description = Pick("是否将本轮附带图片保存到该条目，有图时默认为 true", "是否將本輪附帶圖片儲存到該項目，有圖時預設為 true", "Whether to save the turn's attached image with this item (default true when image exists)") }
                    ]
                },
                new ChatPluginTool
                {
                    Code = "todo_update",
                    Description = Pick(updateHans, updateHant, updateEn),
                    Keywords =
                    [
                        "todo", "待办", "待辦", "完成", "勾选", "勾選", "修改", "编辑", "編輯", "更新", "删除", "刪除", "重开", "重開", "修好了",
                        "update", "edit", "complete", "done", "finish", "reopen", "delete", "remove", "fix"
                    ],
                    EmbeddingTexts = OtherEmbeddings(updateHans, updateHant, updateEn),
                    Args =
                    [
                        new() { Name = "id", IsRequired = true, Description = Pick("要操作的条目 id（如 t1）", "要操作的項目 id（如 t1）", "Exact item id (e.g. t1)") },
                        new() { Name = "action", Description = Pick("操作类型：edit（修改，默认）/ complete（完成）/ reopen（重开）/ delete（删除）", "操作類型：edit（修改，預設）/ complete（完成）/ reopen（重開）/ delete（刪除）", "Action: edit (default), complete, reopen, or delete") },
                        new() { Name = "title", Description = Pick("新标题（仅修改时传）", "新標題（僅修改時傳）", "New title when editing") },
                        new() { Name = "category", Description = Pick("新分类（仅修改时传，优先复用已有分类）", "新分類（僅修改時傳，優先複用已有分類）", "New category when editing (prefer existing categories)") },
                        new() { Name = "detail", Description = Pick("新说明（仅修改时传）", "新說明（僅修改時傳）", "New detail when editing") },
                        new() { Name = "priority", Description = Pick("新优先级：low / normal / high", "新優先級：low / normal / high", "New priority: low, normal, or high") }
                    ]
                }
            ]
        };
    }

    public HostReceipt ExecuteTool(string toolCode, Dictionary<string, string> args, ChatPluginTurnContext context)
    {
        return toolCode switch
        {
            "todo_list" => ExecuteList(args),
            "todo_add" => ExecuteAdd(args, context),
            "todo_update" => ExecuteUpdate(args),
            _ => new HostReceipt { Status = "skipped", Facts = $"未知 TODO 工具: {toolCode}" }
        };
    }

    private HostReceipt ExecuteList(Dictionary<string, string> args)
    {
        string status = args.GetValueOrDefault("status", "open");
        string category = args.GetValueOrDefault("category", "");
        string keyword = args.GetValueOrDefault("keyword", "");
        var (categories, items) = Store.Snapshot(status, category, keyword);
        string catLine = categories.Count > 0
            ? $"现有分类: {string.Join(", ", categories)}"
            : "现有分类: (暂无，可按内容新建合适分类)";
        if (items.Count == 0)
            return new HostReceipt { Status = "observed", Facts = catLine + "；当前条件下没有 TODO 条目。" };

        string lines = string.Join("\n", items.Select(x =>
        {
            string state = x.Done ? "已完成" : "未完成";
            string pri = x.Priority == "normal" ? "" : $", 优先级:{x.Priority}";
            string img = string.IsNullOrEmpty(x.ImageFile) ? "" : ", [有图]";
            string detail = string.IsNullOrEmpty(x.Detail) ? "" : $" | {x.Detail}";
            return $"- [{x.Id}] ({x.Category}{pri}, {state}{img}) {x.Title}{detail}";
        }));
        return new HostReceipt { Status = "observed", Facts = $"{catLine}\n共 {items.Count} 条:\n{lines}" };
    }

    private HostReceipt ExecuteAdd(Dictionary<string, string> args, ChatPluginTurnContext context)
    {
        string title = args.GetValueOrDefault("title", "").Trim();
        if (title.Length == 0)
            return new HostReceipt { Status = "skipped", Facts = "缺少待办标题 title，未创建。" };

        string category = args.GetValueOrDefault("category", TodoStore.Uncategorized);
        string detail = args.GetValueOrDefault("detail", "");
        string priority = args.GetValueOrDefault("priority", "normal");
        bool attachImage = context.AttachedImage != null && context.AttachedImage.Length > 0
            && !string.Equals(args.GetValueOrDefault("attach_image", "true"), "false", StringComparison.OrdinalIgnoreCase);

        var added = Store.Add(title, category, detail, priority, attachImage ? context.AttachedImage : null);
        string imgNote = string.IsNullOrEmpty(added.ImageFile) ? "" : "（已附带保存原图）";
        return new HostReceipt
        {
            Status = "applied",
            Facts = $"已新增 TODO [{added.Id}] 分类:{added.Category}, 优先级:{added.Priority}, 标题:{added.Title}{imgNote}"
        };
    }

    private HostReceipt ExecuteUpdate(Dictionary<string, string> args)
    {
        string id = args.GetValueOrDefault("id", "").Trim();
        if (id.Length == 0)
            return new HostReceipt { Status = "skipped", Facts = "缺少条目 id，未执行。" };

        string action = args.GetValueOrDefault("action", "edit").Trim().ToLowerInvariant();
        args.TryGetValue("title", out string? title);
        args.TryGetValue("category", out string? category);
        args.TryGetValue("detail", out string? detail);
        args.TryGetValue("priority", out string? priority);

        var updated = Store.Update(id, action, title, category, detail, priority);
        if (updated == null)
            return new HostReceipt { Status = "skipped", Facts = $"未找到编号为 {id} 的 TODO 条目。" };

        string verb = action switch
        {
            "delete" => "已删除",
            "complete" => "已完成",
            "reopen" => "已重新打开",
            _ => "已更新"
        };
        return new HostReceipt { Status = "applied", Facts = $"{verb} TODO [{updated.Id}] ({updated.Category}) {updated.Title}" };
    }

    private static string FormatCategoriesForPrompt(List<string> categories, int maxLength)
    {
        if (categories.Count == 0) return "";
        var parts = new List<string>();
        int length = 0;
        for (int i = 0; i < categories.Count; i++)
        {
            string cat = categories[i];
            int extra = (parts.Count > 0 ? 1 : 0) + cat.Length;
            if (parts.Count > 0 && length + extra > maxLength)
            {
                parts.Add($"…(+{categories.Count - i})");
                break;
            }
            parts.Add(cat);
            length += extra;
        }
        return string.Join("、", parts);
    }
}
