using ChatVPet.ChatProcess;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

int checks = 0;
void Check(bool value, string name)
{
    if (!value) throw new InvalidOperationException(name);
    checks++;
    Console.WriteLine("PASS: " + name);
}
var promptDirectory = Path.Combine(AppContext.BaseDirectory, "Prompts");
var protocolBlocks = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(Path.Combine(promptDirectory, "protocol.md")), @"```text\s*\n(.*?)```", System.Text.RegularExpressions.RegexOptions.Singleline);
for (int index = 0; index < 2; index++)
{
    bool specialized = index == 1;
    string template = File.ReadAllText(Path.Combine(promptDirectory, specialized ? "system-chatvpet-template.txt" : "system-process-template.txt")).Replace("\r\n", "\n").Trim();
    Check(protocolBlocks[index].Groups[1].Value.Replace("\r\n", "\n").Trim() == template, $"Protocol document matches {(specialized ? "ChatVPet" : "full")} template");
    Check(ChatProtocol.RenderSystem("咪露", "小林", specialized).Replace("\r\n", "\n").Trim() == template.Replace("{name}", "咪露").Replace("{hostname}", "小林"), $"Embedded template renders configured identity ({specialized})");
}
Check(ChatProtocol.RenderSystem() != ChatProtocol.RenderSystem(useChatVPetPrompt: true), "ChatVPet selection uses its own template");
Check(ChatProtocol.RenderSystem(useChatVPetPrompt: true).StartsWith("你叫萝莉斯,") && ChatProtocol.RenderSystem(useChatVPetPrompt: true).Contains("称呼主人为“主人”"), "ChatVPet template renders default identity");
Check(ChatProtocol.DefaultLolisKnowledgeLine("zh-Hans").Contains("L形发卡") && ChatProtocol.DefaultLolisKnowledgeLine("en").Contains("L-shaped hairclip")
    && ChatProtocol.DefaultLolisKnowledgeLine("zh-Hans", "小雪").StartsWith("我叫小雪，")
    && ChatProtocol.DefaultLolisKnowledgeLine("en", "Mimi").StartsWith("I am Mimi,"), "Default Lolis knowledge profile provides localized appearance with pet name replacement");
Check(ChatProtocol.ObservationSystemPrompt("zh-Hans", ChatProtocol.DefaultLolisKnowledgeLine("zh-Hans")).Contains("参考设定") && !ChatProtocol.ObservationSystemPrompt("zh-Hans").Contains("参考设定"), "ObservationSystemPrompt attaches custom profile only when provided");
{
    foreach (var (lang, qWeather, qFile, qReminder) in new[]
    {
        ("zh-Hans", "联网查一下今天天气", "把笔记写入文件", "十分钟后定时提醒我喝水"),
        ("zh-Hant", "幫我聯網搜尋今天天氣", "把筆記寫入檔案", "十分鐘後設定鬧鐘提醒我喝水"),
        ("en", "search the web for today's weather", "write my notes into a text file", "set a reminder alarm in 10 minutes")
    })
    {
        var toolProc = new VPetChatProcess();
        toolProc.SetLanguage(lang);
        toolProc.RegisterGameTools();
        toolProc.RegisterReminderTool();
        Check(toolProc.Tools.All(t => t.EmbeddingTexts.Count() >= 3), $"All tools include trilingual retrieval texts ({lang})");
        Check(toolProc.Retrieval.Select(qWeather, toolProc.Tools, 3).Any(t => t.Code == "web_search"), $"web_search retrieved for {lang}");
        Check(toolProc.Retrieval.Select(qFile, toolProc.Tools, 3).Any(t => t.Code == "write_file"), $"write_file retrieved for {lang}");
        Check(toolProc.Retrieval.Select(qReminder, toolProc.Tools, 3).Any(t => t.Code == "set_reminder"), $"set_reminder retrieved for {lang}");
    }
}
{
    var obsKbProcess = new VPetChatProcess
    {
        Localization = new ILocalization.LChineseSimple(),
        SystemDescription = "fixed",
        MemoryLimit = 0,
        MaxKnowledgeCount = 2,
        MaxHistoryBeforeCompress = 0,
        AIAPIAskFunction = (_, _, _) => new() { Reply = "[expression:cheerful]\n这是我呀！" }
    };
    obsKbProcess.AddKnowledgeDataBase(ChatProtocol.DefaultLolisKnowledgeLine("zh-Hans"));
    obsKbProcess.Ask("看看这是谁?", "图中是一个白发呆毛、金色眼睛、左耳戴着L形发卡、穿红短裙的女孩。", _ => { }, new());
    Check(obsKbProcess.Dialogues.Single().Turn!.Reference.Contains("L形发卡"), "Knowledge retrieval matches visual observation details");
}
Check(ChatProtocol.NormalizeLanguage(null) == "zh-Hans" && ChatProtocol.NormalizeLanguage("") == "zh-Hans"
    && ChatProtocol.NormalizeLanguage("zh-TW") == "zh-Hant" && ChatProtocol.NormalizeLanguage("zh-Hant") == "zh-Hant"
    && ChatProtocol.NormalizeLanguage("en-US") == "en" && ChatProtocol.NormalizeLanguage("ja") == "en", "Language normalization covers empty/zh-Hans/zh-Hant/en/other");
Check(ChatProtocol.RenderSystem(language: "zh-Hant").StartsWith("你叫蘿莉斯，") && ChatProtocol.RenderSystem(language: "zh-Hant").Contains("[回執:…]"), "Traditional Chinese system template renders default identity and Hant prefixes");
Check(ChatProtocol.RenderSystem(language: "en").StartsWith("Your name is Lolis,") && ChatProtocol.RenderSystem(language: "en").Contains("[Receipt:...]"), "English system template renders default identity and English prefixes");
Check(ChatProtocol.UserMessage("hi", state: ChatProtocol.FormatState(new DateTime(2026, 11, 27, 21, 30, 0), true, "Happy", 600, "en"), receipt: "ok", summary: "prev", language: "en")
    is string enMsg && enMsg.Contains("State:Happy, Affinity:Close") && enMsg.Contains("[Reference:Earlier conversation summary") && enMsg.Contains("[Receipt:ok]"), "English UserMessage and FormatState use English labels");
Check(ChatProtocol.UserMessage("你好", state: ChatProtocol.FormatState(new DateTime(2026, 11, 27, 21, 30, 0), true, "Happy", 600, "zh-Hant"), receipt: "好", summary: "前情", language: "zh-Hant")
    is string hantMsg && hantMsg.Contains("狀態:開心, 好感:親近") && hantMsg.Contains("[參考:較早對話提要") && hantMsg.Contains("[回執:好]"), "Traditional Chinese UserMessage and FormatState use Hant labels");
Check(ChatProtocol.FormatState(new DateTime(2026, 11, 28, 23, 30, 0), true, "Happy", 30000, "zh-Hans", "洛里斯杨远").EndsWith(", 主人名字:洛里斯杨远")
    && !ChatProtocol.FormatState(new DateTime(2026, 11, 28, 23, 30, 0), true, "Happy", 30000, "zh-Hans", "主人").Contains("主人名字:")
    && ChatProtocol.AppendHostNameToState("2026-11-28 周六 23:30, 主人名字:洛里斯杨远", "洛里斯杨远", "zh-Hans") == "2026-11-28 周六 23:30, 主人名字:洛里斯杨远"
    && ChatProtocol.FormatState(new DateTime(2026, 11, 28, 23, 30, 0), false, null, 0, "en", "Alex").EndsWith(", Owner:Alex"),
    "FormatState and AppendHostNameToState attach custom host name without duplicating or adding defaults");

VPetChatProcess NewProcess() => new()
{
    Localization = new ILocalization.LEnglish(), SystemDescription = "fixed instructions",
    MaxHistoryCount = 1, MaxHistoryBeforeCompress = 3, DiaryKeepRecentCount = 1,
    MemoryLimit = 0, MaxKnowledgeCount = 0,
    AIAPIAskFunction = (_, _, _) => new() { Reply = "[expression:gentle]\nanswer" }
};
VPetChatProcess.AIAPIAskResult Summary(string text) => new()
{ Reply = JsonConvert.SerializeObject(new { summary = text, diary = "this batch diary" }) };
void Ask(VPetChatProcess process, string message) => process.Ask(message, _ => { }, new());
Dialogue Entry(VPetChatProcess process, string question) => new(question, "answer");

