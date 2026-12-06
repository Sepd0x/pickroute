namespace SRT.Core;

/// <summary>A crosshair kept in the library: its name, its code as it came in, and where it came from (an account, a paste).</summary>
public sealed class SavedCrosshair
{
    public string Name { get; set; }
    public string Code { get; set; }
    public DateTime Added { get; set; }
    /// <summary>The account it was taken from (its name when saved), or null for a pasted code. Stays on this PC.</summary>
    public string From { get; set; }
}

/// <summary>
/// The crosshair library: crosshairs saved by name in crosshairs.json, next to the config store's state. Only codes that decode go
/// in; names are unique (a second "Main" becomes "Main (2)", as snapshots do).
/// </summary>
public sealed class CrosshairLibrary
{
    public const int MaxItems = 500, MaxName = 60;
    readonly string _path;
    readonly List<SavedCrosshair> _items;

    public CrosshairLibrary(string root)
    {
        Directory.CreateDirectory(root);
        _path = Path.Combine(root, "crosshairs.json");
        _items = Store.Load(_path, () => new List<SavedCrosshair>()) ?? new();
        // A file edited by hand: what doesn't decode or has no name is left out of the list (and out of the next save).
        _items.RemoveAll(i => i == null || string.IsNullOrWhiteSpace(i.Name) || !CrosshairCode.TryDecode(i.Code, out _));
    }

    public IReadOnlyList<SavedCrosshair> Items => _items;

    public SavedCrosshair Get(string name) => _items.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The name trimmed and cut to <see cref="MaxName"/>, with control characters out; "Crosshair" when nothing is left.</summary>
    public static string CleanName(string name)
    {
        var t = new string((name ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        if (t.Length > MaxName) t = t[..MaxName].TrimEnd();
        return t.Length == 0 ? "Crosshair" : t;
    }

    string FreeName(string name, SavedCrosshair except = null)
    {
        var n = CleanName(name);
        bool Taken(string x) => _items.Any(i => i != except && i.Name.Equals(x, StringComparison.OrdinalIgnoreCase));
        if (!Taken(n)) return n;
        for (var k = 2; ; k++) if (!Taken($"{n} ({k})")) return $"{n} ({k})";
    }

    /// <summary>
    /// Saves a code (or a text with one in it) under a name. Returns the saved crosshair (its name may have gained " (2)"), or null
    /// when the text has no crosshair code or the library is full.
    /// </summary>
    public SavedCrosshair Add(string name, string codeOrText, string from = null, bool save = true)
    {
        var code = CrosshairCode.Find(codeOrText) ?? codeOrText?.Trim();
        if (!CrosshairCode.TryDecode(code, out _) || _items.Count >= MaxItems) return null;
        var item = new SavedCrosshair { Name = FreeName(name), Code = code, Added = AppClock.Now, From = from };
        _items.Add(item);
        if (save) Save();
        return item;
    }

    /// <summary>
    /// Writes the list after adds made with save: false (an import of a list: the file was written once per crosshair, about 5 s
    /// for 500 with the window stopped).
    /// </summary>
    public void SaveNow() => Save();

    /// <summary>Saves an account's crosshair, as the code CS2 makes today. Null when it has no crosshair settings.</summary>
    public SavedCrosshair AddFromAccount(string name, CfgSet account, string from) =>
        CrosshairCode.FromAccount(account) is string code ? Add(name, code, from) : null;

    /// <summary>Renames a crosshair. Returns its new name (unique), or null when there is no crosshair with that name.</summary>
    public string Rename(string name, string newName)
    {
        if (Get(name) is not SavedCrosshair item) return null;
        item.Name = FreeName(newName, item);
        Save();
        return item.Name;
    }

    /// <summary>Takes a crosshair out of the library. Its code stays in the accounts it was put on.</summary>
    public bool Remove(string name)
    {
        if (Get(name) is not SavedCrosshair item) return false;
        _items.Remove(item);
        Save();
        return true;
    }

    void Save() => Store.Save(_path, _items);
}
