using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ChatVPet.ChatProcess
{
    /// <summary>
    /// 聊天历史记录
    /// </summary>
    public class Dialogue : Iw2vSource
    {
        public string DialogueId { get; set; } = Guid.NewGuid().ToString("N");
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public bool IsActive { get; set; } = true;
        public ChatTurn? Turn { get; set; }
        /// <summary>
        /// 问题
        /// </summary>
        public string Question { get; set; } = "";
        /// <summary>
        /// 回答
        /// </summary>
        public string Answer { get; set; } = "";

        // A failed lookup is not a correction to the player's facts or completed host actions.
        // Keep the original reply for display/history, but do not recycle it as memory evidence.
        [JsonIgnore]
        public string EffectiveAnswer => Turn?.EffectiveFinalAnswer() is { Length: > 0 } effective ? effective : Answer;

        [JsonIgnore]
        public string MemoryAnswer => Turn?.Receipts.Any(x => x.StepId == "recall" && x.Status != "observed") == true ? "" : EffectiveAnswer;

        internal IEnumerable<string> HostEvidence
        {
            get
            {
                if (Turn == null) yield break;
                if (Turn.HostEvents.Length > 0) yield return "近期互动: " + Turn.HostEvents;
                if (Turn.Observation.Length > 0 && !Turn.Receipts.Any(x => x.StepId == "provided-observation" && x.Status == "observed" && x.Facts == Turn.Observation))
                    yield return "图片观察: " + Turn.Observation;
                foreach (var receipt in Turn.Receipts.Where(x => !x.IsInternalStep))
                {
                    string ctx = receipt.ToContext();
                    yield return ctx.Length > 400 ? ctx[..400] + "…" : ctx;
                }
            }
        }
        public float ImportanceWeight_Muti { get; set; } = 2;
        public float ImportanceWeight_Plus { get; set; } = 0;


        /// <summary>
        /// 转换为消息
        /// </summary>
        private IEnumerable<(long Order, ChatMessage Message)> OrderedMessages(bool compactHistory = false)
        {
            if (Turn != null)
            {
                foreach (var message in Turn.OrderedMessages(compactHistory)) yield return message;
                yield break;
            }
            if (Question.Length > 0) yield return (0, new("user", Question));
            if (Answer.Length > 0) yield return (0, new("assistant", Answer));
        }

        public IEnumerable<ChatMessage> ToMessages(bool compactHistory = false) => OrderedMessages(compactHistory).Select(m => m.Message);

        // A receipt can arrive after another player turn. Preserve that order in future requests and exports.
        public static IEnumerable<(string TurnId, ChatMessage Message)> Timeline(IEnumerable<Dialogue> entries, bool compactHistory = false) =>
            entries.SelectMany(d => d.OrderedMessages(compactHistory).Select(m => (d.DialogueId, m.Order, m.Message)))
                .OrderBy(m => m.Order).Select(m => (m.DialogueId, m.Message));

        public Dialogue() { }
        public Dialogue(string question, string answer, double important_muit = 2, double important_plus = 0)
        {
            Question = question;
            Answer = answer;
            ImportanceWeight_Muti = (float)important_muit;
            ImportanceWeight_Plus = (float)important_plus;
        }

        [JsonIgnore]
        public IEnumerable<string> KeyWords => MemoryAnswer.Length > 0 ? [Question, MemoryAnswer] : [Question];
        /// <summary>
        /// 记忆检索文本包括玩家原话、可采用的回答和历史宿主记录。
        /// </summary>
        [JsonIgnore]
        public virtual IEnumerable<string> EmbeddingTexts => [Question, MemoryAnswer, .. HostEvidence];
    }
}
