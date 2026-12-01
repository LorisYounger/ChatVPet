namespace ChatVPet.ChatProcess;

public interface IChatVPetPlugin
{
    string PluginId { get; }
    string DisplayName { get; }
    string[] Prefixes { get; }
    bool AllowNaturalRecall { get; }
    ChatPluginManifest BuildManifest(string language);
    HostReceipt ExecuteTool(string toolCode, Dictionary<string, string> args, ChatPluginTurnContext context);
}

public sealed class ChatPluginManifest
{
    public string PluginId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Instruction { get; set; } = "";
    public bool AllowNaturalRecall { get; set; } = true;
    public List<ChatPluginTool> Tools { get; set; } = [];
}

public sealed class ChatPluginTool
{
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public string[] Keywords { get; set; } = [];
    public string[] EmbeddingTexts { get; set; } = [];
    public bool ReadOnly { get; set; }
    public List<ToolUse.Arg> Args { get; set; } = [];
}

public sealed class ChatPluginTurnContext
{
    public string TurnId { get; set; } = "";
    public string OriginalText { get; set; } = "";
    public string Observation { get; set; } = "";
    public byte[]? AttachedImage { get; set; }
}

public static class ChatPluginRouting
{
    public static (string PluginId, string CleanText) Resolve(
        string text, string selectedPluginId, IEnumerable<IChatVPetPlugin> plugins, bool hasImage)
    {
        string trimmed = (text ?? "").Trim();
        var list = plugins as IList<IChatVPetPlugin> ?? plugins.ToList();

        IChatVPetPlugin? matchedPlugin = null;
        string matchedPrefix = "";
        foreach (var plugin in list)
        {
            if (string.IsNullOrWhiteSpace(plugin.PluginId) || plugin.Prefixes == null) continue;
            foreach (string rawPrefix in plugin.Prefixes)
            {
                if (string.IsNullOrEmpty(rawPrefix)) continue;
                if (!trimmed.StartsWith(rawPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                if (rawPrefix.StartsWith('/') && trimmed.Length > rawPrefix.Length)
                {
                    char next = trimmed[rawPrefix.Length];
                    if (!char.IsWhiteSpace(next) && next is not (':' or '：')) continue;
                }
                if (rawPrefix.Length > matchedPrefix.Length)
                {
                    matchedPrefix = rawPrefix;
                    matchedPlugin = plugin;
                }
            }
        }

        if (matchedPlugin != null)
        {
            string clean = trimmed[matchedPrefix.Length..].TrimStart(' ', '\t', ':', '：').Trim();
            if (clean.Length == 0 && hasImage)
                clean = "整理这张图片中的内容";
            return (matchedPlugin.PluginId, clean);
        }

        if (!string.IsNullOrWhiteSpace(selectedPluginId)
            && list.Any(p => string.Equals(p.PluginId, selectedPluginId, StringComparison.OrdinalIgnoreCase)))
        {
            string clean = trimmed.Length == 0 && hasImage ? "整理这张图片中的内容" : trimmed;
            return (selectedPluginId, clean);
        }

        return ("", text ?? "");
    }
}
