namespace Vetra;

/// <summary>Ana sayfadaki "Yapılacaklar" kutusunun tek satırı.</summary>
public sealed class TodoItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

/// <summary>Yapılacaklar listesi: yalnızca bu bilgisayarda durur (todo.json).</summary>
public sealed class TodoStore
{
    public const int MaxItems = 200, MaxText = 200;
    private readonly string _fileName;
    private readonly List<TodoItem> _items;

    public TodoStore(string fileName = "todo.json")
    {
        _fileName = fileName;
        _items = AppData.Load<List<TodoItem>>(_fileName);
    }

    public IReadOnlyList<TodoItem> Items => _items;
    public event Action? Changed;

    /// <summary>Boş satır ya da dolu liste eklenmez; false döner.</summary>
    public bool Add(string? text)
    {
        text = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length == 0 || _items.Count >= MaxItems) return false;
        _items.Add(new TodoItem { Text = text.Length > MaxText ? text[..MaxText] : text });
        Save();
        return true;
    }

    public void Toggle(string id)
    {
        if (_items.FirstOrDefault(t => t.Id == id) is not { } item) return;
        item.Done = !item.Done;
        Save();
    }

    public void ClearDone()
    {
        if (_items.RemoveAll(t => t.Done) > 0) Save();
    }

    private void Save()
    {
        AppData.Save(_fileName, _items);
        Changed?.Invoke();
    }
}
