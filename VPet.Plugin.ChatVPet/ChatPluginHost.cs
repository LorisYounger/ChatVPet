#nullable enable
using ChatVPet.ChatProcess;
using System;
using System.Collections.Generic;
using System.Linq;
using VPet_Simulator.Windows.Interface;

namespace VPet.Plugin.ChatVPet;

internal static class ChatPluginHost
{
    public static List<IChatVPetPlugin> Discover(IMainWindow mw)
    {
        var result = new List<IChatVPetPlugin>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var plugin in mw.Plugins.OfType<IChatVPetPlugin>())
        {
            string id = (plugin.PluginId ?? "").Trim();
            if (id.Length == 0 || !seen.Add(id)) continue;
            result.Add(plugin);
        }
        return result;
    }

    public static List<ChatPluginManifest> BuildManifests(IMainWindow mw, string language)
    {
        var manifests = new List<ChatPluginManifest>();
        foreach (var plugin in Discover(mw))
        {
            try
            {
                var manifest = plugin.BuildManifest(language);
                if (manifest == null || string.IsNullOrWhiteSpace(manifest.PluginId)) continue;
                manifests.Add(manifest);
            }
            catch
            {
                // Ignore a misbehaving external plugin during manifest discovery.
            }
        }
        return manifests;
    }

    public static bool TryExecute(IMainWindow mw, string? pluginId, string toolCode, ChatTurn turn,
        Dictionary<string, string> args, byte[]? attachedImage, out HostReceipt receipt)
    {
        var plugins = Discover(mw);
        IChatVPetPlugin? target = null;
        if (!string.IsNullOrWhiteSpace(pluginId))
            target = plugins.Find(p => string.Equals(p.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));

        if (target == null)
        {
            string language = !string.IsNullOrWhiteSpace(mw.Set.Language) && !string.Equals(mw.Set.Language, "null", StringComparison.OrdinalIgnoreCase)
                ? mw.Set.Language
                : "zh-Hans";
            bool allowNaturalOnly = string.IsNullOrWhiteSpace(turn.DirectPluginId);
            foreach (var plugin in plugins)
            {
                if (allowNaturalOnly && !plugin.AllowNaturalRecall) continue;
                ChatPluginManifest? manifest = null;
                try { manifest = plugin.BuildManifest(language); }
                catch { }
                if (manifest?.Tools?.Any(t => string.Equals(t.Code, toolCode, StringComparison.OrdinalIgnoreCase)) == true)
                {
                    target = plugin;
                    break;
                }
            }
        }

        if (target == null)
        {
            receipt = new HostReceipt { Status = "skipped", Facts = "未找到对应的插件工具。" };
            return false;
        }

        try
        {
            var context = new ChatPluginTurnContext
            {
                TurnId = turn.TurnId,
                OriginalText = turn.Original,
                Observation = turn.Observation,
                AttachedImage = attachedImage
            };
            receipt = target.ExecuteTool(toolCode, args, context)
                ?? new HostReceipt { Status = "skipped", Facts = "插件未返回执行回执。" };
        }
        catch (Exception ex)
        {
            receipt = new HostReceipt { Status = "failed", Facts = "插件执行失败：" + ex.Message };
        }
        return true;
    }
}
