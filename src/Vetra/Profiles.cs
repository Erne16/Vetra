using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Vetra;

/// <summary>Kullanıcı profili: tamamen ayrı yer imleri, geçmiş, ayarlar, uzantılar ve oturum klasörü.</summary>
public sealed class UserProfile
{
    public string Id { get; set; } = ProfileStore.DefaultId;
    public string Name { get; set; } = "Varsayılan";
    public string Color { get; set; } = "#7C9CFF";
}

/// <summary>Çoklu profil yönetimi: profiller kök veri klasöründeki profiles.json içinde tutulur.</summary>
public static class ProfileStore
{
    public const string DefaultId = "default";
    private const string FileName = "profiles.json";

    public static readonly (string Name, string Hex)[] Colors =
    {
        ("Mavi", "#7C9CFF"),
        ("Mor", "#A16BFF"),
        ("Yeşil", "#3FB97C"),
        ("Turuncu", "#F09436"),
        ("Kırmızı", "#E55353"),
        ("Pembe", "#E36BAE"),
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static bool IsValidId(string? id)
    {
        if (id == DefaultId) return true;
        if (string.IsNullOrEmpty(id) || id[0] != 'p' || id.Length < 4 || id.Length > 24) return false;
        foreach (var ch in id)
        {
            if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '-'))
                return false;
        }
        return true;
    }

    public static string? ParseProfileArg(string[] args)
    {
        foreach (var arg in args)
        {
            if (!arg.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase)) continue;
            var val = arg["--profile=".Length..].Trim().Trim('"');
            return IsValidId(val) ? val : null;
        }
        return null;
    }

    public static string DataFolderFor(string rootFolder, string profileId)
    {
        if (profileId == DefaultId || !IsValidId(profileId)) return rootFolder;
        return Path.Combine(rootFolder, "Profiles", profileId);
    }

    public static List<UserProfile> Load(string? rootFolder = null)
    {
        var root = rootFolder ?? AppData.RootFolder;
        var path = Path.Combine(root, FileName);
        List<UserProfile>? list = null;
        try
        {
            if (File.Exists(path))
                list = JsonSerializer.Deserialize<List<UserProfile>>(File.ReadAllText(path));
        }
        catch
        {
            list = null;
        }

        list ??= new List<UserProfile>();
        list.RemoveAll(p => p is null || !IsValidId(p.Id));

        if (!list.Any(p => p.Id == DefaultId))
            list.Insert(0, new UserProfile { Id = DefaultId, Name = "Varsayılan", Color = Colors[0].Hex });

        return list;
    }

    public static void Save(List<UserProfile> profiles, string? rootFolder = null)
    {
        try
        {
            var root = rootFolder ?? AppData.RootFolder;
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, FileName);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(profiles, JsonOptions));
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }

    public static UserProfile GetActive(string? rootFolder = null)
    {
        var list = Load(rootFolder);
        return list.FirstOrDefault(p => p.Id == AppData.CurrentProfileId) ?? list[0];
    }

    private static string NormalizeColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex) && Colors.Any(c => c.Hex.Equals(hex.Trim(), StringComparison.OrdinalIgnoreCase)))
            return hex.Trim();
        return Colors[0].Hex;
    }

    public static UserProfile Create(string name, string color, string? rootFolder = null)
    {
        var root = rootFolder ?? AppData.RootFolder;
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length == 0) trimmed = "Profil";
        var col = NormalizeColor(color);
        var id = "p" + Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var profile = new UserProfile { Id = id, Name = trimmed, Color = col };

        Directory.CreateDirectory(DataFolderFor(root, id));
        var list = Load(root);
        list.Add(profile);
        Save(list, root);
        return profile;
    }

    public static bool Update(string id, string name, string color, string? rootFolder = null)
    {
        var root = rootFolder ?? AppData.RootFolder;
        var list = Load(root);
        var target = list.FirstOrDefault(p => p.Id == id);
        if (target is null) return false;
        var trimmed = (name ?? "").Trim();
        if (trimmed.Length > 0) target.Name = trimmed;
        target.Color = NormalizeColor(color);
        Save(list, root);
        return true;
    }

    public static bool Delete(string id, string? rootFolder = null)
    {
        if (id == DefaultId) return false;
        var root = rootFolder ?? AppData.RootFolder;
        var list = Load(root);
        var target = list.FirstOrDefault(p => p.Id == id);
        if (target is null) return false;
        list.Remove(target);
        Save(list, root);
        try
        {
            var dir = DataFolderFor(root, id);
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch { }
        return true;
    }

    public static void Launch(string id)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return;
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = id == DefaultId ? "" : $"--profile={id}",
                UseShellExecute = false,
            };
            System.Diagnostics.Process.Start(psi);
        }
        catch { }
    }
}
