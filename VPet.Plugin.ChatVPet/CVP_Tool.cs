using ChatVPet.ChatProcess;
using LinePutScript.Localization.WPF;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace VPet.Plugin.ChatVPet;

public partial class CVPPlugin
{
    private ModelApiClient? chatApi, toolApi, embeddingApi, rerankApi, searchApi;
    private string activeSearchMode = "";
    public long ChatTokens, ToolTokens, SummaryTokens;
    public long ChatPromptTokens, ChatCachedTokens;
    public bool HasChatCacheUsage;
    public Action<string, ModelApiTrace>? TraceApi;

    public void ConfigureModels()
    {
        var config = OpenAIConfig!;
        chatApi?.Dispose(); toolApi?.Dispose(); embeddingApi?.Dispose(); rerankApi?.Dispose(); searchApi?.Dispose();
        chatApi = string.IsNullOrWhiteSpace(config.ApiUrl) ? null : new ModelApiClient(config.ApiUrl, config.Model, config.ApiKey, 90, config.WebProxy) { UseResponsesApi = config.UseResponsesApi };
        toolApi = string.IsNullOrWhiteSpace(config.ToolApiUrl) ? null : new ModelApiClient(config.ToolApiUrl, config.ToolModel, config.ToolApiKey, 60, config.WebProxy);
        embeddingApi = string.IsNullOrWhiteSpace(config.EmbeddingApiUrl) ? null : new ModelApiClient(config.EmbeddingApiUrl, config.EmbeddingModel, config.EmbeddingApiKey, config.RetrievalTimeoutSeconds, config.WebProxy);
        rerankApi = !config.RerankEnabled || string.IsNullOrWhiteSpace(config.RerankApiUrl) ? null : new ModelApiClient(config.RerankApiUrl, config.RerankModel, config.RerankApiKey, config.RetrievalTimeoutSeconds, config.WebProxy);
        bool customSearchUrl = !string.IsNullOrWhiteSpace(config.WebSearchApiUrl);
        string searchUrl = customSearchUrl ? config.WebSearchApiUrl : config.ToolApiUrl;
        activeSearchMode = ModelApiClient.ResolveSearchMode(config.WebSearchMode, searchUrl);
        if (activeSearchMode == "searxng" && !customSearchUrl) activeSearchMode = "";
        string searchKey = !string.IsNullOrWhiteSpace(config.WebSearchApiKey) ? config.WebSearchApiKey : (customSearchUrl || activeSearchMode == "searxng" ? "" : config.ToolApiKey);
        string searchModel = !string.IsNullOrWhiteSpace(config.WebSearchModel) ? config.WebSearchModel : config.ToolModel;
        searchApi = activeSearchMode.Length == 0 || string.IsNullOrWhiteSpace(searchUrl) ? null : new ModelApiClient(searchUrl, searchModel, searchKey, Math.Max(config.RetrievalTimeoutSeconds, 30), config.WebProxy);
        if (chatApi != null) chatApi.Trace = trace => TraceApi?.Invoke("chat", trace);
        if (toolApi != null) toolApi.Trace = trace => TraceApi?.Invoke("operations", trace);
        if (embeddingApi != null) embeddingApi.Trace = trace => TraceApi?.Invoke("embedding", trace);
        if (rerankApi != null) rerankApi.Trace = trace => TraceApi?.Invoke("rerank", trace);
        if (searchApi != null) searchApi.Trace = trace => TraceApi?.Invoke("search", trace);
        var process = VPetChatProcess;
        process.SystemDescription = RenderSystemPrompt(config.UseChatVPetPrompt);
        process.AIAPIAskFunction = OpenAIAsk;
        process.ToolAPIAskFunction = toolApi == null ? null : (system, messages, tools) =>
        {
            var result = toolApi.Chat(system, messages, tools, 0.2, config.MaxTokens);
            ToolTokens += result.Tokens;
            return result;
        };
        process.SummaryAPIAskFunction = toolApi == null ? null : (system, messages, tools) =>
        {
            var result = toolApi.Chat(system, messages, tools, 0.2, OpenAIChatConfig.SummaryMaxTokens);
            SummaryTokens += result.Tokens;
            return result;
        };
        process.AIAPIEmbeddingFunction = embeddingApi == null ? null : embeddingApi.Embed;
        process.AIAPIRerankFunction = rerankApi == null ? null : rerankApi.Rerank;
        var activeSearchApi = searchApi;
        string mode = activeSearchMode;
        process.WebSearchFunction = activeSearchApi == null ? null : (original, query, count) =>
        {
            long before = activeSearchApi.Tokens;
            string text = activeSearchApi.WebSearch(mode, query, count, original);
            ToolTokens += activeSearchApi.Tokens - before;
            return text.Length > 0
                ? new HostReceipt { Status = "observed", Facts = text }
                : new HostReceipt { Status = "not_found", Facts = "未检索到相关网页信息。" };
        };
        process.Retrieval.EmbeddingIdentity = config.EmbeddingApiUrl + "|" + config.EmbeddingModel + "|" + config.EmbeddingVersion;
        process.Retrieval.RerankIdentity = config.RerankApiUrl + "|" + config.RerankModel + "|" + config.RerankVersion;
        process.Retrieval.QueryInstruction = config.EmbeddingInstruction;
        process.Retrieval.Clear();
        process.MaxHistoryCount = MaxHistoryCount;
        process.MaxKnowledgeCount = MaxKnowledgeCount;
        process.MaxToolCount = Math.Max(1, MaxToolCount);
        process.MaxToolRecallCount = MaxRecallCount;
        process.MaxHistoryBeforeCompress = MaxHistoryBeforeCompress;
        process.DiaryKeepRecentCount = Math.Max(1, DiaryKeepRecentCount);
        process.DiaryDecayRate = DiaryDecayRate;
        process.HistoryCharacterBudget = HistoryCharacterBudget;
        process.SummaryCharacterLimit = SummaryCharacterLimit;
        process.RequestCharacterLimit = RequestCharacterLimit;
        process.RecallMemoryLimit = Math.Clamp(RecallMemoryLimit, (int)Math.Ceiling(process.MemoryLimit * 1.5), 100);
    }

