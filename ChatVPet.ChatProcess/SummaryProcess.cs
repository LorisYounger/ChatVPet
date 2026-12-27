using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ChatVPet.ChatProcess;

public partial class VPetChatProcess
{
    public List<ConversationSummary> Summaries { get; set; } = [];
    /// <summary>Soft trigger measured in characters, not model-specific tokens.</summary>
    public int HistoryCharacterBudget { get; set; } = 8000;
    public int SummaryCharacterLimit { get; set; } = 2400;
    /// <summary>Hard limit for the rendered chat text, including the fixed system and current input.</summary>
    public int RequestCharacterLimit { get; set; } = 48000;
    [JsonIgnore] public string LastSummaryError { get; private set; } = "";
    [JsonIgnore] public Action<ConversationSummary?, IReadOnlyList<Dialogue>, ConversationSummary, DiaryEntry>? OnSummaryPublished;
    private int summaryRunning;

    public string ReadSummary()
    {
        lock (turnGate) return GetSummary()?.Text ?? "";
    }

    private ConversationSummary? GetSummary()
    {
        var summary = Summaries.FirstOrDefault();
        if (summary != null && !Dialogues.Any(x => x.DialogueId == summary.ThroughDialogueId))
        {
            Summaries.Remove(summary);
            return null;
        }
        return summary;
    }

    private List<Dialogue> GetUncompressedHistory(ConversationSummary? summary)
    {
        // Old saves retain their original dialogues. Without a recap, none may be skipped,
        // including records marked inactive by the old diary-only compression.
        int boundary = summary == null ? -1 : Dialogues.FindIndex(x => x.DialogueId == summary.ThroughDialogueId);
        return Dialogues.Skip(boundary + 1).ToList();
    }

    private static bool CanSummarize(Dialogue entry) => entry.Turn == null ||
        entry.Turn.OperationsFinished && !entry.Turn.PendingReply && entry.Turn.Receipts.All(x => x.IsTerminal);

    private static bool IsPureIdleChatter(Dialogue entry) =>
        entry.Turn is { IsProactive: true } t
        && string.IsNullOrWhiteSpace(t.HostEvents)
        && string.IsNullOrWhiteSpace(t.Observation)
        && !t.Receipts.Any(r => !r.IsInternalStep);