foreach (var (language, label) in new[] { ("zh-Hans", "近期互动"), ("zh-Hant", "近期互動"), ("en", "Recent events") })
{
    var process = NewProcess();
    process.Language = language;
    process.Ask("hello", "", _ => { }, new(), hostEvents: "fed [pudding]\n twice");
    var dialogue = process.Dialogues.Single();
    string expected = $"[{label}:fed (pudding)  twice]\nhello";
    Check(dialogue.Turn!.InitialInput == expected && dialogue.ToMessages(compactHistory: true).First().Content == expected,
        $"Initial input and compact history escape recent events in {language}");
}

foreach (var source in new[] { "reminder", "click", "proactive" })
{
    var process = NewProcess();
    process.MaxHistoryBeforeCompress = 0;
    process.MaxHistoryCount = 0;
    process.MemoryLimit = 1;
    process.Ask("hello", "", _ => { }, new(), hostEvents: "fed pudding");
    process.AIAPIEmbeddingFunction = inputs => inputs.Select(_ => new float[] { 1, 0 }).ToArray();
    process.AIAPIRerankFunction = (_, docs) => docs.Select(doc => doc.Contains("近期互动: fed pudding") ? 1f : 0f).ToArray();
    int replies = 0, screenshots = 0, ends = 0;
    process.AIAPIAskFunction = (_, _, _) => { replies++; return new() { Reply = "[expression:gentle][screenshot]\nhello" }; };
    process.ScreenshotFunction = _ => { screenshots++; return new() { Status = "observed" }; };
    process.Ask("pudding", "", response => { if (response.IsEnd) ends++; }, new(), source: source);
    var turn = process.Dialogues[^1].Turn!;
    Check(turn.History.Count == 0 && turn.Reference.Contains("近期互动: fed pudding"),
        $"{source} retrieves earlier host events before the initial reply");
    Check(turn.Source == source && turn.InitialPresented && turn.OperationsFinished && ends == 1
        && replies == 1 && screenshots == 0 && turn.Receipts.Count == 0, $"{source} finishes after presenting one reply");
}

var reminderCatalog = NewProcess();
reminderCatalog.RegisterGameTools();
Check(reminderCatalog.Tools.All(tool => tool.Code != "set_reminder"), "Reminders require explicit registration");
reminderCatalog.RegisterReminderTool();
reminderCatalog.RegisterReminderTool();
var reminder = reminderCatalog.Tools.Single(tool => tool.Code == "set_reminder");
Check(reminder.Args.Select(arg => (arg.Name, arg.Type, arg.IsRequired)).ToHashSet().SetEquals(
    [("content", "string", true), ("delay_seconds", "integer", false), ("due_time", "string", false)]),
    "Repeated registration provides one reminder with required content and two time options");

var p = NewProcess();
var requests = new List<(string System, List<ChatMessage> History, string Input)>();
var summaryInputs = new List<string>();
p.SummaryAPIAskFunction = (_, messages, _) => { summaryInputs.Add(messages[^1].Content); return Summary("recap " + summaryInputs.Count); };
p.AIAPIAskFunction = (system, messages, _) =>
{
    requests.Add((system, messages.SkipLast(1).ToList(), messages[^1].Content));
    return new() { Reply = "[expression:gentle]\nanswer" };
};
for (int i = 1; i <= 4; i++) { p.HostState = "changing state " + i; Ask(p, "question " + i); }
Check(requests[3].History.Count == 6, "History grows beyond the old one-turn sliding limit");
Check(requests[2].History.SequenceEqual(requests[3].History.Take(4)), "Old history messages remain byte-for-byte stable");
Check(requests.All(x => x.System == "fixed instructions"), "Dynamic state never changes fixed instructions");
Check(requests[3].History[0].Content == requests[0].Input, "History preserves the original state snapshot");
Ask(p, "question 5");
Check(p.Summaries.Count == 1 && p.DiaryEntries.Count == 1, "One compression publishes both recap and diary");
Check(requests[4].History.Count == 2 && requests[4].History[0].Content == requests[3].Input, "Raw tail starts exactly after the summary boundary");
Check(requests[4].Input.Contains("[参考:较早对话提要") && requests[4].Input.Contains("recap 1]") && !JsonConvert.SerializeObject(requests[4].History).Contains("recap 1"), "Summary is injected once in the current reference, never as historical dialogue");
Check(p.Dialogues.Count == 5 && p.Dialogues.Take(3).All(x => !x.IsActive), "Compression keeps source records for recall");
Ask(p, "question 6");
Check(summaryInputs.Count == 1 && requests[4].History.SequenceEqual(requests[5].History.Take(2)), "Between compressions raw history stays stable while current reference carries the summary");
Ask(p, "question 7"); Ask(p, "question 8");
Check(summaryInputs.Count == 2 && JObject.Parse(summaryInputs[1])["previousSummary"]!.Value<string>() == "recap 1", "Next compression receives the previous cumulative recap");
Check(JObject.Parse(summaryInputs[1])["dialogues"]!.Count() == 3 && !summaryInputs[1].Contains("question 1"), "Each compression only summarizes the new consecutive batch");
const string seventhHistoryInput = "[changing state 4]\nquestion 7";
Check(requests[^1].History[0].Content == seventhHistoryInput, "Second compression starts history at question 7 without replaying its old summary");

// Persist exactly the fields stored by the plugin, then reconstruct the process.
string saved = JsonConvert.SerializeObject(new { dialogues = p.Dialogues, diaries = p.DiaryEntries, summaries = p.Summaries });
var data = JObject.Parse(saved);
var restored = NewProcess();
restored.Dialogues = data["dialogues"]!.ToObject<List<Dialogue>>()!;
restored.DiaryEntries = data["diaries"]!.ToObject<List<DiaryEntry>>()!;
restored.Summaries = data["summaries"]!.ToObject<List<ConversationSummary>>()!;
Ask(restored, "after restart");
Check(restored.Dialogues[^1].Turn!.Summary == "recap 2" && restored.Dialogues[^1].Turn!.History[0].Content == seventhHistoryInput, "Restart preserves both the recap and its exact history boundary");
Check(restored.Dialogues[0].DialogueId == p.Dialogues[0].DialogueId, "Source identifiers survive serialization");
var otherSave = NewProcess();
Ask(otherSave, "other save");
Check(otherSave.Dialogues[^1].Turn!.Summary == "" && otherSave.Dialogues[^1].Turn!.History.Count == 0, "A different save receives neither recap nor history from the first save");
restored.DeleteMemory(restored.Dialogues[0]);
Check(restored.ReadSummary() == "" && restored.DiaryEntries.Count == 1, "Deleting a covered source invalidates the cumulative recap and its own diary");
Ask(restored, "after deletion");
Check(restored.Dialogues[^1].Turn!.History[0].Content == requests[1].Input, "After invalidation surviving source history is available for rebuilding");

p = NewProcess();
p.Dialogues = JsonConvert.DeserializeObject<List<Dialogue>>("[{\"Question\":\"old archived\",\"Answer\":\"old answer\",\"IsActive\":false},{\"Question\":\"recent\",\"Answer\":\"answer\"}]")!;
Ask(p, "legacy save");
Check(p.Dialogues[^1].Turn!.History[0].Content == "old archived", "Old diary-only archives are not lost when no cumulative recap exists");
p.MaxHistoryBeforeCompress = 0;
Ask(p, "disabled");
Check(p.Dialogues[^1].Turn!.History.Count == 2, "Explicitly disabling compression restores the configured recent-turn limit");

p = NewProcess();
p.Dialogues.AddRange(Enumerable.Range(1, 4).Select(i => Entry(p, "source " + i)));
foreach (string invalid in new[] { "not json", "{}", "{\"summary\":12,\"diary\":\"x\"}", "{\"summary\":\"\",\"diary\":\"x\"}", JsonConvert.SerializeObject(new { summary = new string('x', 2401), diary = "x" }) })
{
    p.SummaryAPIAskFunction = (_, _, _) => new() { Reply = invalid };
    p.CompressHistory();
    Check(p.Summaries.Count == 0 && p.DiaryEntries.Count == 0 && p.Dialogues.All(x => x.IsActive) && p.LastSummaryError.Length > 0, "Invalid summary preserves all source history: " + invalid[..Math.Min(20, invalid.Length)]);
}
p.SummaryAPIAskFunction = (_, _, _) => throw new IOException("offline");
Ask(p, "continue after failed summary");
Check(p.Dialogues[^1].Turn!.History.Count == 8, "Summary service failure permits chatting with intact history below the hard limit");
p.RequestCharacterLimit = 20;
int chatCalls = 0;
p.AIAPIAskFunction = (_, _, _) => { chatCalls++; return new() { Reply = "[expression:gentle]\nanswer" }; };
bool rejected = false;
try { Ask(p, "too much history"); } catch (InvalidOperationException) { rejected = true; }
Check(rejected && chatCalls == 0 && p.Dialogues.Count == 5, "Hard limit stops an oversized request without truncating history or adding a turn");

