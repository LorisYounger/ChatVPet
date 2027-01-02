namespace VPet.Plugin.ChatVPet
{
    public class OpenAIChatConfig
    {
        public const int SummaryMaxTokens = 8192;
        public string ApiKey { get; set; } = "";
        public string ApiUrl { get; set; } = "";
        public string EmbeddingApiUrl { get; set; } = "";
        public string EmbeddingModel { get; set; } = "Qwen/Qwen3-Embedding-0.6B";
        public string EmbeddingApiKey { get; set; } = "";
        public string EmbeddingVersion { get; set; } = "";
        public string EmbeddingInstruction { get; set; } = "Given a conversation, retrieve relevant knowledge, memories and game tools.";
        public string RerankApiUrl { get; set; } = "";
        public string RerankApiKey { get; set; } = "";
        public string RerankModel { get; set; } = "Qwen/Qwen3-Reranker-0.6B";
        public string RerankVersion { get; set; } = "";
        public bool RerankEnabled { get; set; } = true;
        public int RetrievalTimeoutSeconds { get; set; } = 20;
        public string ToolApiUrl { get; set; } = "";
        public string ToolApiKey { get; set; } = "";
        public string ToolModel { get; set; } = "";
        public string WebSearchMode { get; set; } = "auto";
        public string WebSearchApiUrl { get; set; } = "";
        public string WebSearchApiKey { get; set; } = "";
        public string WebSearchModel { get; set; } = "";
        public bool ScreenshotEnabled { get; set; }
        public string ScreenshotScope { get; set; } = "pet";
        public bool UseChatVPetVision { get; set; } = true;
        public bool AllowQuit { get; set; } = true;

        public string WebProxy { get; set; } = "";
        public string Model { get; set; } = "";
        public bool UseChatVPetPrompt { get; set; }
        public bool UseResponsesApi { get; set; }
        public double Temperature { get; set; } = 0.7;
        public double? TopP { get; set; }
        public double? FrequencyPenalty { get; set; }
        public double? RepetitionPenalty { get; set; }
        public int MaxTokens { get; set; } = 8192;

        [Newtonsoft.Json.JsonIgnore]
        public double? EffectiveTopP => TopP ?? (UseChatVPetPrompt && Temperature > 0 ? 0.9 : null);
        [Newtonsoft.Json.JsonIgnore]
        public double? EffectiveFrequencyPenalty => FrequencyPenalty ?? (UseChatVPetPrompt ? 0.2 : null);
        [Newtonsoft.Json.JsonIgnore]
        public double? EffectiveRepetitionPenalty => RepetitionPenalty ?? (UseChatVPetPrompt ? 1.08 : null);
    }
}