    public VPetChatProcess.AIAPIAskResult OpenAIAsk(string system, IReadOnlyList<ChatMessage> messages, List<ToolUse> tools)
    {
        if (chatApi == null) throw new InvalidOperationException("请先配置聊天 API。".Translate());
        var cfg = OpenAIConfig!;
        var result = chatApi.Chat(system, messages, tools, cfg.Temperature, cfg.MaxTokens,
            frequencyPenalty: cfg.EffectiveFrequencyPenalty,
            repetitionPenalty: cfg.EffectiveRepetitionPenalty,
            topP: cfg.EffectiveTopP);
        int tokens = (int)result.Tokens;
        ChatTokens += tokens; TotalTokensUsage += tokens;
        if (result.CachedTokens.HasValue && result.PromptTokens.HasValue)
        {
            HasChatCacheUsage = true;
            ChatPromptTokens += result.PromptTokens.Value;
            ChatCachedTokens += result.CachedTokens.Value;
        }
        return result;
    }

    internal ModelApiClient? ResolveVisionApi(out bool usingChatModel)
    {
        if (OpenAIConfig?.UseChatVPetVision != false && chatApi != null)
        {
            usingChatModel = true;
            return chatApi;
        }
        usingChatModel = false;
        return toolApi;
    }

    internal string RunVisionObserve(string question, byte[] image, string mediaType)
    {
        var visionApi = ResolveVisionApi(out bool usingChatModel)
            ?? throw new InvalidOperationException(OpenAIConfig?.UseChatVPetVision != false
                ? "未配置聊天或视觉操作 API，无法读取图片。".Translate()
                : "未配置视觉操作 API，无法读取图片。".Translate());

        string ObserveWith(ModelApiClient client, bool isChatModel)
        {
            long before = client.Tokens;
            string observation = client.Observe(question, image, mediaType, CurrentLanguage,
                frequencyPenalty: isChatModel ? OpenAIConfig?.EffectiveFrequencyPenalty : null,
                repetitionPenalty: isChatModel ? OpenAIConfig?.EffectiveRepetitionPenalty : null);
            long used = client.Tokens - before;
            if (used > 0)
            {
                if (isChatModel) { ChatTokens += used; TotalTokensUsage += (int)used; }
                else ToolTokens += used;
            }
            return observation;
        }

        if (usingChatModel && toolApi != null && !ReferenceEquals(visionApi, toolApi))
        {
            try
            {
                return ObserveWith(visionApi, true);
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or TaskCanceledException)
            {
                return ObserveWith(toolApi, false);
            }
        }
        return ObserveWith(visionApi, usingChatModel);
    }

    public string ObserveAttachedImage(string question, byte[] image)
    {
        if (ResolveVisionApi(out _) == null)
            return OpenAIConfig?.UseChatVPetVision != false ? "未配置聊天或视觉操作 API，无法读取图片。".Translate() : "未配置视觉操作 API，无法读取图片。".Translate();
        try { return RunVisionObserve(question, image, image.Length > 2 && image[0] == 0xff && image[1] == 0xd8 ? "image/jpeg" : "image/png"); }
        catch (Exception) { return "图片识别服务不可用，未能读取图中内容。".Translate(); }
    }

    public string TestRetrievalApis()
    {
        if (embeddingApi == null || rerankApi == null) return "请填写并启用向量和重排端点。".Translate();
        var vectors = embeddingApi.Embed(["停一下工作", "结束活动"]);
        var scores = rerankApi.Rerank("停一下工作", ["结束活动", "开始工作", "购买面包"]);
        if (scores[0] <= scores[1] || scores[0] <= scores[2])
            throw new InvalidOperationException("重排返回的原候选索引或排序不符合试题预期，请检查评分接口。".Translate());
        return "向量: {0} 条，{1} 维。重排: 结束活动 > 其他候选，分数 {2}。".Translate(vectors.Length, vectors[0].Length, string.Join(", ", scores.Select(x => x.ToString("F3"))));
    }

    public string TestWebSearchApi()
    {
        if (searchApi == null || activeSearchMode.Length == 0)
            return "联网搜索未启用或未识别到可用端点（请检查模式与 URL 后先保存设置）。".Translate();
        string result = searchApi.WebSearch(activeSearchMode, "VPet 虚拟桌宠模拟器", 3);
        if (result.Length == 0) return "模式 {0} 请求成功，但未返回结果。".Translate(activeSearchMode);
        string preview = result.Length > 180 ? result[..180] + "…" : result;
        return "模式 {0} 可用：\n{1}".Translate(activeSearchMode, preview);
    }
}
