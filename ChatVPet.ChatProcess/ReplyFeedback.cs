namespace ChatVPet.ChatProcess;

public sealed class ReplyCandidate
{
    public string Id { get; set; } = "";
    public string Author { get; set; } = "model";
    public double Temperature { get; set; } = 1;
    public int? Seed { get; set; }
    public string Parent { get; set; } = "";
    public string Direction { get; set; } = "";
    public string Raw { get; set; } = "";
    public bool Duplicate { get; set; }
}

public sealed class ReplyFeedback
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TurnId { get; set; } = "";
    // Zero identifies the initial reply. Positive revisions identify a frozen result exchange.
    public int ResultRevision { get; set; }
    public int Revision { get; set; }
    public string Target { get; set; } = "";
    public Dictionary<string,int> Votes { get; set; } = [];
    public int Vote => Votes.GetValueOrDefault(Target);
    public string Rejected { get; set; } = "";
    public bool HasSelection { get; set; }
    public string Accepted { get; set; } = "";
    public string Suggestion { get; set; } = "";
    public string ExpectedReply { get; set; } = "";
    public string ExpectedAction { get; set; } = "";
    public string StopCondition { get; set; } = "";
    public string Hypothesis { get; set; } = "";
    public string Animation { get; set; } = "";
    public bool Fallback { get; set; }
    public bool Withdrawn { get; set; }
    public List<ReplyCandidate> Candidates { get; set; } = [];

    public string Answer(ChatTurn turn, string id)
    {
        if (id.Length > 0) return Candidates.First(x => x.Id == id).Raw;
        if (ResultRevision == 0) return turn.FirstReply;
        var exchange = turn.Results.First(x => x.Revision == ResultRevision);
        return exchange.FirstReply.Length > 0 ? exchange.FirstReply : exchange.Reply;
    }
}

public partial class ChatTurn
{
    public List<ReplyFeedback> Feedback { get; set; } = [];

    public List<ChatMessage>? TrainingPrefix(int revision, out bool same, out string omission)
    {
        same = true;
        omission = "";
        if (!Allow) { omission = "本条回复未获训练授权"; return null; }

        List<ChatMessage> history;
        if (TrainingHistory != null)
        {
            history = [.. TrainingHistory];
            same &= TrainingHistory.Count == History.Count;
        }
        else
        {
            history = [.. History];
        }

        List<ChatMessage> prefix = [.. history];
        if (DirectPluginId.Length > 0 && Initial.Raw.Length == 0)
        {
            if (revision == 0) throw new InvalidOperationException("直通工具回合没有初答版本。");
        }
        else
        {
            string initialInput;
            if (TrainingInitialInput.Length > 0)
            {
                initialInput = TrainingInitialInput;
                same &= initialInput == InitialInput;
            }
            else
            {
                initialInput = InitialInput;
            }
            prefix.Add(new("user", initialInput));
            if (revision == 0) return prefix;
            prefix.Add(new("assistant", FirstReply.Length > 0 ? FirstReply : Initial.Raw));
        }
        foreach (var exchange in Results)
        {
            string trainingInput = exchange.TrainingInput.Length > 0 ? exchange.TrainingInput : exchange.Input;
            same &= exchange.Input == trainingInput;
            prefix.Add(new("user", trainingInput, true));
            if (exchange.Revision == revision && exchange.Reply.Length > 0) return prefix;
            prefix.Add(new("assistant", exchange.FirstReply.Length > 0 ? exchange.FirstReply : exchange.Reply));
        }
        throw new InvalidOperationException("找不到这个已完成的回执版本。");
    }