    private static string SummaryInput(ConversationSummary? previous, IEnumerable<Dialogue> entries)
    {
        var visible = entries.Where(x => x.Turn?.IsSuppressed != true).ToList();
        var meaningful = visible.Where(x => !IsPureIdleChatter(x)).ToList();
        var selected = meaningful.Count > 0 ? meaningful : visible.TakeLast(1).ToList();
        return JsonConvert.SerializeObject(new
        {
            previousSummary = previous?.Text ?? "",
            dialogues = selected.Select(x => new
            {
                x.CreatedAt,
                Source = string.IsNullOrEmpty(x.Turn?.Source) ? "player" : x.Turn.Source,
                Question = x.Turn?.CompactQuestion(x.Question) ?? x.Question,
                HostEvents = string.IsNullOrWhiteSpace(x.Turn?.HostEvents) ? null : x.Turn.HostEvents,
                Sequence = x.Turn?.Sequence,
                InitialAnswer = x.Turn?.EffectiveInitialRaw,
                Callbacks = x.Turn?.Results.Where(r => r.Reply.Length > 0).Select(r => new
                {
                    r.Sequence, HostInput = x.Turn.HistoryResultInput(r), ResultAnswer = x.MemoryAnswer.Length > 0 ? r.Reply : null
                }),
                Answer = x.Turn == null ? x.MemoryAnswer : null,
                Observation = x.Turn?.Observation,
                Receipts = x.Turn?.Receipts.Where(r => !r.IsInternalStep).Select(r =>
                {
                    string ctx = r.ToContext();
                    return ctx.Length > 400 ? ctx[..400] + "…" : ctx;
                })
            })
        }, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore });
    }

    public void CompressHistory() => CompressHistoryInternal(null);

    /// <summary>
    /// 判断当前未压缩历史是否已达到轮数、字符预算或旧版历史整理触发点。
    /// </summary>
    public bool NeedsHistoryCompression()
    {
        lock (turnGate)
        {
            if (SummaryAPIAskFunction == null) return false;
            var previous = GetSummary();
            var history = GetUncompressedHistory(previous);
            if (history.Count == 0) return false;
            if (history[0].Turn == null) return true;
            if (MaxHistoryBeforeCompress <= 0) return false;
            if (history.Count > MaxHistoryBeforeCompress) return true;
            if (HistoryCharacterBudget > 0)
            {
                long size = history.Sum(x => x.ToMessages(compactHistory: true).Sum(t => (long)t.Content.Length));
                if (size > HistoryCharacterBudget) return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 将未压缩历史开头残留的旧版对话（Turn == null，不含新协议头）按批次全部整理为日记与前情提要，
    /// 避免旧版无抬头回复进入多轮上下文诱导模型丢失对话协议。
    /// </summary>
    public void CompressLegacyHistory() => CompressLegacyHistoryInternal();

    private bool CompressLegacyHistoryInternal()
    {
        if (Interlocked.Exchange(ref summaryRunning, 1) != 0) return true;
        try
        {
            while (CompressLegacyHistoryBatch()) { }
            return true;
        }
        catch (Exception ex)
        {
            LastSummaryError = "旧聊天记录整理未完成，原聊天记录已保留：" + ex.Message;
            return false;
        }
        finally { Volatile.Write(ref summaryRunning, 0); }
    }

    private bool CompressHistoryInternal(long? available)
    {
        if (Interlocked.Exchange(ref summaryRunning, 1) != 0) return true;
        try
        {
            // Large old saves may need several bounded batches. Each batch releases the
            // conversation lock during generation and publishes its progress independently.
            while (CompressHistoryBatch(available)) { }
            return true;
        }
        catch (Exception ex)
        {
            LastSummaryError = "日记整理未完成，原聊天记录已保留：" + ex.Message;
            return false;
        }
        finally { Volatile.Write(ref summaryRunning, 0); }
    }

    private int SummaryBatchBudget()
    {
        int batchCap = Math.Max(HistoryCharacterBudget * 2, SummaryCharacterLimit * 4);
        if (RequestCharacterLimit <= 0) return batchCap;
        return batchCap > 0 ? Math.Min(RequestCharacterLimit, batchCap) : RequestCharacterLimit;
    }

    private bool CompressLegacyHistoryBatch()
    {
        List<Dialogue> entries = [];
        ConversationSummary? previous;
        string input, instruction;
        AIAPIAsk summarize;
        int limit;
        lock (turnGate)
        {
            if (SummaryAPIAskFunction == null) return false;
            summarize = SummaryAPIAskFunction;
            previous = GetSummary();
            var legacyPrefix = GetUncompressedHistory(previous).TakeWhile(x => x.Turn == null).ToList();
            if (legacyPrefix.Count == 0) return false;
            limit = Math.Max(1, SummaryCharacterLimit);
            instruction = Localization.DiaryCompressionSystemPrompt + "\n" + ChatProtocol.SummaryInstruction(Language, limit);
            int batchLimit = SummaryBatchBudget();
            long inputSize = instruction.Length + SummaryInput(previous, []).Length;
            foreach (var entry in legacyPrefix)
            {
                inputSize += SummaryInput(null, [entry]).Length;
                if (RequestCharacterLimit > 0 && inputSize > RequestCharacterLimit)
                {
                    if (entries.Count == 0) throw new InvalidDataException("单轮记录过长，无法在当前字符预算内整理。");
                    break;
                }
                if (batchLimit > 0 && inputSize > batchLimit && entries.Count > 0)
                    break;
                entries.Add(entry);
            }
            if (entries.Count == 0) return false;
            input = SummaryInput(previous, entries);
            LastSummaryError = "";
        }
        return PublishSummaryBatch(entries, previous, input, instruction, limit, summarize);
    }

    private bool CompressHistoryBatch(long? available)
    {
        List<Dialogue> entries = [];
        ConversationSummary? previous;
        string input, instruction;
        AIAPIAsk summarize;
        int limit;
        lock (turnGate)
        {
            if (MaxHistoryBeforeCompress <= 0 || SummaryAPIAskFunction == null) return false;
            summarize = SummaryAPIAskFunction;
            previous = GetSummary();
            var history = GetUncompressedHistory(previous);
            var lengths = history.Select(x => x.ToMessages(compactHistory: true).Sum(t => (long)t.Content.Length)).ToArray();
            long size = lengths.Sum();
            bool overBudget = HistoryCharacterBudget > 0 && size > HistoryCharacterBudget;
            bool requestTooLarge = available.HasValue && size > available.Value;
            if (history.Count <= MaxHistoryBeforeCompress && !overBudget && !requestTooLarge) return false;
            int keep = Math.Clamp(DiaryKeepRecentCount, 0, Math.Max(0, MaxHistoryBeforeCompress - 1));
            int count = Math.Max(0, history.Count - keep);
            if (overBudget)
            {
                count = Math.Min(count, Math.Max(0, history.Count - 1));
                long remaining = lengths.Skip(count).Sum();
                // Leave half the soft budget for new turns; retain at least the newest full turn.
                while (count < history.Count - 1 && remaining > HistoryCharacterBudget / 2)
                    remaining -= lengths[count++];
            }
            if (requestTooLarge)
            {
                long remaining = lengths.Skip(count).Sum();
                while (remaining > available && count < history.Count) remaining -= lengths[count++];
            }
            limit = Math.Max(1, SummaryCharacterLimit);
            instruction = Localization.DiaryCompressionSystemPrompt + "\n" + ChatProtocol.SummaryInstruction(Language, limit);
            int batchLimit = SummaryBatchBudget();
            long inputSize = instruction.Length + SummaryInput(previous, []).Length;
            // Never jump across pending turns. Count each serialized entry before adding it
            // instead of repeatedly serializing a potentially huge imported history.
            foreach (var entry in history.Take(count).TakeWhile(CanSummarize))
            {
                inputSize += SummaryInput(null, [entry]).Length;
                if (RequestCharacterLimit > 0 && inputSize > RequestCharacterLimit)
                {
                    if (entries.Count == 0) throw new InvalidDataException("单轮记录过长，无法在当前字符预算内整理。");
                    break;
                }
                if (batchLimit > 0 && inputSize > batchLimit && entries.Count > 0)
                    break;
                entries.Add(entry);
            }
            // Keep interleaved turns together when an older turn received a late callback.
            int safeCount = 0;
            long lastSequence = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                var turn = entries[i].Turn;
                lastSequence = Math.Max(lastSequence, turn?.LastSequence ?? 0);
                if (i + 1 == history.Count || lastSequence <= (history[i + 1].Turn?.Sequence ?? 0))
                    safeCount = i + 1;
            }
            if (safeCount == 0) return false;
            entries.RemoveRange(safeCount, entries.Count - safeCount);
            input = SummaryInput(previous, entries);
            LastSummaryError = "";
        }
        return PublishSummaryBatch(entries, previous, input, instruction, limit, summarize);
    }

    private static string UnwrapJsonFence(string reply)
    {
        string text = reply.Trim();
        if (!text.StartsWith("```", StringComparison.Ordinal)) return text;
        int firstNewline = text.IndexOf('\n');
        int lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        if (firstNewline > 0 && lastFence > firstNewline)
            return text[(firstNewline + 1)..lastFence].Trim();
        return text;
    }

    private bool TryParseSummaryOutput(string reply, int limit, int nextAttempt,
        out string recap, out string diary, out string error, out string repairFeedback, out bool onlyOverLimit)
    {
        recap = "";
        diary = "";
        onlyOverLimit = false;
        JObject output;
        try
        {
            output = JObject.Parse(UnwrapJsonFence(reply));
        }
        catch (JsonException)
        {
            error = "日记整理返回的不是有效 JSON。";
            repairFeedback = PickLang(
                $"上次输出不是有效 JSON。请只输出纯 JSON 对象（不要加代码块或额外说明），包含非空字符串字段 \"summary\" 和 \"diary\"，各自不超过 {limit} 字。",
                $"上次輸出不是有效 JSON。請只輸出純 JSON 物件（不要加程式碼區塊或額外說明），包含非空字串欄位 \"summary\" 與 \"diary\"，各自不超過 {limit} 字。",
                $"Your previous output was not valid JSON. Output ONLY a raw JSON object (no markdown fences or commentary) with two non-empty string fields \"summary\" and \"diary\", each at most {limit} characters.");
            return false;
        }
        if (output["summary"]?.Type != JTokenType.String || output["diary"]?.Type != JTokenType.String)
        {
            error = "日记整理缺少 summary 或 diary 文本。";
            repairFeedback = PickLang(
                $"上次输出缺少字符串字段 \"summary\" 或 \"diary\"。请只输出 JSON 对象，包含两个非空字符串字段 \"summary\" 和 \"diary\"，各自不超过 {limit} 字。",
                $"上次輸出缺少字串欄位 \"summary\" 或 \"diary\"。請只輸出 JSON 物件，包含兩個非空字串欄位 \"summary\" 與 \"diary\"，各自不超過 {limit} 字。",
                $"Your previous output missed string field \"summary\" or \"diary\". Output ONLY a JSON object with both non-empty string fields, each at most {limit} characters.");
            return false;
        }
        recap = output["summary"]!.Value<string>()!.Trim();
        diary = output["diary"]!.Value<string>()!.Trim();
        if (recap.Length == 0 || diary.Length == 0)
        {
            error = $"日记或提要为空（summary={recap.Length}, diary={diary.Length}）。";
            repairFeedback = PickLang(
                $"上次输出的字段为空（summary={recap.Length}字，diary={diary.Length}字）。\"summary\" 和 \"diary\" 都必须是非空字符串（即使只是简短寒暄也要概括，并保留 previousSummary 中的重要事实），各自不超过 {limit} 字。请重新只输出 JSON 对象。",
                $"上次輸出的欄位為空（summary={recap.Length}字，diary={diary.Length}字）。\"summary\" 與 \"diary\" 都必須是非空字串（即使只是簡短寒暄也要概括，並保留 previousSummary 中的重要事實），各自不超過 {limit} 字。請重新只輸出 JSON 物件。",
                $"Your previous output had an empty field (summary={recap.Length} chars, diary={diary.Length} chars). Both \"summary\" and \"diary\" must be non-empty strings (summarize even brief greetings and keep existing facts from previousSummary), each at most {limit} characters. Output ONLY the corrected JSON object.");
            return false;
        }
        if (recap.Length > limit || diary.Length > limit)
        {
            onlyOverLimit = true;
            error = $"日记或提要超过长度限制（summary={recap.Length}/{limit}, diary={diary.Length}/{limit}）。";
            int target = Math.Max(1, (int)(limit * (nextAttempt == 1 ? 0.85 : 0.70)));
            repairFeedback = PickLang(
                $"上次输出超出字符上限（summary={recap.Length}/{limit}，diary={diary.Length}/{limit}）。请精简旧细节与重复表述，重写为纯 JSON 对象，确保 \"summary\" 和 \"diary\" 均非空，建议控制在 {target} 字以内且严格不超过 {limit} 字。",
                $"上次輸出超出字元上限（summary={recap.Length}/{limit}，diary={diary.Length}/{limit}）。請精簡舊細節與重複表述，重寫為純 JSON 物件，確保 \"summary\" 與 \"diary\" 均非空，建議控制在 {target} 字以內且嚴格不超過 {limit} 字。",
                $"Your previous output exceeded the character limit (summary={recap.Length}/{limit}, diary={diary.Length}/{limit}). Condense older or redundant details and rewrite as a raw JSON object so both \"summary\" and \"diary\" are non-empty, targeting under {target} characters and strictly at most {limit} characters each.");
            return false;
        }
        error = "";
        repairFeedback = "";
        return true;
    }

    private bool PublishSummaryBatch(List<Dialogue> entries, ConversationSummary? previous,
        string input, string instruction, int limit, AIAPIAsk summarize)
    {
        // No conversation lock during network IO. Readers keep using the previous recap and tail.
        var messages = new List<ChatMessage> { new("user", input) };
        string recap = "", diary = "";
        const int maxAttempts = 3;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            var result = summarize(instruction, messages, []);
            if (!result.Completed || result.ToolCalls.Count > 0)
                throw new InvalidDataException("日记整理未完整返回。");
            if (TryParseSummaryOutput(result.Reply, limit, attempt + 1, out recap, out diary, out string error, out string repairFeedback, out bool onlyOverLimit))
                break;
            if (attempt + 1 == maxAttempts)
                throw new InvalidDataException(error);

            var nextMessages = new List<ChatMessage>(messages)
            {
                new("assistant", result.Reply),
                new("user", repairFeedback)
            };
            if (RequestCharacterLimit > 0 && instruction.Length + nextMessages.Sum(m => (long)m.Content.Length) > RequestCharacterLimit)
            {
                if (onlyOverLimit)
                {
                    string draft = JsonConvert.SerializeObject(new { summary = recap, diary });
                    nextMessages = [new("user", draft + "\n\n" + repairFeedback)];
                }
                else
                {
                    nextMessages = [new("user", input + "\n\n" + repairFeedback)];
                }
                if (instruction.Length + nextMessages.Sum(m => (long)m.Content.Length) > RequestCharacterLimit)
                    throw new InvalidDataException(error);
            }
            messages = nextMessages;
        }
        lock (turnGate)
        {
            // Publish recap, diary and boundary together. New turns appended during IO are retained.
            if (GetSummary() != previous ||
                !GetUncompressedHistory(previous).Take(entries.Count).SequenceEqual(entries) ||
                entries.Any(x => !CanSummarize(x)) || input != SummaryInput(previous, entries)) return false;
            if (previous != null) Summaries.Remove(previous);
            var nextSummary = new ConversationSummary { Text = recap, ThroughDialogueId = entries[^1].DialogueId };
            var nextDiary = new DiaryEntry(diary)
            {
                SourceDialogueIds = entries.Select(x => x.DialogueId).ToList(),
                SourceTurns = entries.Where(x => x.Turn != null).Select(x => x.Turn!.TurnId).ToList()
            };
            Summaries.Add(nextSummary);
            DiaryEntries.Add(nextDiary);
            foreach (var entry in entries) entry.IsActive = false;
            OnSummaryPublished?.Invoke(previous, entries, nextSummary, nextDiary);
            Checkpoint?.Invoke();
            return true;
        }
    }
}
