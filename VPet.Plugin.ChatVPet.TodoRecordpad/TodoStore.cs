using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VPet.Plugin.ChatVPet.TodoRecordpad;

public sealed class TodoItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = TodoStore.Uncategorized;
    public string Detail { get; set; } = "";
    public string Priority { get; set; } = "normal";
    public bool Done { get; set; }
    public string ImageFile { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class TodoUiState
{
    public const double DefaultCompactWidth = 246;
    public const double DefaultCompactHeight = 200;
    public const double DefaultExpandedWidth = 390;
    public const double DefaultExpandedHeight = 440;

    public const double MinCompactWidth = 200;
    public const double MinCompactHeight = 110;
    public const double MinExpandedWidth = 300;
    public const double MinExpandedHeight = 240;

    public bool Visible { get; set; } = true;
    public bool Expanded { get; set; }
    public string DockMode { get; set; } = "follow_pet";
    public bool Topmost { get; set; } = true;
    public double X { get; set; } = 120;
    public double Y { get; set; } = 120;
    public double CompactWidth { get; set; } = DefaultCompactWidth;
    public double CompactHeight { get; set; } = DefaultCompactHeight;
    public double ExpandedWidth { get; set; } = DefaultExpandedWidth;
    public double ExpandedHeight { get; set; } = DefaultExpandedHeight;

    public static double ClampSize(double value, double min, double max, double fallback)
        => double.IsFinite(value) && value > 0 ? Math.Clamp(value, min, max) : fallback;
}

public sealed class TodoData
{
    public int NextId { get; set; } = 1;
    // Keep empty by default: Newtonsoft.Json appends to pre-populated lists under ObjectCreationHandling.Auto.
    public List<string> Categories { get; set; } = [];
    public TodoUiState Ui { get; set; } = new();
    public List<TodoItem> Items { get; set; } = [];
}

public sealed class TodoStore
{
    public const string Uncategorized = "未分类";

    private static readonly JsonSerializerSettings LoadSettings = new()
    {
        ObjectCreationHandling = ObjectCreationHandling.Replace
    };

    private readonly object gate = new();
    private readonly string rootDir;
    private readonly string imagesDir;
    private readonly string dataPath;
    private TodoData data;

    public event Action? Changed;

    public TodoStore(string? baseDirectory = null)
    {
        rootDir = baseDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VPet", "TODO");
        imagesDir = Path.Combine(rootDir, "images");
        dataPath = Path.Combine(rootDir, "todos.json");
        data = Load(out bool repaired);
        if (repaired)
        {
            lock (gate) SaveLocked();
        }
    }

    public TodoUiState GetUiState()
    {
        lock (gate)
        {
            return new TodoUiState
            {
                Visible = data.Ui.Visible,
                Expanded = data.Ui.Expanded,
                DockMode = data.Ui.DockMode,
                Topmost = data.Ui.Topmost,
                X = data.Ui.X,
                Y = data.Ui.Y,
                CompactWidth = TodoUiState.ClampSize(data.Ui.CompactWidth, TodoUiState.MinCompactWidth, 1600, TodoUiState.DefaultCompactWidth),
                CompactHeight = TodoUiState.ClampSize(data.Ui.CompactHeight, TodoUiState.MinCompactHeight, 1200, TodoUiState.DefaultCompactHeight),
                ExpandedWidth = TodoUiState.ClampSize(data.Ui.ExpandedWidth, TodoUiState.MinExpandedWidth, 1600, TodoUiState.DefaultExpandedWidth),
                ExpandedHeight = TodoUiState.ClampSize(data.Ui.ExpandedHeight, TodoUiState.MinExpandedHeight, 1200, TodoUiState.DefaultExpandedHeight)
            };
        }
    }

    public void UpdateUiState(Action<TodoUiState> apply)
    {
        lock (gate)
        {
            apply(data.Ui);
            SaveLocked();
        }
    }

    public List<string> GetCategories()
    {
        lock (gate) return data.Categories.ToList();
    }

    public TodoItem? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        lock (gate)
        {
            var found = data.Items.Find(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
            return found == null ? null : CopyItem(found);
        }
    }

    public int CountItemsInCategory(string? category)
    {
        string cat = (category ?? "").Trim();
        if (cat.Length == 0) return 0;
        lock (gate)
        {
            return data.Items.Count(x => string.Equals(x.Category, cat, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool AddCategory(string? name)
    {
        string cat = (name ?? "").Trim();
        if (cat.Length == 0) return false;
        lock (gate)
        {
            if (data.Categories.Any(c => string.Equals(c, cat, StringComparison.OrdinalIgnoreCase)))
                return false;
            data.Categories.Add(cat);
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    public bool RenameCategory(string? oldName, string? newName)
    {
        string oldCat = (oldName ?? "").Trim();
        string newCat = (newName ?? "").Trim();
        if (oldCat.Length == 0 || newCat.Length == 0 || string.Equals(oldCat, newCat, StringComparison.Ordinal))
            return false;

        lock (gate)
        {
            int oldIdx = data.Categories.FindIndex(c => string.Equals(c, oldCat, StringComparison.OrdinalIgnoreCase));
            bool usedByItems = data.Items.Any(x => string.Equals(x.Category, oldCat, StringComparison.OrdinalIgnoreCase));
            if (oldIdx < 0 && !usedByItems) return false;

            int existingIdx = data.Categories.FindIndex(c => string.Equals(c, newCat, StringComparison.OrdinalIgnoreCase));
            string canonicalTarget = newCat;
            if (existingIdx >= 0 && existingIdx != oldIdx)
            {
                canonicalTarget = data.Categories[existingIdx];
                if (oldIdx >= 0) data.Categories.RemoveAt(oldIdx);
            }
            else if (oldIdx >= 0)
            {
                data.Categories[oldIdx] = newCat;
            }
            else
            {
                data.Categories.Add(newCat);
            }

            foreach (var item in data.Items)
            {
                if (string.Equals(item.Category, oldCat, StringComparison.OrdinalIgnoreCase))
                    item.Category = canonicalTarget;
            }

            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    public int DeleteCategory(string? name, string? fallbackCategory = null)
    {
        string cat = (name ?? "").Trim();
        if (cat.Length == 0) return -1;

        int moved = 0;
        lock (gate)
        {
            int idx = data.Categories.FindIndex(c => string.Equals(c, cat, StringComparison.OrdinalIgnoreCase));
            var affected = data.Items.Where(x => string.Equals(x.Category, cat, StringComparison.OrdinalIgnoreCase)).ToList();
            if (idx < 0 && affected.Count == 0) return -1;

            if (idx >= 0) data.Categories.RemoveAt(idx);

            if (affected.Count > 0)
            {
                string target = (fallbackCategory ?? "").Trim();
                if (target.Length == 0 || string.Equals(target, cat, StringComparison.OrdinalIgnoreCase))
                    target = Uncategorized;
                target = EnsureCategoryLocked(target);
                foreach (var item in affected)
                    item.Category = target;
                moved = affected.Count;
            }

            SaveLocked();
        }
        Changed?.Invoke();
        return moved;
    }

    public (List<string> Categories, List<TodoItem> Items) Snapshot(string status = "open", string category = "", string keyword = "")
    {
        lock (gate)
        {
            string normStatus = (status ?? "open").Trim().ToLowerInvariant();
            string cat = (category ?? "").Trim();
            string kw = (keyword ?? "").Trim();

            var items = data.Items.Where(x =>
                (normStatus == "all" || (normStatus == "done" ? x.Done : !x.Done))
                && (cat.Length == 0 || string.Equals(x.Category, cat, StringComparison.OrdinalIgnoreCase))
                && (kw.Length == 0 || x.Title.Contains(kw, StringComparison.OrdinalIgnoreCase)
                    || x.Detail.Contains(kw, StringComparison.OrdinalIgnoreCase)
                    || x.Category.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(x => x.Done)
                .ThenBy(x => PriorityRank(x.Priority))
                .ThenByDescending(x => x.CreatedAt)
                .Select(CopyItem)
                .ToList();

            return (data.Categories.ToList(), items);
        }
    }

    public TodoItem Add(string title, string? category, string? detail, string? priority, byte[]? imageBytes, bool done = false)
    {
        TodoItem item;
        lock (gate)
        {
            string cat = EnsureCategoryLocked(string.IsNullOrWhiteSpace(category) ? Uncategorized : category.Trim());

            string id = $"t{data.NextId++}";
            var now = DateTimeOffset.Now;
            item = new TodoItem
            {
                Id = id,
                Title = title.Trim(),
                Category = cat,
                Detail = (detail ?? "").Trim(),
                Priority = NormalizePriority(priority),
                Done = done,
                CreatedAt = now,
                CompletedAt = done ? now : null
            };
            if (imageBytes != null && imageBytes.Length > 0)
                item.ImageFile = SaveImageLocked(id, imageBytes);

            data.Items.Add(item);
            SaveLocked();
            item = CopyItem(item);
        }
        Changed?.Invoke();
        return item;
    }

    public TodoItem? Update(string id, string? action, string? title, string? category, string? detail,
        string? priority, byte[]? newImage = null, bool removeImage = false)
    {
        TodoItem? snapshot;
        lock (gate)
        {
            var item = data.Items.Find(x => string.Equals(x.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
            if (item == null) return null;

            string act = (action ?? "edit").Trim().ToLowerInvariant();
            if (act == "delete")
            {
                snapshot = CopyItem(item);
                data.Items.Remove(item);
                DeleteImageLocked(item.ImageFile);
                SaveLocked();
                goto notify;
            }

            if (act == "complete")
            {
                item.Done = true;
                item.CompletedAt ??= DateTimeOffset.Now;
            }
            else if (act == "reopen")
            {
                item.Done = false;
                item.CompletedAt = null;
            }

            if (!string.IsNullOrWhiteSpace(title))
                item.Title = title.Trim();

            if (!string.IsNullOrWhiteSpace(category))
                item.Category = EnsureCategoryLocked(category.Trim());

            if (detail != null)
                item.Detail = detail.Trim();

            if (!string.IsNullOrWhiteSpace(priority))
                item.Priority = NormalizePriority(priority);

            if (removeImage)
            {
                DeleteImageLocked(item.ImageFile);
                item.ImageFile = "";
            }
            else if (newImage != null && newImage.Length > 0)
            {
                DeleteImageLocked(item.ImageFile);
                item.ImageFile = SaveImageLocked(item.Id, newImage);
            }

            SaveLocked();
            snapshot = CopyItem(item);
        }
    notify:
        Changed?.Invoke();
        return snapshot;
    }

    public string? GetImagePath(string? imageFile)
    {
        if (string.IsNullOrWhiteSpace(imageFile)) return null;
        string path = Path.Combine(imagesDir, Path.GetFileName(imageFile));
        return File.Exists(path) ? path : null;
    }

    private string EnsureCategoryLocked(string category)
    {
        string cat = category.Trim();
        if (cat.Length == 0) cat = Uncategorized;
        string? existing = data.Categories.FirstOrDefault(c => string.Equals(c, cat, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;
        data.Categories.Add(cat);
        return cat;
    }

    private TodoData Load(out bool repaired)
    {
        repaired = false;
        if (!File.Exists(dataPath)) return new TodoData();
        try
        {
            var loaded = JsonConvert.DeserializeObject<TodoData>(File.ReadAllText(dataPath), LoadSettings) ?? new TodoData();
            loaded.Ui ??= new TodoUiState();
            loaded.Items ??= [];
            loaded.Categories ??= [];

            var deduped = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in loaded.Categories)
            {
                string trimmed = (raw ?? "").Trim();
                if (trimmed.Length == 0)
                {
                    repaired = true;
                    continue;
                }
                if (seen.Add(trimmed))
                {
                    if (!string.Equals(trimmed, raw, StringComparison.Ordinal)) repaired = true;
                    deduped.Add(trimmed);
                }
                else
                {
                    repaired = true;
                }
            }

            int maxNumericId = loaded.Items.Count;
            foreach (var item in loaded.Items)
            {
                item.Title = (item.Title ?? "").Trim();
                item.Detail = (item.Detail ?? "").Trim();
                item.Priority = NormalizePriority(item.Priority);
                string cat = string.IsNullOrWhiteSpace(item.Category) ? Uncategorized : item.Category.Trim();
                string? canonical = deduped.FirstOrDefault(c => string.Equals(c, cat, StringComparison.OrdinalIgnoreCase));
                if (canonical == null)
                {
                    deduped.Add(cat);
                    seen.Add(cat);
                    canonical = cat;
                    repaired = true;
                }
                if (!string.Equals(item.Category, canonical, StringComparison.Ordinal))
                {
                    item.Category = canonical;
                    repaired = true;
                }
                if (item.Id.Length > 1 && (item.Id[0] == 't' || item.Id[0] == 'T')
                    && int.TryParse(item.Id[1..], out int parsedId) && parsedId > maxNumericId)
                {
                    maxNumericId = parsedId;
                }
            }

            loaded.Categories = deduped;
            if (loaded.NextId <= maxNumericId)
            {
                loaded.NextId = maxNumericId + 1;
                repaired = true;
            }
            return loaded;
        }
        catch
        {
            return new TodoData();
        }
    }

    private void SaveLocked()
    {
        Directory.CreateDirectory(rootDir);
        string tmp = dataPath + ".tmp";
        File.WriteAllText(tmp, JsonConvert.SerializeObject(data, Formatting.Indented));
        File.Move(tmp, dataPath, overwrite: true);
    }

    private string SaveImageLocked(string id, byte[] bytes)
    {
        Directory.CreateDirectory(imagesDir);
        string ext = bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? ".jpg" : ".png";
        string fileName = $"{id}_{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}{ext}";
        File.WriteAllBytes(Path.Combine(imagesDir, fileName), bytes);
        return fileName;
    }

    private void DeleteImageLocked(string? imageFile)
    {
        if (string.IsNullOrWhiteSpace(imageFile)) return;
        string path = Path.Combine(imagesDir, Path.GetFileName(imageFile));
        if (File.Exists(path)) File.Delete(path);
    }

    private static TodoItem CopyItem(TodoItem x) => new()
    {
        Id = x.Id,
        Title = x.Title,
        Category = x.Category,
        Detail = x.Detail,
        Priority = x.Priority,
        Done = x.Done,
        ImageFile = x.ImageFile,
        CreatedAt = x.CreatedAt,
        CompletedAt = x.CompletedAt
    };

    private static string NormalizePriority(string? priority) => (priority ?? "").Trim().ToLowerInvariant() switch
    {
        "high" => "high",
        "low" => "low",
        _ => "normal"
    };

    private static int PriorityRank(string? priority) => priority switch
    {
        "high" => 0,
        "low" => 2,
        _ => 1
    };
}