p = NewProcess();
p.MaxHistoryBeforeCompress = 100;
p.HistoryCharacterBudget = 200;
p.DiaryKeepRecentCount = 10;
p.Dialogues.AddRange(Enumerable.Range(0, 5).Select(i => Entry(p, i + new string('x', 90))));
p.SummaryAPIAskFunction = (_, _, _) => Summary("short recap");
p.CompressHistory();
Check(p.Summaries.Count == 1 && p.Summaries[0].ThroughDialogueId == p.Dialogues[3].DialogueId, "Character trigger frees space even before the turn-count trigger and retains the newest full turn");

p = NewProcess();
p.RequestCharacterLimit = 2200;
p.Dialogues.AddRange(Enumerable.Range(0, 20).Select(i => Entry(p, i + new string('x', 250))));
var batches = new List<JObject>();
p.SummaryAPIAskFunction = (system, messages, _) =>
{
    string input = messages[^1].Content;
    Check(system.Length + input.Length <= p.RequestCharacterLimit, "Imported history compression respects its request budget");
    batches.Add(JObject.Parse(input));
    return Summary("imported recap");
};
p.CompressHistory();
Check(batches.Count > 1 && batches.SelectMany(x => x["dialogues"]!).Select(x => x["Question"]!.Value<string>())
    .SequenceEqual(p.Dialogues.Take(p.Dialogues.FindIndex(x => x.DialogueId == p.Summaries[0].ThroughDialogueId) + 1).Select(x => x.Question)),
    "Large old saves are processed in bounded consecutive batches without user retries");

p = NewProcess();
p.Dialogues.AddRange(Enumerable.Range(0, 4).Select(i => Entry(p, "cache source " + i)));
p.AIAPIEmbeddingFunction = inputs => inputs.Select(_ => new float[] { 1, 0 }).ToArray();
p.Retrieval.Select("cache", p.Dialogues, 2);
long embeddingsBefore = p.Retrieval.EmbeddingRequests;
p.SummaryAPIAskFunction = (_, _, _) => Summary("cached sources recap");
p.CompressHistory();
p.Retrieval.Select("cache", p.Dialogues, 2);
Check(p.Retrieval.EmbeddingRequests == embeddingsBefore, "Publishing a recap preserves existing source vector and query caches");

p = NewProcess();
p.Dialogues.AddRange(Enumerable.Range(0, 4).Select(i => Entry(p, "pending " + i)));
p.Dialogues[1].Turn = new() { OperationsFinished = true, Receipts = [new() { Tool = "buy", Status = "unknown" }] };
string pendingInput = "";
p.SummaryAPIAskFunction = (_, messages, _) => { pendingInput = messages[^1].Content; return Summary("safe prefix"); };
p.CompressHistory();
Check(JObject.Parse(pendingInput)["dialogues"]!.Count() == 1 && p.Summaries[0].ThroughDialogueId == p.Dialogues[0].DialogueId, "An unresolved action prevents compression from jumping across its turn");

p = NewProcess();
p.Dialogues.AddRange(Enumerable.Range(0, 4).Select(i => new Dialogue("concurrent " + i, "[expression:gentle]\nanswer")
{
    Turn = new()
    {
        Sequence = i + 1,
        Original = "concurrent " + i,
        InitialInput = "concurrent " + i,
        Initial = new() { Raw = "[expression:gentle]\nanswer", Body = "answer", Expression = "gentle", Tags = ["expression"] },
        OperationsFinished = true
    }
}));
using (var started = new ManualResetEventSlim())
using (var release = new ManualResetEventSlim())
{
    int summaries = 0;
    p.SummaryAPIAskFunction = (_, _, _) => { summaries++; started.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); return Summary("background recap"); };
    var work = Task.Run(p.CompressHistory);
    try
    {
        Check(started.Wait(TimeSpan.FromSeconds(5)), "Background compression starts");
        var next = Task.Run(() => Ask(p, "appended during compression"));
        Check(next.Wait(TimeSpan.FromSeconds(3)) && summaries == 1, "Background compression neither blocks the next turn nor duplicates the summary call");
    }
    finally { release.Set(); work.GetAwaiter().GetResult(); }
    Ask(p, "after publish");
    Check(p.Dialogues[^1].Turn!.History.Where(x => x.Role == "user").Select(x => x.Content).SequenceEqual(new[] { "concurrent 3", "appended during compression" }), "Publishing a background recap preserves turns appended during generation");
}

// Legacy pre-protocol dialogues (Turn == null) are compressed into diary + summary before first V2 chat.
p = NewProcess();
p.MaxHistoryBeforeCompress = 24;
p.DiaryKeepRecentCount = 10;
for (int i = 0; i < 5; i++) p.Dialogues.Add(new Dialogue("legacy q" + i, "legacy plain answer " + i));
int legacySummaryCalls = 0;
p.SummaryAPIAskFunction = (_, _, _) => { legacySummaryCalls++; return Summary("legacy recap"); };
Ask(p, "first v2 chat");
Check(legacySummaryCalls == 1 && p.Summaries.Single().ThroughDialogueId == p.Dialogues[4].DialogueId
    && p.DiaryEntries.Count == 1 && p.Dialogues[^1].Turn!.Summary == "legacy recap"
    && p.Dialogues[^1].Turn!.History.Count == 0,
    "First V2 chat compresses all legacy headerless dialogues into diary and summary without polluting history");
Ask(p, "second v2 chat");
Check(legacySummaryCalls == 1 && p.Dialogues[^1].Turn!.History.Count == 2,
    "Subsequent V2 chats do not re-trigger legacy compression once legacy tail is cleared");

// Partially compressed legacy save with leftover legacy tail before V2 turns also clears only the legacy prefix.
p = NewProcess();
p.MaxHistoryBeforeCompress = 24;
p.DiaryKeepRecentCount = 10;
for (int i = 0; i < 4; i++) p.Dialogues.Add(new Dialogue("old " + i, "plain " + i));
p.Summaries.Add(new() { ThroughDialogueId = p.Dialogues[1].DialogueId, Text = "earlier legacy recap" });
p.Dialogues.Add(new Dialogue("v2 kept", "[expression:gentle]\nv2 reply")
{
    Turn = new()
    {
        Sequence = 1,
        Original = "v2 kept",
        InitialInput = "v2 kept",
        Initial = new() { Raw = "[expression:gentle]\nv2 reply", Body = "v2 reply", Expression = "gentle", Tags = ["expression"] },
        OperationsFinished = true
    }
});
int tailSummaryCalls = 0;
p.SummaryAPIAskFunction = (_, _, _) => { tailSummaryCalls++; return Summary("merged legacy recap"); };
Ask(p, "next after mixed tail");
Check(tailSummaryCalls == 1 && p.Summaries.Single().ThroughDialogueId == p.Dialogues[3].DialogueId
    && p.Dialogues[^1].Turn!.Summary == "merged legacy recap"
    && p.Dialogues[^1].Turn!.History.Select(m => m.Content).SequenceEqual(["v2 kept", "[expression:gentle]\nv2 reply"]),
    "Leftover legacy prefix before V2 turns is compressed into summary while preserving V2 history");

foreach (string mutation in new[] { "delete", "edit", "switch" })
{
    p = NewProcess();
    p.Dialogues.AddRange(Enumerable.Range(0, 4).Select(i => Entry(p, "race " + i)));
    using var started = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
    p.SummaryAPIAskFunction = (_, _, _) => { started.Set(); if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException(); return Summary("stale"); };
    var work = Task.Run(p.CompressHistory);
    try
    {
        Check(started.Wait(TimeSpan.FromSeconds(5)), "Concurrent mutation test starts: " + mutation);
        if (mutation == "delete") p.DeleteMemory(p.Dialogues[0]);
        if (mutation == "edit") p.Dialogues[0].Answer = "corrected";
        if (mutation == "switch") p = NewProcess();
    }
    finally { release.Set(); work.GetAwaiter().GetResult(); }
    Check(p.Summaries.Count == 0 && p.DiaryEntries.Count == 0, "Changed source/scope rejects stale compression: " + mutation);
}

Check(ChatProtocol.UserMessage("薄荷现在叫什么？", summary: "薄荷旧名小青").Contains("若有主人更正则以后续更正为准"), "Current reference identifies the recap as older than subsequent corrections");