    public List<ChatMessage> ReplyPrefix(int revision)
    {
        List<ChatMessage> messages = [.. History];
        if (DirectPluginId.Length > 0 && Initial.Raw.Length == 0)
        {
            if (revision == 0) throw new InvalidOperationException("直通工具回合没有初答版本。");
        }
        else
        {
            messages.Add(new("user", InitialInput));
            if (revision == 0) return messages;
            messages.Add(new("assistant", EffectiveReplyRaw(0)));
        }
        foreach (var exchange in Results)
        {
            messages.Add(new("user", exchange.Input, true));
            if (exchange.Revision == revision && exchange.Reply.Length > 0) return messages;
            messages.Add(new("assistant", EffectiveReplyRaw(exchange.Revision)));
        }
        throw new InvalidOperationException("找不到这个已完成的回执版本。");
    }
}

public partial class VPetChatProcess
{
    // The caller snapshots the prefix before releasing the session and owns the model for this request.
    public ChatHeader PreviewReply(ChatTurn turn, int revision, string direction, string parent = "")
    {
        var messages = turn.ReplyPrefix(revision);
        if (!string.IsNullOrWhiteSpace(direction))
        {
            string fallback = revision == 0
                ? turn.FirstReply
                : turn.Results.First(r => r.Revision == revision) is { } ex && ex.FirstReply.Length > 0 ? ex.FirstReply : turn.Results.First(r => r.Revision == revision).Reply;
            messages.Add(new("assistant", parent.Length > 0 ? parent : fallback));
            messages.Add(new("user", ChatProtocol.RevisionRequestPrefix(turn.Language) + direction));
        }
        return GenerateReply(turn, messages, revision != 0);
    }

    public bool AdoptReply(ChatTurn turn, int version, int revision, string raw)
    {
        lock (turnGate)
        {
            var dialogue = Dialogues.FirstOrDefault(d => d.Turn == turn);
            if (dialogue == null || turn.AnswerVersion != version || !turn.OperationsFinished || turn.PendingReply)
                return false;
            if (revision == 0)
            {
                if (turn.FirstReply.Length == 0 && turn.Initial.Raw.Length == 0)
                    return false;
                if (!ChatProtocol.TryParse(raw, false, out var header))
                    return false;
                if (turn.FirstReply.Length == 0)
                    turn.FirstReply = turn.Initial.Raw;
                turn.Initial = header;
                if (turn.PendingReply)
                    turn.PresentedRevision = turn.ReceiptRevision;
                if (!turn.Results.Any(r => r.Reply.Length > 0))
                    dialogue.Answer = raw;
            }
            else
            {
                var exchange = turn.Results.FirstOrDefault(x => x.Revision == revision && x.Reply.Length > 0);
                if (exchange == null || !ChatProtocol.TryParse(raw, true, out _))
                    return false;
                if (exchange.FirstReply.Length == 0)
                    exchange.FirstReply = exchange.Reply;
                exchange.Reply = raw;
                if (ReferenceEquals(exchange, turn.Results.LastOrDefault(r => r.Reply.Length > 0)))
                    dialogue.Answer = raw;
            }
            var summary = GetSummary();
            int index = Dialogues.IndexOf(dialogue);
            if (summary != null && index >= 0)
            {
                int boundary = Dialogues.FindIndex(x => x.DialogueId == summary.ThroughDialogueId);
                if (index <= boundary)
                {
                    Summaries.Remove(summary);
                    var invalidatedIds = new HashSet<string>(StringComparer.Ordinal);
                    var invalidatedTurnIds = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i <= boundary; i++)
                    {
                        Dialogues[i].IsActive = true;
                        invalidatedIds.Add(Dialogues[i].DialogueId);
                        if (Dialogues[i].Turn != null) invalidatedTurnIds.Add(Dialogues[i].Turn!.TurnId);
                    }
                    DiaryEntries.RemoveAll(x => x.SourceDialogueIds.Any(invalidatedIds.Contains)
                        || x.SourceTurns.Any(invalidatedTurnIds.Contains));
                }
            }
            turn.AnswerVersion++;
            Retrieval.Clear();
            Checkpoint?.Invoke();
            return true;
        }
    }
}
