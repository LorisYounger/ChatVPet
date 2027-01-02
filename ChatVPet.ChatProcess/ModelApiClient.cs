using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Net.Http.Headers;
using System.Text;
using System.Diagnostics;

namespace ChatVPet.ChatProcess;

/// <summary>Explicit HTTP contracts: OpenAI chat/embeddings and indexed rerank scores.</summary>
public sealed class ModelApiClient : IDisposable
{
    private readonly HttpClient http;
    private readonly string url;
    private readonly string model;
    public long Tokens { get; private set; }
    public long PromptTokens { get; private set; }
    public long CompletionTokens { get; private set; }
    public long CachedTokens { get; private set; }
    public long Requests { get; private set; }
    public bool UseResponsesApi { get; set; }
    public Action<ModelApiTrace>? Trace { get; set; }

    public ModelApiClient(string url, string model, string key, int timeoutSeconds = 60, string proxy = "")
    {
        this.url = url.TrimEnd('/'); this.model = model;
        var handler = new HttpClientHandler();
        if (proxy.Length > 0) { handler.Proxy = new System.Net.WebProxy(proxy); handler.UseProxy = true; }
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(timeoutSeconds) };
        if (key.Length > 0) http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
    }

    private JObject Send(HttpMethod method, string path, object? body)
    {
        var trace = Trace == null ? null : new ModelApiTrace { Endpoint = url + path, Model = model, Request = body == null ? new() : JObject.FromObject(body) };
        if (trace != null) Trace?.Invoke(trace);
        var timer = trace == null ? null : Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(method, url + path);
            if (body != null)
                request.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");
            Requests++;
            using var response = http.SendAsync(request).GetAwaiter().GetResult();
            string raw = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (trace != null) { trace.StatusCode = (int)response.StatusCode; trace.Response = raw; }
            response.EnsureSuccessStatusCode();
            var result = JObject.Parse(raw);
            if (result["usage"] is JObject usageObj)
            {
                long prompt = usageObj["prompt_tokens"]?.Value<long?>() ?? usageObj["input_tokens"]?.Value<long?>() ?? 0;
                long completion = usageObj["completion_tokens"]?.Value<long?>() ?? usageObj["output_tokens"]?.Value<long?>() ?? 0;
                long total = usageObj["total_tokens"]?.Value<long?>() ?? (prompt + completion);
                if (completion == 0 && total > prompt) completion = total - prompt;
                long cached = ExtractCachedTokens(result, total, prompt);
                Tokens += total;
                PromptTokens += prompt;
                CompletionTokens += completion;
                CachedTokens += cached;
            }
            return result;
        }
        catch (Exception ex) { if (trace != null) trace.Error = ex.Message; throw; }
        finally
        {
            if (trace != null)
            {
                trace.Finished = true; trace.Milliseconds = timer!.Elapsed.TotalMilliseconds;
                Trace?.Invoke(trace);
            }
        }
    }

    private JObject Post(string path, object body) => Send(HttpMethod.Post, path, body);

    private static void ApplyReasoningEffort(JObject body, string? reasoningEffort)
    {
        if (string.IsNullOrWhiteSpace(reasoningEffort)) return;
        string effort = reasoningEffort.Trim().ToLowerInvariant();
        if (effort is "none" or "disabled" or "off")
            body["thinking"] = new JObject { ["type"] = "disabled" };
        else if (effort is "low" or "medium" or "high")
        {
            body["thinking"] = new JObject { ["type"] = "enabled" };
            body["reasoning_effort"] = effort;
        }
    }

    public VPetChatProcess.AIAPIAskResult Chat(string system, IReadOnlyList<ChatMessage> messages, List<ToolUse> tools,
        double temperature = 1, int maxTokens = 8192, int? seed = null, string? reasoningEffort = null,
        double? frequencyPenalty = null, double? presencePenalty = null, double? repetitionPenalty = null,
        double? topP = null)
    {
        if (UseResponsesApi && tools.Count == 0)
            return ChatViaResponses(system, messages, temperature, maxTokens, seed, frequencyPenalty, presencePenalty, repetitionPenalty, topP);
        var wire = messages.Prepend(new ChatMessage("system", system)).Select(m => new { role = m.Role, content = m.Content });
        var body = new JObject { ["model"] = model, ["messages"] = JArray.FromObject(wire), ["temperature"] = temperature, ["max_tokens"] = maxTokens };
        if (seed.HasValue) body["seed"] = seed.Value;
        if (topP.HasValue) body["top_p"] = topP.Value;
        if (frequencyPenalty.HasValue) body["frequency_penalty"] = frequencyPenalty.Value;
        if (presencePenalty.HasValue) body["presence_penalty"] = presencePenalty.Value;
        if (repetitionPenalty.HasValue) body["repetition_penalty"] = repetitionPenalty.Value;
        ApplyReasoningEffort(body, reasoningEffort);
        if (tools.Count > 0)
            body["tools"] = JArray.FromObject(tools.Select(x => new { type = "function", function = new { name = x.Code, description = x.Descriptive, parameters = x.Parameters } }));
        var response = Post("/chat/completions", body);
        var choice = response["choices"]?[0] ?? throw new InvalidDataException("Chat response has no choice.");
        var usage = response["usage"] as JObject;
        long totalTokens = usage?["total_tokens"]?.Value<long?>() ?? 0;
        long? promptTokens = usage?["prompt_tokens"]?.Value<long?>();
        long? cachedTokens = TryExtractRawCachedTokens(response, out long rawCached)
            ? ClampCachedTokens(rawCached, totalTokens, promptTokens ?? 0)
            : null;
        var result = new VPetChatProcess.AIAPIAskResult
        {
            Reply = choice["message"]?["content"]?.Value<string>() ?? "",
            Completed = choice["finish_reason"]?.Value<string>() is "stop" or "tool_calls",
            Tokens = totalTokens,
            PromptTokens = promptTokens,
            CachedTokens = cachedTokens
        };
        foreach (var call in choice["message"]?["tool_calls"] ?? new JArray())
        {
            var function = call["function"]!;
            var args = JObject.Parse(function["arguments"]!.Value<string>()!);
            result.ToolCalls.Add(new ToolCallResult
            {
                Code = function["name"]!.Value<string>()!, StepId = call["id"]?.Value<string>() ?? "",
                Args = args.Properties().ToDictionary(x => x.Name, x => x.Value.Type == JTokenType.String ? x.Value.Value<string>()! : JsonConvert.SerializeObject(x.Value, Formatting.None))
            });
        }
        return result;
    }

    private VPetChatProcess.AIAPIAskResult ChatViaResponses(string system, IReadOnlyList<ChatMessage> messages,
        double temperature, int maxTokens, int? seed, double? frequencyPenalty, double? presencePenalty,
        double? repetitionPenalty, double? topP)
    {
        var input = messages.Select(m => new { role = m.Role, content = m.Content });
        var body = new JObject
        {
            ["model"] = model,
            ["instructions"] = system,
            ["input"] = JArray.FromObject(input),
            ["temperature"] = temperature,
            ["max_output_tokens"] = maxTokens,
            ["store"] = false
        };
        if (seed.HasValue) body["seed"] = seed.Value;
        if (topP.HasValue) body["top_p"] = topP.Value;
        if (frequencyPenalty.HasValue) body["frequency_penalty"] = frequencyPenalty.Value;
        if (presencePenalty.HasValue) body["presence_penalty"] = presencePenalty.Value;
        if (repetitionPenalty.HasValue) body["repetition_penalty"] = repetitionPenalty.Value;
        var response = Post("/responses", body);
        string reply = ExtractResponsesOutputText(response);
        string? status = response["status"]?.Value<string>();
        var usage = response["usage"] as JObject;
        long? promptTokens = usage?["input_tokens"]?.Value<long?>() ?? usage?["prompt_tokens"]?.Value<long?>();
        long outputTokens = usage?["output_tokens"]?.Value<long?>() ?? usage?["completion_tokens"]?.Value<long?>() ?? 0;
        long totalTokens = usage?["total_tokens"]?.Value<long?>() ?? ((promptTokens ?? 0) + outputTokens);
        long? cachedTokens = TryExtractRawCachedTokens(response, out long rawCached)
            ? ClampCachedTokens(rawCached, totalTokens, promptTokens ?? 0)
            : null;
        return new VPetChatProcess.AIAPIAskResult
        {
            Reply = reply,
            Completed = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase),
            Tokens = totalTokens,
            PromptTokens = promptTokens,
            CachedTokens = cachedTokens
        };
    }

    public static string ExtractResponsesOutputText(JObject response)
    {
        var texts = new List<string>();
        if (response["output"] is JArray output)
        {
            foreach (var item in output)
            {
                if (item["content"] is not JArray contents) continue;
                foreach (var part in contents)
                {
                    if (part["type"]?.Value<string>() is "output_text" or "text"
                        && part["text"]?.Value<string>() is { Length: > 0 } text)
                        texts.Add(text);
                }
            }
        }
        if (texts.Count > 0) return string.Join("\n", texts);
        return response["output_text"]?.Value<string>() ?? "";
    }

    public float[][] Embed(IEnumerable<string> inputs)
    {
        var texts = inputs.ToArray();
        var response = Post("/embeddings", new { model, input = texts, encoding_format = "float" });
        return ReadEmbeddings(response, texts.Length);
    }

    public static float[][] ReadEmbeddings(JObject response, int count)
    {
        var data = response["data"] as JArray ?? throw new InvalidDataException("Embedding response has no data.");
        if (data.Count != count) throw new InvalidDataException("Embedding count mismatch.");
        var vectors = new float[count][];
        foreach (var item in data)
        {
            int index = item["index"]!.Value<int>();
            if (index < 0 || index >= count || vectors[index] != null) throw new InvalidDataException("Invalid embedding index.");
            vectors[index] = item["embedding"]!.ToObject<float[]>()!;
        }
        if (vectors.Any(v => v.Length == 0 || v.Length != vectors[0].Length || v.Any(x => !float.IsFinite(x))))
            throw new InvalidDataException("Invalid embedding dimensions or values.");
        return vectors;
    }

    // URL is the complete scoring endpoint. Higher relevance_score in [0,1] is better.
    public float[] Rerank(string query, List<string> documents)
    {
        var response = Post("", new { model, query, documents, top_n = documents.Count, return_documents = false });
        return ReadRerank(response, documents.Count);
    }

    public static float[] ReadRerank(JObject response, int count)
    {
        var results = response["results"] as JArray ?? throw new InvalidDataException("Rerank requires results with index and relevance_score.");
        if (results.Count != count) throw new InvalidDataException("Rerank must score every input document.");
        var scores = Enumerable.Repeat(float.NaN, count).ToArray();
        foreach (var result in results)
        {
            int index = result["index"]!.Value<int>();
            float score = result["relevance_score"]!.Value<float>();
            if (index < 0 || index >= scores.Length || !float.IsNaN(scores[index]) || !float.IsFinite(score) || score < 0 || score > 1)
                throw new InvalidDataException("Invalid rerank index or relevance_score.");
            scores[index] = score;
        }
        return scores;
    }

    public string Observe(string question, byte[] image, string mediaType, string? language = null, string? reasoningEffort = null,
        string? context = null, int maxTokens = 8192, double? frequencyPenalty = null, double? repetitionPenalty = null)
    {
        if (UseResponsesApi)
            return ObserveViaResponses(question, image, mediaType, language, context, maxTokens, frequencyPenalty, repetitionPenalty);
        var body = new JObject
        {
            ["model"] = model,
            ["max_tokens"] = maxTokens,
            ["messages"] = JArray.FromObject(new object[]
            {
                new { role = "system", content = ChatProtocol.ObservationSystemPrompt(language, context) },
                new { role = "user", content = new object[] { new { type = "text", text = question },
                    new { type = "image_url", image_url = new { url = $"data:{mediaType};base64,{Convert.ToBase64String(image)}" } } } }
            })
        };
        if (frequencyPenalty.HasValue) body["frequency_penalty"] = frequencyPenalty.Value;
        if (repetitionPenalty.HasValue) body["repetition_penalty"] = repetitionPenalty.Value;
        ApplyReasoningEffort(body, reasoningEffort);
        var response = Post("/chat/completions", body);
        var choice = response["choices"]?[0];
        string? finishReason = choice?["finish_reason"]?.Value<string>();
        string? observation = choice?["message"]?["content"]?.Value<string>()?.Trim();
        if (string.IsNullOrWhiteSpace(observation))
            throw new InvalidDataException(finishReason == "stop" ? "视觉服务返回空观察。" : "图片观察未完整返回，请重试。");
        if (finishReason is not ("stop" or "length"))
            throw new InvalidDataException("图片观察未完整返回，请重试。");
        return observation;
    }

    private string ObserveViaResponses(string question, byte[] image, string mediaType, string? language,
        string? context, int maxTokens, double? frequencyPenalty, double? repetitionPenalty)
    {
        var body = new JObject
        {
            ["model"] = model,
            ["instructions"] = ChatProtocol.ObservationSystemPrompt(language, context),
            ["max_output_tokens"] = maxTokens,
            ["store"] = false,
            ["input"] = JArray.FromObject(new object[]
            {
                new
                {
                    role = "user",
                    content = new object[]
                    {
                        new { type = "input_text", text = question },
                        new { type = "input_image", image_url = $"data:{mediaType};base64,{Convert.ToBase64String(image)}" }
                    }
                }
            })
        };
        if (frequencyPenalty.HasValue) body["frequency_penalty"] = frequencyPenalty.Value;
        if (repetitionPenalty.HasValue) body["repetition_penalty"] = repetitionPenalty.Value;
        var response = Post("/responses", body);
        string? status = response["status"]?.Value<string>();
        string observation = ExtractResponsesOutputText(response).Trim();
        if (string.IsNullOrWhiteSpace(observation))
            throw new InvalidDataException(string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)
                ? "视觉服务返回空观察。" : "图片观察未完整返回，请重试。");
        if (status is not ("completed" or "incomplete"))
            throw new InvalidDataException("图片观察未完整返回，请重试。");
        return observation;
    }

    public static string ResolveSearchMode(string? mode, string? url)
    {
        string normalized = (mode ?? "").Trim().ToLowerInvariant();
        if (normalized is "" or "off" or "none") return "";
        if (normalized is "deepseek" or "openai_responses" or "searxng") return normalized;
        if (normalized == "auto" && !string.IsNullOrWhiteSpace(url))
        {
            if (url.Contains("deepseek.com", StringComparison.OrdinalIgnoreCase)) return "deepseek";
            if (url.Contains("openai.com", StringComparison.OrdinalIgnoreCase)) return "openai_responses";
        }
        return "";
    }

    public string WebSearch(string mode, string query, int count = 5, string? oriQuestion = null)
    {
        string resolved = ResolveSearchMode(mode, url);
        if (resolved.Length == 0) throw new InvalidOperationException("未配置有效的联网搜索模式: " + mode);
        query = query.Trim();
        count = Math.Clamp(count, 1, 10);
        if (resolved == "deepseek")
        {
            string searchPath = url.EndsWith("/v1", StringComparison.OrdinalIgnoreCase) ? "/tools/search" : "/v1/tools/search";
            var body = new JObject
            {
                ["query"] = query.Length > 128 ? query[..128] : query,
                ["count"] = count,
                ["need_content"] = false
            };
            if (!string.IsNullOrWhiteSpace(oriQuestion))
            {
                string oq = oriQuestion.Trim();
                body["ori_question"] = oq.Length > 128 ? oq[..128] : oq;
            }
            var response = Post(searchPath, body);
            return FormatSearchItems(response["results"] as JArray, count, "summary", "snippet");
        }
        if (resolved == "openai_responses")
        {
            var response = Post("/responses", new
            {
                model,
                instructions = "联网检索并简洁汇总与问题直接相关的事实和数据，按查到的内容直接作答。",
                input = string.IsNullOrWhiteSpace(oriQuestion) ? query : $"问题：{oriQuestion.Trim()}\n搜索关键词：{query}",
                tools = new object[] { new { type = "web_search" } },
                max_output_tokens = 8192
            });
            var texts = new List<string>();
            var sources = new List<string>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (response["output"] is JArray output)
            {
                foreach (var item in output)
                {
                    if (item["content"] is not JArray contents) continue;
                    foreach (var part in contents)
                    {
                        if (part["type"]?.Value<string>() != "output_text") continue;
                        string text = part["text"]?.Value<string>()?.Trim() ?? "";
                        if (text.Length > 0) texts.Add(text);
                        if (part["annotations"] is not JArray annotations) continue;
                        foreach (var ann in annotations)
                        {
                            if (ann["type"]?.Value<string>() != "url_citation") continue;
                            string? citationUrl = ann["url"]?.Value<string>()?.Trim();
                            if (string.IsNullOrEmpty(citationUrl) || !seenUrls.Add(citationUrl)) continue;
                            string title = ann["title"]?.Value<string>()?.Trim() ?? "";
                            sources.Add(title.Length > 0 ? $"{title} ({citationUrl})" : citationUrl);
                            if (sources.Count >= count) break;
                        }
                    }
                }
            }
            string summary = texts.Count > 0 ? string.Join("\n", texts) : response["output_text"]?.Value<string>()?.Trim() ?? "";
            if (summary.Length == 0) return "";
            return sources.Count > 0 ? summary + "\n来源: " + string.Join("; ", sources) : summary;
        }
        string searxPath = (url.EndsWith("/search", StringComparison.OrdinalIgnoreCase) ? "" : "/search")
            + $"?q={Uri.EscapeDataString(query)}&format=json";
        var searxResponse = Send(HttpMethod.Get, searxPath, null);
        return FormatSearchItems(searxResponse["results"] as JArray, count, "content", "snippet");
    }

    private static string FormatSearchItems(JArray? results, int count, string primaryField, string fallbackField)
    {
        if (results == null || results.Count == 0) return "";
        var lines = new List<string>();
        foreach (var item in results.Take(count))
        {
            string title = item["title"]?.Value<string>()?.Trim() ?? "";
            string body = item[primaryField]?.Value<string>()?.Trim() ?? "";
            if (body.Length == 0) body = item[fallbackField]?.Value<string>()?.Trim() ?? "";
            if (body.Length > 350) body = body[..350] + "…";
            string link = item["url"]?.Value<string>()?.Trim() ?? "";
            if (title.Length == 0 && body.Length == 0) continue;
            var parts = new List<string>();
            if (title.Length > 0) parts.Add($"{lines.Count + 1}. {title}");
            if (body.Length > 0) parts.Add(body);
            if (link.Length > 0) parts.Add("来源: " + link);
            lines.Add(string.Join("\n", parts));
        }
        return string.Join("\n\n", lines);
    }

    public static long ExtractCachedTokens(JObject response, long totalTokens, long promptTokens) =>
        TryExtractRawCachedTokens(response, out long raw) ? ClampCachedTokens(raw, totalTokens, promptTokens) : 0;

    private static bool TryExtractRawCachedTokens(JObject response, out long cachedTokens)
    {
        var usage = response["usage"] as JObject;
        long? raw = (usage?["prompt_tokens_details"] as JObject)?["cached_tokens"]?.Value<long?>()
            ?? (usage?["input_tokens_details"] as JObject)?["cached_tokens"]?.Value<long?>()
            ?? usage?["prompt_cache_hit_tokens"]?.Value<long?>()
            ?? (response["timings"] as JObject)?["cache_n"]?.Value<long?>();
        if (raw.HasValue)
        {
            cachedTokens = raw.Value;
            return true;
        }
        cachedTokens = 0;
        return false;
    }

    private static long ClampCachedTokens(long rawCached, long totalTokens, long promptTokens)
    {
        if (rawCached <= 0) return 0;
        long cap = promptTokens > 0 ? Math.Min(totalTokens, promptTokens) : totalTokens;
        return cap > 0 ? Math.Min(rawCached, cap) : 0;
    }

    public void Dispose() => http.Dispose();
}

/// <summary>Diagnostic HTTP payloads; authorization headers are never included.</summary>
public sealed class ModelApiTrace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Endpoint { get; set; } = "";
    public string Model { get; set; } = "";
    public JObject Request { get; set; } = new();
    public string Response { get; set; } = "";
    public string Error { get; set; } = "";
    public int StatusCode { get; set; }
    public bool Finished { get; set; }
    public double Milliseconds { get; set; }
}