Check(!ChatProtocol.TryParse("[expression:gentle]\nFirst paragraph\n  [delegate][expression:gentle]  \r\nSecond paragraph", false, out _), "Body header rejection covers later lines and whitespace");
Check(ChatProtocol.TryParse("[expression:gentle]\nYou quoted [回执:买好了] as text.", false, out _), "Inline quoted brackets remain valid");
p = NewProcess();
int purchases = 0, resultAttempts = 0;
var wireRequests = new List<ChatMessage[]>();
p.Dialogues.Add(Entry(p, "earlier turn"));
p.HostState = "state before purchase";
p.Tools.Add(new ToolUse("buy", "buy bread", ["buy", "bread"], [], [])
{ Execute = (_, _) => { purchases++; return new() { Status = "applied", Facts = "bought bread for 8" }; } });
p.ToolAPIAskFunction = (_, _, _) => new() { ToolCalls = [new() { Code = "buy" }, new() { Code = "finish" }] };
p.AIAPIAskFunction = (_, messages, _) =>
{
    string input = messages[^1].Content;
    wireRequests.Add(messages.ToArray());
    if (!messages[^1].FromHost) return new() { Reply = "[delegate][expression:conscientious]\nI will buy bread." };
    resultAttempts++;
    return new() { Reply = resultAttempts <= 2 ? "[expression:gentle]\nBought it.\n[expression:gentle]\nBought it again." : "[expression:gentle]\nBought one bread." };
};
try { Ask(p, "buy bread"); } catch (InvalidDataException) { }
Check(purchases == 1 && resultAttempts == 2, "Invalid later header retries only the reply, never the completed purchase");
var purchaseId = p.Dialogues[^1].Turn!.TurnId;
Check(wireRequests[0].Select(m => m.Role).SequenceEqual(["user", "assistant", "user"])
    && wireRequests[1].Take(3).SequenceEqual(wireRequests[0])
    && wireRequests[1][3] == new ChatMessage("assistant", p.Dialogues[^1].Turn!.Initial.Raw)
    && wireRequests[1][4].FromHost && wireRequests[1][4].Content.StartsWith("[state before purchase]")
    && wireRequests[1][4].Content.Contains("[初答:I will buy bread.][回执:")
    && wireRequests[1][4].Content.EndsWith("\nbuy bread"), "Continuation includes exact H/U0/A0 followed by one host user");
Check(wireRequests[1].SequenceEqual(wireRequests[2]) && p.Dialogues[^1].ToMessages().Count() == 2,
    "Invalid continuation retries identical messages and contributes no assistant to history");
p.Dialogues = JsonConvert.DeserializeObject<List<Dialogue>>(JsonConvert.SerializeObject(p.Dialogues))!;
p.RetryReply(purchaseId, _ => { });
Check(wireRequests[1].SequenceEqual(wireRequests[3]), "Retry after loading preserves the complete request");
var committedMessages = p.Dialogues[^1].ToMessages(compactHistory: true).ToArray();
p.AIAPIAskFunction = (_, messages, _) => { wireRequests.Add(messages.ToArray()); return new() { Reply = "[expression:gentle]\nOK" }; };
Ask(p, "next question");
Check(wireRequests[^1].Skip(2).SkipLast(1).SequenceEqual(committedMessages)
    && committedMessages.Select(m => m.Role).SequenceEqual(["user", "assistant", "user", "assistant"])
    && committedMessages[2].FromHost && committedMessages[2].Content.Contains("[回执:")
    && committedMessages[^1].Content == "[expression:gentle]\nBought one bread.", "Next request replays the compact host message and accepted replies in order");
Check(purchases == 1 && resultAttempts == 3, "Explicit recovery after malformed continuation reuses the committed receipt");

p = NewProcess();
int captures = 0;
p.ScreenshotFunction = turn => { captures++; return new() { Status = "unknown", Facts = "暂未确认" }; };
p.AIAPIAskFunction = (_, messages, _) => new() { Reply = messages[^1].FromHost
    ? "[expression:gentle]\n" + (messages[^1].Content.Contains("731") ? "731" : "暂未确认")
    : messages[^1].Content.Contains("[观察:") ? "[expression:gentle]\n图片上写着731。" : "[expression:conscientious][screenshot]\n我看看。" };
p.Ask("看附图", "图上写着731", _ => { }, new());
Check(captures == 0 && p.Dialogues[^1].ToMessages().Count() == 2, "Attached observation answers directly without a screenshot");
Check(p.Dialogues[^1].EmbeddingTexts.Contains("图片观察: 图上写着731"), "An attached observation is searchable even without a separate screenshot receipt");
Ask(p, "现在看看");
var shot = p.Dialogues[^1];
var beforeLate = shot.ToMessages().ToArray();
p.AIAPIAskFunction = (_, _, _) => new() { Reply = "[expression:gentle]\n收到。" };
Ask(p, "另一件事");
var intervening = p.Dialogues[^1];
var late = new HostReceipt { TurnId = shot.Turn!.TurnId, StepId = "screenshot", Status = "observed", Facts = "新观察：731" };
Check(captures == 1 && beforeLate.Length == 4 && !beforeLate[0].Content.Contains("暂未确认") && beforeLate[2].FromHost,
    "Active screenshot follows the real initial reply and is captured once");
Check(p.ReceiveReceipt(late, _ => { }) && !p.ReceiveReceipt(late, _ => { }) && captures == 1, "Late receipt is applied once without repeating the screenshot");
var updated = shot.ToMessages().ToArray();
Check(updated.Take(4).SequenceEqual(beforeLate) && updated.Length == 6 && updated[4].FromHost
    && updated[4].Content.Contains("新观察：731") && updated[5].Content.EndsWith("收到。"), "Late update appends a host user and a new assistant after the spoken uncertainty");

p.MaxHistoryBeforeCompress = 2;
p.DiaryKeepRecentCount = 1;
p.SummaryAPIAskFunction = (_, _, _) => Summary("partial");
p.CompressHistory();
Check(p.Summaries.Single().ThroughDialogueId == p.Dialogues[0].DialogueId, "Compression cannot separate a late update from an intervening turn");
Ask(p, "现在继续");
Check(p.Dialogues[^1].Turn!.History.SequenceEqual(beforeLate.Concat(intervening.ToMessages()).Concat(updated.Skip(4))),
    "After another player turn, a late update appears at the chronological end of the raw tail");

p = NewProcess();
p.MaxHistoryBeforeCompress = 99;
p.HistoryCharacterBudget = 99999;
p.RequestCharacterLimit = 3200;
p.SummaryAPIAskFunction = (_, _, _) => Summary("older turns");
for (int i = 0; i < 4; i++) Ask(p, i + new string('x', 490));
var longQuestion = new string('q', 1450);
Ask(p, longQuestion);
Check(p.Summaries.Count == 1 && p.Dialogues[^1].Turn!.InitialInput.EndsWith(longQuestion),
    "A long U0 triggers complete-turn compression below the soft thresholds");

p = NewProcess();
int moodCalls = 0;
p.AIAPIAskFunction = (_, _, _) => { moodCalls++; return new() { Reply = "[mood][expression:gentle]\n谢谢你。" }; };
Ask(p, "给你花");
p.RetryReply(p.Dialogues[^1].Turn!.TurnId, _ => { });
Check(moodCalls == 1 && p.Dialogues[^1].ToMessages().Count() == 2 && !p.Dialogues[^1].Turn!.PendingReply,
    "Silent mood adjustment stays a completed two-message turn on retry");

// Memory evidence keeps player corrections and host outcomes, not a failed lookup answer.
p = NewProcess();
p.MaxHistoryBeforeCompress = 0; p.MaxHistoryCount = 0; p.MemoryLimit = 5;
p.AIAPIEmbeddingFunction = inputs => inputs.Select(_ => new float[] { 1, 0 }).ToArray();
p.AIAPIRerankFunction = (_, docs) => docs.Select(_ => .9f).ToArray();
var failedLookup = new Dialogue("薄荷不叫小青，现在叫云芽。面包买到了吗？", "错误答案标记：没找到，所以没买。")
{
    Turn = new() { OperationsFinished = true, Receipts = [
        new() { StepId = "recall", Tool = "历史补查", Status = "not_found", Facts = "没有找到相关历史或日记。" },
        new() { Tool = "buy_item", Status = "applied", Facts = "已购买1个，实付8，未食用。" }] }
};
p.Dialogues.Add(failedLookup);
string memoryInput = "";
p.AIAPIAskFunction = (_, messages, _) => { memoryInput = messages[^1].Content; return new() { Reply = "[expression:gentle]\n知道了。" }; };
Ask(p, "薄荷和面包");
Check(memoryInput.Contains("薄荷不叫小青，现在叫云芽") && memoryInput.Contains("已购买1个，实付8") && !memoryInput.Contains("错误答案标记"), "Memory keeps player negation/correction and host purchase facts without failed lookup chatter");
Check(failedLookup.Answer.Contains("错误答案标记") && !string.Join("", failedLookup.EmbeddingTexts).Contains("错误答案标记"), "Failed lookup original remains saved but is excluded from retrieval scoring text");
Check(!string.Join("", ((Iw2vSource)failedLookup).KeyWords).Contains("错误答案标记")
    && failedLookup.EmbeddingTexts.Any(x => x.Contains("已购买1个，实付8")), "Keyword fallback excludes failed answers and rankers see the actual purchase receipt");
