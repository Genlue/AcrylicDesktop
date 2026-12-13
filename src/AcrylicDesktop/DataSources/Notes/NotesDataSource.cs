using System.IO;
using System.Text.Json;
using AcrylicDesktop.DataSources.Abstractions;

namespace AcrylicDesktop.DataSources.Notes;

public sealed class NoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = string.Empty;
    public bool IsDone { get; set; }
}

public sealed record NotesSnapshot(IReadOnlyList<NoteItem> Items);

/// <summary>
/// Local JSON-backed quick notes / to-do data source shared across Desktop and Sidebar.
/// </summary>
public sealed class NotesDataSource : ObservableDataSource<NotesSnapshot>
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storagePath;
    private readonly object _sync = new();
    private List<NoteItem> _items;

    public override string SourceId => "notes";

    public NotesDataSource(string? storagePath = null)
        : base(new NotesSnapshot([]))
    {
        _storagePath = storagePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AcrylicDesktop",
            "notes.json");

        _items = LoadOrSeed();
        PublishCopy();
    }

    public void AddNote(string text)
    {
        string trimmed = text.Trim();
        if (string.IsNullOrWhiteSpace(trimmed)) return;

        lock (_sync)
        {
            _items.Insert(0, new NoteItem { Text = trimmed, IsDone = false });
            Save();
        }
        PublishCopy();
    }

    public void ToggleDone(string id)
    {
        lock (_sync)
        {
            var found = _items.FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase));
            if (found == null) return;
            found.IsDone = !found.IsDone;
            Save();
        }
        PublishCopy();
    }

    public void RemoveNote(string id)
    {
        lock (_sync)
        {
            if (_items.RemoveAll(n => string.Equals(n.Id, id, StringComparison.OrdinalIgnoreCase)) == 0) return;
            Save();
        }
        PublishCopy();
    }

    public void ClearCompleted()
    {
        lock (_sync)
        {
            if (_items.RemoveAll(n => n.IsDone) == 0) return;
            Save();
        }
        PublishCopy();
    }

    private void PublishCopy()
    {
        List<NoteItem> copy;
        lock (_sync)
        {
            copy = _items.Select(i => new NoteItem { Id = i.Id, Text = i.Text, IsDone = i.IsDone }).ToList();
        }
        Publish(new NotesSnapshot(copy));
    }

    private List<NoteItem> LoadOrSeed()
    {
        try
        {
            if (File.Exists(_storagePath))
            {
                var loaded = JsonSerializer.Deserialize<List<NoteItem>>(File.ReadAllText(_storagePath), JsonOptions);
                if (loaded != null) return loaded;
            }
        }
        catch
        {
            // Fall through to defaults
        }

        return
        [
            new NoteItem { Text = "双击托盘或右键打开小组件库", IsDone = false },
            new NoteItem { Text = "按 Alt+W 呼出侧边快捷栏", IsDone = false }
        ];
    }

    private void Save()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_storagePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = _storagePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_items, JsonOptions));
            File.Move(tmp, _storagePath, overwrite: true);
        }
        catch
        {
            // Ignore persistence errors
        }
    }
}
