namespace ChatVPet.ChatProcess;

public sealed record ChatMessage(string Role, string Content, bool FromHost = false);

public sealed class ResultExchange
{
    public long Sequence { get; set; }
    public int Revision { get; set; }
    public string Input { get; set; } = "";
    public string Reply { get; set; } = "";
}

public partial class ChatTurn
{
    public string TurnId { get; set; } = Guid.NewGuid().ToString("N");
    public long Sequence { get; set; }
    public int ToolRound { get; set; }
    public string WaitingStep { get; set; } = "";
    public string Language { get; set; } = "";
    public string Original { get; set; } = "";
    public string System { get; set; } = "";
    public string Summary { get; set; } = "";
    public string State { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Observation { get; set; } = "";
    public string Source { get; set; } = "";
    public string HostEvents { get; set; } = "";
    public bool? Displayed { get; set; }
    public string DisplayedFallback { get; set; } = "";
    public string DirectPluginId { get; set; } = "";
    public bool HasAttachedImage { get; set; }
    public string InitialInput { get; set; } = "";
    public List<ResultExchange> Results { get; set; } = [];
    public int ConclusionRevision { get; set; }
    public string ResultReference { get; set; } = "";
    public ChatHeader Initial { get; set; } = new();
    public List<ChatMessage> History { get; set; } = [];
    // Visible order is independent of retrieval ranking.
    public List<string> DisplayedItems { get; set; } = [];
    public List<string> OriginalDisplayedItems { get; set; } = [];
    public List<int> UsedDiaryIds { get; set; } = [];
    public List<HostReceipt> Receipts { get; set; } = [];
    public IEnumerable<string> GetWrittenFiles()
    {
        return Receipts.Where(r => r.Tool == "write_file" && r.Status == "applied")
            .Select(r => r.WrittenFile)
            .OfType<string>().Where(path => !string.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase);
    }
    [Newtonsoft.Json.JsonIgnore]
    public bool PendingReply => OperationsFinished && !QuitCompleted && (DirectPluginId.Length > 0 || Initial.NeedsResult || Initial.Has("quit"))
        && PresentedRevision != ReceiptRevision;

    internal long LastSequence => Results.LastOrDefault(r => r.Reply.Length > 0)?.Sequence ?? Sequence;

    internal bool IsClick => string.Equals(Source, "click", StringComparison.OrdinalIgnoreCase);
    internal bool IsProactive => string.Equals(Source, "proactive", StringComparison.OrdinalIgnoreCase);
    internal bool IsAuto => IsClick || IsProactive;
    internal bool IsSuppressed => Displayed == false && string.IsNullOrWhiteSpace(DisplayedFallback);
    internal string EffectiveInitialRaw => Displayed == false && !string.IsNullOrWhiteSpace(DisplayedFallback)
        ? $"[expression:gentle]\n{DisplayedFallback.Trim()}"
        : Initial.Raw;
    internal string EffectiveInitialBody => Displayed == false && !string.IsNullOrWhiteSpace(DisplayedFallback)
        ? DisplayedFallback.Trim()
        : Initial.Body;

    public static string StripPromptHint(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var kept = text.Replace("\r", "").Split('\n')
            .Where(line => !line.TrimStart().StartsWith("[提示:", StringComparison.Ordinal))
            .Select(line =>
            {
                int moodIdx = line.IndexOf("[气氛:", StringComparison.Ordinal);
                if (moodIdx < 0) moodIdx = line.IndexOf("[氣氛:", StringComparison.Ordinal);
                if (moodIdx >= 0)
                {
                    int end = line.IndexOf(']', moodIdx);
                    if (end > moodIdx) line = (line[..moodIdx] + line[(end + 1)..]).Trim();
                }
                return line;
            })
            .Where(line => !string.IsNullOrWhiteSpace(line))
            .ToArray();
        string cleaned = string.Join('\n', kept).Trim();
        return cleaned.Length > 0 ? cleaned : text.Trim();
    }

    private static string ExtractBracketTag(string text, string tagName)
    {
        string prefix = "[" + tagName + ":";
        int start = text.IndexOf(prefix, StringComparison.Ordinal);
        if (start < 0) return "";
        int end = text.IndexOf(']', start + prefix.Length);
        return end > start ? text[start..(end + 1)] : "";
    }

    internal string CompactQuestion(string fallback = "")
    {
        string text = Original.Length > 0 ? Original : fallback;
        if (IsClick)
        {
            string effect = ExtractBracketTag(text, "效果");
            return effect.Length > 0 ? $"[点击互动:主人点了你一下]{effect}" : "[点击互动:主人点了你一下]";
        }
        if (IsProactive)
            return StripPromptHint(text);
        return text;
    }

    internal string RetrievalQuery() => IsClick || IsProactive ? StripPromptHint(Original) : Original;

    internal string HistoryInitialInput() =>
        ChatProtocol.UserMessage(CompactQuestion(), State, observation: Observation, language: Language, events: HostEvents);

    internal string HistoryResultInput(ResultExchange result)
    {
        if (ResultReference.Length > 0)
            return ChatProtocol.UserMessage(Original, State, observation: DirectPluginId.Length > 0 ? Observation : "",
                initial: Initial.Body, receipt: ResultReference, language: Language);
        return result.Input.Length > 800 ? result.Input[..800] + "…" : result.Input;
    }

    internal IEnumerable<(long Order, ChatMessage Message)> OrderedMessages(bool compactHistory = false)
    {
        if (IsSuppressed) yield break;
        string initialRaw = EffectiveInitialRaw;
        if (DirectPluginId.Length == 0 || initialRaw.Length > 0)
        {
            yield return (Sequence, new("user", compactHistory ? HistoryInitialInput() : InitialInput));
            yield return (Sequence, new("assistant", initialRaw));
        }
        foreach (var result in Results.Where(x => x.Reply.Length > 0))
        {
            yield return (result.Sequence, new("user", compactHistory ? HistoryResultInput(result) : result.Input, FromHost: true));
            yield return (result.Sequence, new("assistant", result.Reply));
        }
    }
    public int PresentedRevision { get; set; }
    public int ReceiptRevision { get; set; }
    public bool OperationsFinished { get; set; }
    public bool InitialPresented { get; set; }
    public bool QuitCompleted { get; set; }
}

public class HostReceipt
{
    public string? WrittenFile { get; set; }
    public double? MoneySpent { get; set; }
    public string TurnId { get; set; } = "";
    public string StepId { get; set; } = "";
    public string Tool { get; set; } = "";
    public Dictionary<string, string> Arguments { get; set; } = [];
    public string Status { get; set; } = "unknown";
    public string Facts { get; set; } = "";
    public List<string> DisplayedItems { get; set; } = [];
    public bool IsTerminal => Status != "unknown";
    internal bool IsInternalStep => StepId is "recall" or "finish" or "operation-unavailable" or "operation-error" or "operation-empty" or "operation-limit";
    public string ToContext(string? language = null) =>
        $"{Tool}: {ChatProtocol.ReceiptStatusLabel(Status, language)}; {Facts}";
}