failedLookup.Turn.Receipts[0].Status = "observed";
Check(failedLookup.MemoryAnswer == failedLookup.Answer, "Successful lookup is not discarded based on negative words");
failedLookup.Turn.Receipts[0].Status = "not_found";
p.MaxHistoryBeforeCompress = 1; p.DiaryKeepRecentCount = 0;
string evidenceInput = "";
p.SummaryAPIAskFunction = (_, messages, _) => { evidenceInput = messages[^1].Content; return Summary("云芽，买了1个面包。"); };
p.CompressHistory();
Check(evidenceInput.Contains("薄荷不叫小青，现在叫云芽") && evidenceInput.Contains("已购买1个，实付8") && !evidenceInput.Contains("错误答案标记"), "Summary receives player and host evidence without failed lookup answer");

p = NewProcess();
p.MaxHistoryBeforeCompress = 0;
p.MaxHistoryCount = 1;
p.MemoryLimit = 5;
const string repeatedQuestion = "之前我给手铃起的名字是什么？";
var emptyLookup = Entry(p, repeatedQuestion);
emptyLookup.Turn = new() { OperationsFinished = true, Receipts = [new() { StepId = "recall", Tool = "历史补查", Status = "not_found" }] };
p.Dialogues.Add(emptyLookup);
foreach (string price in new[] { "实付八元", "实付七元" })
{
    var purchase = Entry(p, repeatedQuestion);
    purchase.Turn = new() { OperationsFinished = true, Receipts = [new() { Tool = "buy_item", Status = "applied", Facts = price }] };
    p.Dialogues.Add(purchase);
}
var noisyTail = Entry(p, "另一件事");
noisyTail.Turn = new() { OperationsFinished = true, Original = noisyTail.Question, InitialInput = "[参考:旧提要和旧回执]\n另一件事",
    Initial = new() { Raw = "[expression:gentle]\n好的。" } };
p.Dialogues.Add(noisyTail);
p.AIAPIEmbeddingFunction = inputs => inputs.Select(_ => new float[] { 1, 0 }).ToArray();
var traces = new List<JObject>();
p.Retrieval.Trace = trace => traces.Add(JObject.FromObject(trace));
p.AIAPIAskFunction = (_, messages, _) => new() { Reply = messages[^1].FromHost
    ? "[expression:gentle]\n查好了。" : "[expression:conscientious][recall]\n我找找。" };
Ask(p, repeatedQuestion);
var lookedUp = p.Dialogues[^1].Turn!;
Check(traces.Count == 2 && traces.All(t => (string?)t["query"] == repeatedQuestion)
    && lookedUp.History[0].Content == noisyTail.Question, "Initial and explicit searches use the player's question and compact history omits the old reference");
Check(traces.All(t => (int?)t["candidateCount"] == 2)
    && lookedUp.Receipts.Single().Facts.Contains("实付八元") && lookedUp.Receipts.Single().Facts.Contains("实付七元"),
    "A repeated unanswered question supplies no new evidence and identical dialogue with distinct receipts retains both purchases");

p = NewProcess(); p.RecallMemoryLimit = 0;
string continuationInput = "";
p.AIAPIAskFunction = (_, messages, _) =>
{
    string input = messages[^1].Content;
    if (!input.Contains("[回执:")) return new() { Reply = "[expression:conscientious][recall]\n我翻翻。" };
    continuationInput = input;
    return new() { Reply = "[expression:gentle]\n这次没有找到新资料。" };
};
p.Dialogues.Add(Entry(p, "known source"));
p.Summaries.Add(new() { ThroughDialogueId = p.Dialogues[0].DialogueId, Text = "手铃叫浅滩" });
Ask(p, "手铃叫什么？");
Check(p.Dialogues[^1].Turn!.Receipts[0].Status == "skipped" && continuationInput.Contains("本轮未启用额外检索") && !continuationInput.Contains("未找到"),
    "Disabled recall reports no search, even when an existing recap answers the question");
Check(!continuationInput.Contains("手铃叫浅滩]") && p.Dialogues[^1].Turn!.InitialInput.Contains("手铃叫浅滩]"), "The original summary stays in U0 without being duplicated into an empty recall receipt");
p.RecallMemoryLimit = 20;
p.Dialogues.Clear();
Ask(p, "有别的记录吗？");
Check(p.Dialogues[^1].Turn!.Receipts[0].Status == "not_found" && continuationInput.Contains("没有检索到额外的相关记录"),
    "An enabled search with no matching memory reports an empty result");

p = NewProcess();
p.AIAPIAskFunction = (_, messages, _) => new() { Reply = messages[^1].FromHost ? "[expression:gentle]\nOK" : "[delegate][expression:gentle]\nChecking." };
p.AIAPIRerankFunction = (_, docs) => docs.Select(_ => 0f).ToArray();
foreach (string code in new[] { "list_items", "read_state", "buy_item" })
    p.Tools.Add(new ToolUse(code, "lookup", ["lookup"], [], []) { ReadOnly = code != "buy_item" });
string[] offered = [];
p.ToolAPIAskFunction = (_, _, tools) =>
{
    offered = tools.Select(x => x.Code).ToArray();
    return new() { ToolCalls = [new() { Code = "finish" }] };
};
Ask(p, "lookup");
Check(offered.ToHashSet().SetEquals(["list_items", "read_state", "buy_item", "finish"]) && offered.Length == 4,
    "A delegated lookup falls back to the top permitted tools and retains catalog and state readers");
p.Tools.Single(x => x.Code == "list_items").Enabled = false;
p.AllowTool = (_, tool) => tool.Code != "read_state";
Ask(p, "lookup");
Check(offered.SequenceEqual(["buy_item", "finish"]), "Disabled or host-denied readers stay out of the fallback operation request");

// Exercise the real HTTP adapter against a local fake, without using credentials or an external model.
foreach (bool reportsCache in new[] { true, false })
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    JObject? payload = null;
    var server = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);
        int length = 0;
        string? line;
        while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Split(':')[1]);
        var buffer = new char[length];
        if (await reader.ReadBlockAsync(buffer, 0, buffer.Length) != length) throw new EndOfStreamException();
        payload = JObject.Parse(new string(buffer));
        string body = JsonConvert.SerializeObject(new
        {
            choices = new[] { new { finish_reason = "stop", message = new { content = "reply" } } },
            usage = new { total_tokens = 120, prompt_tokens = 100, prompt_tokens_details = reportsCache ? new { cached_tokens = 80 } : null }
        });
        var bytes = Encoding.UTF8.GetBytes(body);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
        await stream.WriteAsync(bytes);
    });
    try
    {
        using var api = new ModelApiClient($"http://127.0.0.1:{port}", "test", "local-trace-secret", 5);
        var traceEvents = new List<JObject>();
        api.Trace = trace => traceEvents.Add(JObject.FromObject(trace));
        var result = api.Chat("fixed", [new("user", "question"), new("assistant", "initial"), new("user", "receipt", FromHost: true)], []);
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        Check(result.PromptTokens == 100 && result.CachedTokens == (reportsCache ? 80 : null), "HTTP usage distinguishes missing cache statistics from reported hits: " + reportsCache);
        Check(payload!["messages"]!.All(m => ((JObject)m).Count == 2) && payload["messages"]!.Select(x => x["role"]!.Value<string>()).SequenceEqual(new[] { "system", "user", "assistant", "user" }), "HTTP serializes the ordered continuation with role/content only");
        Check(traceEvents.Count == 2 && !traceEvents[0].Value<bool>("Finished") && traceEvents[1].Value<bool>("Finished")
            && traceEvents[1].Value<int>("StatusCode") == 200 && JToken.DeepEquals(payload, traceEvents[1]["Request"]),
            "Trace preserves the exact HTTP request and completion boundary");
        Check(!JsonConvert.SerializeObject(traceEvents).Contains("local-trace-secret") && traceEvents[1].Value<string>("Response")!.Contains("reply"),
            "Trace records the raw response without authorization credentials");
    }
    finally { listener.Stop(); }
}
// WebSearch mode resolution, multi-provider HTTP adapters, and [delegate] -> web_search flow.
Check(ModelApiClient.ResolveSearchMode("auto", "https://api.deepseek.com") == "deepseek"
    && ModelApiClient.ResolveSearchMode("auto", "https://api.openai.com/v1") == "openai_responses"
    && ModelApiClient.ResolveSearchMode("auto", "https://example.com/v1") == ""
    && ModelApiClient.ResolveSearchMode("off", "https://api.deepseek.com") == ""
    && ModelApiClient.ResolveSearchMode("searxng", "http://127.0.0.1:8080") == "searxng",
    "ResolveSearchMode maps auto and explicit search modes");

