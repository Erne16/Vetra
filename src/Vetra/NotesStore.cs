namespace Vetra;

/// <summary>Kenar çubuğunda tutulan tek bir hızlı not kaydı.</summary>
public sealed class NoteItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Url { get; set; }
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Yerel hızlı notlar deposu (notes.json, en çok 500 not).</summary>
public sealed class NotesStore
{
    public const int MaxNotes = 500;
    private readonly string _fileName;
    private readonly List<NoteItem> _items;

    public NotesStore(string fileName = "notes.json")
    {
        _fileName = fileName;
        _items = AppData.Load<List<NoteItem>>(_fileName);
    }

    public IReadOnlyList<NoteItem> Items => _items;

    public event Action? Changed;

    public NoteItem Add(string title, string body, string? url = null)
    {
        var item = new NoteItem
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Adsız not" : title.Trim(),
            Body = body ?? "",
            Url = string.IsNullOrWhiteSpace(url) ? null : url.Trim(),
            UpdatedUtc = DateTime.UtcNow,
        };
        _items.Insert(0, item);
        if (_items.Count > MaxNotes)
            _items.RemoveRange(MaxNotes, _items.Count - MaxNotes);
        Save();
        return item;
    }

    public void Update(NoteItem item, string title, string body, string? url = null)
    {
        item.Title = string.IsNullOrWhiteSpace(title) ? "Adsız not" : title.Trim();
        item.Body = body ?? "";
        item.Url = url is null ? item.Url : (string.IsNullOrWhiteSpace(url) ? null : url.Trim());
        item.UpdatedUtc = DateTime.UtcNow;
        var idx = _items.IndexOf(item);
        if (idx > 0)
        {
            _items.RemoveAt(idx);
            _items.Insert(0, item);
        }
        Save();
    }

    public bool Remove(string id)
    {
        var removed = _items.RemoveAll(n => n.Id == id) > 0;
        if (removed) Save();
        return removed;
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Save();
    }

    public void Save()
    {
        AppData.Save(_fileName, _items);
        Changed?.Invoke();
    }
}