foreach (var mode in new[] { "deepseek", "openai_responses", "searxng" })
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    string requestLine = "";
    string requestBody = "";
    var server = Task.Run(async () =>
    {
        using var client = await listener.AcceptTcpClientAsync();
        using var stream = client.GetStream();
        var rawHeaders = new MemoryStream();
        int b;
        while ((b = stream.ReadByte()) >= 0)
        {
            rawHeaders.WriteByte((byte)b);
            var arr = rawHeaders.GetBuffer();
            int len = (int)rawHeaders.Length;
            if (len >= 4 && arr[len - 4] == '\r' && arr[len - 3] == '\n' && arr[len - 2] == '\r' && arr[len - 1] == '\n') break;
        }
        var headerLines = Encoding.ASCII.GetString(rawHeaders.ToArray()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        requestLine = headerLines.FirstOrDefault() ?? "";
        int length = 0;
        foreach (var line in headerLines.Skip(1))
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line.Split(':')[1]);
        if (length > 0)
        {
            var bodyBytes = new byte[length];
            await stream.ReadExactlyAsync(bodyBytes);
            requestBody = Encoding.UTF8.GetString(bodyBytes);
        }
        string body = mode switch
        {
            "deepseek" => JsonConvert.SerializeObject(new
            {
                results = new[] { new { title = "北京天气", url = "https://weather.example/bj", snippet = "晴", summary = "北京今日晴，15-22℃。", rerank_score = 2.6 } }
            }),
            "openai_responses" => JsonConvert.SerializeObject(new
            {
                output = new[]
                {
                    new
                    {
                        type = "message",
                        content = new[]
                        {
                            new
                            {
                                type = "output_text",
                                text = "北京今日晴，15-22℃。",
                                annotations = new[] { new { type = "url_citation", title = "天气预报", url = "https://weather.example/bj" } }
                            }
                        }
                    }
                },
                usage = new { total_tokens = 64 }
            }),
            _ => JsonConvert.SerializeObject(new
            {
                results = new[] { new { title = "北京天气", url = "https://weather.example/bj", content = "北京今日晴，15-22℃。" } }
            })
        };
        var bytes = Encoding.UTF8.GetBytes(body);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
        await stream.WriteAsync(bytes);
    });
    try
    {
        string baseUrl = mode == "openai_responses" ? $"http://127.0.0.1:{port}/v1" : $"http://127.0.0.1:{port}";
        using var api = new ModelApiClient(baseUrl, "gpt-test", "test-key", 5);
        string text = api.WebSearch(mode, "北京天气", 3, "今天北京天气怎么样");
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        if (mode == "deepseek")
            Check(requestLine.StartsWith("POST /v1/tools/search ") && JObject.Parse(requestBody)["query"]!.Value<string>() == "北京天气"
                && text.Contains("北京今日晴") && text.Contains("https://weather.example/bj"), "DeepSeek WebSearch adapter");
        else if (mode == "openai_responses")
            Check(requestLine.StartsWith("POST /v1/responses ") && JObject.Parse(requestBody)["tools"]![0]!["type"]!.Value<string>() == "web_search"
                && api.Tokens == 64 && text.Contains("北京今日晴") && text.Contains("天气预报"), "OpenAI Responses WebSearch adapter");
        else
            Check(requestLine.StartsWith("GET /search?q=") && requestLine.Contains("format=json")
                && text.Contains("北京今日晴") && text.Contains("https://weather.example/bj"), "SearXNG WebSearch adapter");
    }
    finally { listener.Stop(); }
}

p = NewProcess();
p.RegisterGameTools();
p.AllowTool = VPetChatProcess.GameToolAllowed;
p.AIAPIRerankFunction = (_, docs) => docs.Select(_ => 0f).ToArray();
p.AIAPIAskFunction = (_, messages, _) => new() { Reply = messages[^1].FromHost ? "[expression:cheerful]\n北京今天晴天，15到22度哦。" : "[delegate][expression:conscientious]\n我帮你查查今天北京天气。" };
var seenTools = new List<string[]>();
int searchInvocations = 0;
p.ToolAPIAskFunction = (_, _, tools) =>
{
    seenTools.Add(tools.Select(x => x.Code).ToArray());
    if (seenTools.Count == 1) return new() { ToolCalls = [new() { Code = "finish", Args = new() { ["reason"] = "未开启搜索" } }] };
    if (seenTools.Count == 2) return new() { ToolCalls = [new() { Code = "web_search", Args = new() { ["query"] = "北京天气" } }] };
    if (seenTools.Count == 3) return new() { ToolCalls = [new() { Code = "web_search", Args = new() { ["query"] = "北京空气质量" } }] };
    return new() { ToolCalls = [new() { Code = "finish", Args = new() { ["reason"] = "北京今日晴，15-22℃。" } }] };
};
Ask(p, "今天北京天气怎么样？");
Check(!seenTools[0].Contains("web_search"), "web_search stays hidden when WebSearchFunction is not bound");
string finishOnlyInput = p.Dialogues[^1].Turn!.Results.Single().Input;
Check(finishOnlyInput.Contains("[回执:未开启搜索]") && !finishOnlyInput.Contains("判断已结束") && !finishOnlyInput.Contains("[参考:整理结果:"),
    "Direct finish without prior tool reports reason cleanly without defensive boilerplate or duplication");
p.MaxWebSearchPerTurn = 1;
p.WebSearchFunction = (_, query, _) => { searchInvocations++; return new() { Status = "observed", Facts = query + ": 晴 15-22℃" }; };
Ask(p, "今天北京天气怎么样？");
string searchResultInput = p.Dialogues[^1].Turn!.Results.Single().Input;
Check(seenTools[1].Contains("web_search") && searchInvocations == 1
    && p.Dialogues[^1].Turn!.Receipts.Any(r => r.Tool == "web_search" && r.Status == "observed")
    && p.Dialogues[^1].Turn!.Receipts.Any(r => r.Tool == "web_search" && r.Status == "skipped")
    && searchResultInput.Contains("[参考:整理结果: 北京今日晴，15-22℃。]")
    && !searchResultInput.Contains("操作判断") && !searchResultInput.Contains("判断已结束") && !searchResultInput.Contains("不是执行事实")
    && p.Dialogues[^1].Answer.Contains("15到22度"),
    "Delegated web_search executes, enforces per-turn cap, and feeds clean continuation input without finish noise");
// Repeated clicks must not accumulate verbose click prompts into history or memory recall.
{
    var cp = NewProcess();
    cp.MaxHistoryBeforeCompress = 24;
    cp.MemoryLimit = 3;
    int replySeq = 0;
    cp.AIAPIAskFunction = (_, _, _) => new() { Reply = $"[expression:cheerful]\n回复{++replySeq}" };
    cp.AIAPIEmbeddingFunction = inputs => inputs.Select(_ => new float[] { 1, 0 }).ToArray();
    cp.AIAPIRerankFunction = (_, docs) => docs.Select(_ => 0.9f).ToArray();

    cp.Ask("我在写代码", "", _ => { }, new());
    for (int i = 1; i <= 4; i++)
    {
        string clickPrompt = $"[点击互动:主人点了你一下][台词参考:台词{i}][效果:好感+1]\n[提示:直接说一两句简短自然的口语回应，不要重复刚才说过的内容]";
        cp.Ask(clickPrompt, "", _ => { }, new(), source: "click", hostEvents: i == 1 ? "主人买来给你用了 布丁" : "");
    }
    var fourthClick = cp.Dialogues[^1].Turn!;
    Check(fourthClick.History.Count == 2
        && fourthClick.History[0].Content == "我在写代码"
        && fourthClick.History[1].Content == "[expression:cheerful]\n回复1"
        && fourthClick.History.All(m => !m.Content.Contains("[点击互动:") && !m.Content.Contains("[提示:") && !m.Content.Contains("[台词参考:")),
        "Repeated clicks keep normal chat and exclude prior auto turns from click history");
    Check(string.IsNullOrEmpty(fourthClick.Reference),
        "Click turns never recall earlier click turns into reference");

    cp.Ask("刚才吃了什么", "", _ => { }, new());
    var afterClickChat = cp.Dialogues[^1].Turn!;
    Check(afterClickChat.History.Count == 4
        && afterClickChat.History[2].Content == "[点击互动:主人点了你一下][效果:好感+1]"
        && afterClickChat.History[3].Content == "[expression:cheerful]\n回复5"
        && afterClickChat.History.All(m => !m.Content.Contains("[提示:") && !m.Content.Contains("[台词参考:")),
        "Immediate player turn after clicks still sees the latest compacted click reply");

    cp.Ask("继续聊聊", "", _ => { }, new());
    var laterChat = cp.Dialogues[^1].Turn!;
    Check(laterChat.History.Count == 4 && laterChat.History.All(m => !m.Content.Contains("[点击互动:")),
        "Older clicks before a later player turn are omitted from subsequent chat history");

    // With MaxHistoryCount=0 (all turns eligible as memories), click turns with HostEvents stay recallable for player turns without hint noise.
    cp.MaxHistoryBeforeCompress = 0;
    cp.MaxHistoryCount = 0;
    cp.Ask("还记得我买给你的布丁吗", "", _ => { }, new());
    var recallFromClick = cp.Dialogues[^1].Turn!;
    Check(recallFromClick.Reference.Contains("布丁") && !recallFromClick.Reference.Contains("[提示:") && !recallFromClick.Reference.Contains("[台词参考:"),
        "Player turn can still recall host events captured on an earlier click turn without prompt hint boilerplate");
    Check(ChatTurn.StripPromptHint("[点击互动:主人点了你一下][台词参考:你好]\n[提示:不要重复]") == "[点击互动:主人点了你一下][台词参考:你好]",
        "StripPromptHint removes trailing hint directives cleanly");
}
// Summary compression repairs over-limit/empty/fenced outputs, caps backlog batch size, and avoids duplicate doomed retries.
{
    var sp = NewProcess();
    sp.Language = "en";
    sp.Dialogues.AddRange(Enumerable.Range(1, 4).Select(i => Entry(sp, "Bom dia Meg " + i)));
    int calls = 0;
    string secondUserPrompt = "";
    sp.SummaryAPIAskFunction = (_, messages, _) =>
    {
        calls++;
        if (calls == 1)
            return new() { Reply = JsonConvert.SerializeObject(new { summary = new string('a', 2600), diary = "short diary" }) };
        secondUserPrompt = messages[^1].Content;
        return new() { Reply = "```json\n" + JsonConvert.SerializeObject(new { summary = "concise recap", diary = "concise diary" }) + "\n```" };
    };
    sp.CompressHistory();
    Check(calls == 2 && secondUserPrompt.Contains("2600/2400") && sp.Summaries.Single().Text == "concise recap" && sp.DiaryEntries.Single().Answer == "concise diary" && sp.LastSummaryError == "",
        "Over-limit summary repairs on retry with exact length feedback and tolerates markdown json fences");

    sp = NewProcess();
    sp.Language = "en";
    sp.Dialogues.AddRange(Enumerable.Range(1, 4).Select(i => Entry(sp, "hi " + i)));
    calls = 0;
    sp.SummaryAPIAskFunction = (_, _, _) =>
    {
        calls++;
        return calls == 1
            ? new() { Reply = JsonConvert.SerializeObject(new { summary = "existing recap", diary = "" }) }
            : Summary("repaired recap");
    };
    sp.CompressHistory();
    Check(calls == 2 && sp.Summaries.Single().Text == "repaired recap" && sp.LastSummaryError == "",
        "Empty diary output repairs on retry instead of deadlocking compression");

    sp = NewProcess();
    sp.RequestCharacterLimit = 48000;
    sp.HistoryCharacterBudget = 8000;
    sp.SummaryCharacterLimit = 2400;
    sp.MaxHistoryBeforeCompress = 5;
    sp.DiaryKeepRecentCount = 1;
    sp.Dialogues.AddRange(Enumerable.Range(0, 30).Select(i => Entry(sp, $"turn-{i}-" + new string('p', 900))));
    var batchLengths = new List<int>();
    sp.SummaryAPIAskFunction = (system, messages, _) =>
    {
        batchLengths.Add(system.Length + messages[^1].Content.Length);
        return Summary("batch recap " + batchLengths.Count);
    };
    sp.CompressHistory();
    Check(batchLengths.Count >= 2 && batchLengths.All(len => len <= 16500),
        "Large backlog splits into manageable summary batches instead of stuffing RequestCharacterLimit");

    sp = NewProcess();
    sp.RequestCharacterLimit = 4000;
    sp.HistoryCharacterBudget = 2000;
    sp.MaxHistoryBeforeCompress = 2;
    sp.DiaryKeepRecentCount = 1;
    sp.Dialogues.AddRange(Enumerable.Range(0, 6).Select(i => new Dialogue($"long-{i}-" + new string('x', 800), "[expression:gentle]\nanswer")
    {
        Turn = new()
        {
            Sequence = i + 1,
            Original = $"long-{i}-" + new string('x', 800),
            InitialInput = $"long-{i}-" + new string('x', 800),
            Initial = new() { Raw = "[expression:gentle]\nanswer", Body = "answer", Expression = "gentle", Tags = ["expression"] },
            OperationsFinished = true
        }
    }));
    int failedSummaryCalls = 0;
    sp.SummaryAPIAskFunction = (_, _, _) =>
    {
        failedSummaryCalls++;
        return new() { Reply = JsonConvert.SerializeObject(new { summary = new string('z', 2500), diary = "ok" }) };
    };
    string caught = "";
    try { Ask(sp, "Bom dia Meg"); } catch (InvalidOperationException ex) { caught = ex.Message; }
    Check(failedSummaryCalls == 3 && caught.Contains("2500/2400"),
        "Failed compression in Ask does not duplicate CompressHistory(available) and reports exact summary lengths");

    sp = NewProcess();
    sp.MaxHistoryBeforeCompress = 2;
    sp.DiaryKeepRecentCount = 1;
    sp.HistoryCharacterBudget = 200;
    sp.SummaryAPIAskFunction = (_, _, _) => Summary("bg recap");
    Dialogue ModernEntry(int seq, string text) => new(text, "[expression:gentle]\nok")
    {
        Turn = new()
        {
            Sequence = seq,
            Original = text,
            InitialInput = text,
            Initial = new() { Raw = "[expression:gentle]\nok", Body = "ok", Expression = "gentle", Tags = ["expression"] },
            OperationsFinished = true
        }
    };
    sp.Dialogues.Add(ModernEntry(1, "short-1"));
    sp.Dialogues.Add(ModernEntry(2, "short-2"));
    Check(!sp.NeedsHistoryCompression(), "NeedsHistoryCompression stays false at or below turn and character thresholds");
    sp.Dialogues.Add(ModernEntry(3, "short-3"));
    Check(sp.NeedsHistoryCompression(), "NeedsHistoryCompression returns true once uncompressed turns exceed threshold");
    sp.CompressHistory();
    Check(!sp.NeedsHistoryCompression(), "NeedsHistoryCompression clears immediately after compression");
    sp.Dialogues.Add(ModernEntry(4, new string('字', 250)));
    Check(sp.NeedsHistoryCompression(), "NeedsHistoryCompression triggers when character budget is exceeded");
    sp.Dialogues.Clear();
    sp.Summaries.Clear();
    sp.Dialogues.Add(Entry(sp, "legacy-without-turn"));
    Check(sp.NeedsHistoryCompression(), "NeedsHistoryCompression detects legacy turns without Turn metadata");
}
// v2 activity state formatting and ModelApiClient sampling/penalty serialization.
{
    var sampleNow = new DateTime(2026, 12, 27, 15, 30, 0);
    Check(ChatProtocol.FormatState(sampleNow, true, "Happy", 600, "zh-Hans", null, "学习").Contains("当前活动:学习"),
        "FormatState includes activity label in zh-Hans");
    Check(ChatProtocol.FormatState(sampleNow, true, "Happy", 600, "zh-Hant", null, "學習").Contains("目前活動:學習"),
        "FormatState includes activity label in zh-Hant");
    Check(ChatProtocol.FormatState(sampleNow, true, "Happy", 600, "en", null, "Studying").Contains("Activity:Studying"),
        "FormatState includes activity label in en");

    var captured = new List<JObject>();
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
    var server = Task.Run(async () =>
    {
        for (int i = 0; i < 3; i++)
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var raw = new MemoryStream();
            var buf = new byte[4096];
            int headerEnd = -1, contentLength = 0;
            while (headerEnd < 0 || raw.Length < headerEnd + contentLength)
            {
                int n = await stream.ReadAsync(buf);
                if (n <= 0) break;
                raw.Write(buf, 0, n);
                if (headerEnd < 0)
                {
                    string text = Encoding.UTF8.GetString(raw.ToArray());
                    int sep = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (sep >= 0)
                    {
                        headerEnd = sep + 4;
                        foreach (string h in text[..sep].Split("\r\n").Skip(1))
                            if (h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                int.TryParse(h["Content-Length:".Length..].Trim(), out contentLength);
                    }
                }
            }
            string bodyText = Encoding.UTF8.GetString(raw.ToArray(), headerEnd, contentLength);
            captured.Add(JObject.Parse(bodyText));
            string replyBody = JsonConvert.SerializeObject(new
            {
                choices = new[] { new { message = new { content = i == 2 ? "画面里有数字731" : "[expression:gentle]\n好呀。" }, finish_reason = "stop" } },
                usage = new { total_tokens = 12, prompt_tokens = 8, completion_tokens = 4 }
            });
            var bytes = Encoding.UTF8.GetBytes(replyBody);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
            await stream.WriteAsync(bytes);
        }
    });
    try
    {
        using var api = new ModelApiClient($"http://127.0.0.1:{port}/v1", "chatvpet-qw4-96e-v2", "", 5);
        api.Chat("sys", [new ChatMessage("user", "hi")], [], temperature: 0.7, maxTokens: 512,
            frequencyPenalty: 0.2, repetitionPenalty: 1.08, topP: 0.9);
        api.Chat("sys", [new ChatMessage("user", "hi")], [], temperature: 0.0, maxTokens: 160);
        string obs = api.Observe("图中有什么", [137, 80, 78, 71], "image/png", "zh-Hans",
            maxTokens: 2048, frequencyPenalty: 0.2, repetitionPenalty: 1.08);
        await server.WaitAsync(TimeSpan.FromSeconds(5));
        Check(captured[0]["top_p"]?.Value<double>() == 0.9
            && captured[0]["frequency_penalty"]?.Value<double>() == 0.2
            && captured[0]["repetition_penalty"]?.Value<double>() == 1.08
            && captured[0]["max_tokens"]?.Value<int>() == 512,
            "ModelApiClient.Chat serializes v2 sampling and repetition penalty fields");
        Check(captured[1]["top_p"] == null && captured[1]["frequency_penalty"] == null && captured[1]["repetition_penalty"] == null,
            "ModelApiClient.Chat omits unset optional sampling fields");
        Check(obs == "画面里有数字731"
            && captured[2]["max_tokens"]?.Value<int>() == 2048
            && captured[2]["frequency_penalty"]?.Value<double>() == 0.2
            && captured[2]["repetition_penalty"]?.Value<double>() == 1.08,
            "ModelApiClient.Observe serializes custom max_tokens and repetition penalties");
    }
    finally { listener.Stop(); }

    Check(ModelApiClient.ExtractCachedTokens(JObject.Parse("{\"usage\":{\"total_tokens\":1000,\"prompt_tokens\":900,\"prompt_tokens_details\":{\"cached_tokens\":800}}}"), 1000, 900) == 800
        && ModelApiClient.ExtractCachedTokens(JObject.Parse("{\"usage\":{\"total_tokens\":1000,\"input_tokens\":900,\"input_tokens_details\":{\"cached_tokens\":850}}}"), 1000, 900) == 850
        && ModelApiClient.ExtractCachedTokens(JObject.Parse("{\"usage\":{\"total_tokens\":1000,\"prompt_tokens\":900,\"prompt_cache_hit_tokens\":750}}"), 1000, 900) == 750
        && ModelApiClient.ExtractCachedTokens(JObject.Parse("{\"usage\":{\"total_tokens\":1000,\"prompt_tokens\":900},\"timings\":{\"cache_n\":600}}"), 1000, 900) == 600
        && ModelApiClient.ExtractCachedTokens(JObject.Parse("{\"usage\":{\"total_tokens\":500,\"prompt_tokens\":400,\"prompt_tokens_details\":{\"cached_tokens\":999}}}"), 500, 400) == 400,
        "ModelApiClient.ExtractCachedTokens supports OpenAI, Responses API, DeepSeek, and llama.cpp fields with bounds clamping");

    var respListener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    respListener.Start();
    int respPort = ((System.Net.IPEndPoint)respListener.LocalEndpoint).Port;
    var respCaptured = new List<(string Path, JObject Body)>();
    var respServer = Task.Run(async () =>
    {
        for (int i = 0; i < 2; i++)
        {
            using var client = await respListener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            var raw = new MemoryStream();
            var buf = new byte[4096];
            int headerEnd = -1, contentLength = 0;
            while (headerEnd < 0 || raw.Length - headerEnd < contentLength)
            {
                int n = await stream.ReadAsync(buf);
                if (n == 0) break;
                raw.Write(buf, 0, n);
                if (headerEnd < 0)
                {
                    string txt = Encoding.UTF8.GetString(raw.ToArray());
                    int idx = txt.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                    if (idx >= 0)
                    {
                        headerEnd = idx + 4;
                        foreach (var line in txt[..idx].Split("\r\n"))
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                                contentLength = int.Parse(line.Split(':')[1].Trim());
                    }
                }
            }
            string headerText = Encoding.UTF8.GetString(raw.ToArray(), 0, headerEnd);
            string reqPath = headerText.Split(' ')[1];
            string bodyText = Encoding.UTF8.GetString(raw.ToArray(), headerEnd, contentLength);
            respCaptured.Add((reqPath, JObject.Parse(bodyText)));
            string replyBody = JsonConvert.SerializeObject(new
            {
                id = "resp_test_" + i,
                status = "completed",
                output = new[]
                {
                    new
                    {
                        type = "message",
                        role = "assistant",
                        content = new[] { new { type = "output_text", text = i == 0 ? "[expression:gentle]\n冰美式好喝呀！" : "图片里是一杯冰美式。" } }
                    }
                },
                usage = new
                {
                    input_tokens = 300,
                    output_tokens = 20,
                    total_tokens = 320,
                    input_tokens_details = new { cached_tokens = i == 0 ? 260 : 0 }
                }
            });
            var bytes = Encoding.UTF8.GetBytes(replyBody);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n"));
            await stream.WriteAsync(bytes);
        }
    });
    try
    {
        using var respApi = new ModelApiClient($"http://127.0.0.1:{respPort}/v1", "chatvpet-qw4-96e-v2", "", 5) { UseResponsesApi = true };
        var chatRes = respApi.Chat("sys-prompt", [new ChatMessage("user", "你好")], [], temperature: 0.7, maxTokens: 512,
            frequencyPenalty: 0.2, repetitionPenalty: 1.08, topP: 0.9);
        string obsRes = respApi.Observe("图里是什么", [137, 80, 78, 71], "image/png", "zh-Hans", maxTokens: 1024);
        await respServer.WaitAsync(TimeSpan.FromSeconds(5));
        Check(respCaptured[0].Path == "/v1/responses"
            && respCaptured[0].Body["instructions"]?.Value<string>() == "sys-prompt"
            && respCaptured[0].Body["store"]?.Value<bool>() == false
            && respCaptured[0].Body["max_output_tokens"]?.Value<int>() == 512
            && chatRes.Completed
            && chatRes.Reply == "[expression:gentle]\n冰美式好喝呀！"
            && chatRes.Tokens == 320
            && chatRes.PromptTokens == 300
            && chatRes.CachedTokens == 260
            && respApi.CachedTokens == 260,
            "ModelApiClient.UseResponsesApi Chat posts /responses and captures input_tokens_details.cached_tokens");
        Check(respCaptured[1].Path == "/v1/responses"
            && obsRes == "图片里是一杯冰美式。"
            && respCaptured[1].Body["input"]?[0]?["content"]?[1]?["type"]?.Value<string>() == "input_image",
            "ModelApiClient.UseResponsesApi Observe posts /responses with input_image");
    }
    finally { respListener.Stop(); }
}
Console.WriteLine($"{checks} context checks passed.");
