namespace Vetra;

/// <summary>Çeviri için dil adları (Türkçe).</summary>
public static class Languages
{
    public static readonly (string Code, string Name)[] Targets =
    {
        ("tr", "Türkçe"), ("en", "İngilizce"), ("de", "Almanca"), ("fr", "Fransızca"), ("es", "İspanyolca"),
        ("it", "İtalyanca"), ("ru", "Rusça"), ("ar", "Arapça"), ("az", "Azerice"), ("nl", "Hollandaca"),
    };

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tr"] = "Türkçe", ["en"] = "İngilizce", ["de"] = "Almanca", ["fr"] = "Fransızca", ["es"] = "İspanyolca",
        ["it"] = "İtalyanca", ["ru"] = "Rusça", ["ar"] = "Arapça", ["az"] = "Azerice", ["nl"] = "Hollandaca",
        ["pt"] = "Portekizce", ["pl"] = "Lehçe", ["uk"] = "Ukraynaca", ["ja"] = "Japonca", ["zh"] = "Çince",
        ["ko"] = "Korece", ["el"] = "Yunanca", ["fa"] = "Farsça", ["sv"] = "İsveççe", ["cs"] = "Çekçe",
        ["ro"] = "Rumence", ["hu"] = "Macarca", ["bg"] = "Bulgarca", ["he"] = "İbranice", ["hi"] = "Hintçe",
        ["id"] = "Endonezce", ["vi"] = "Vietnamca", ["th"] = "Tayca", ["da"] = "Danca", ["fi"] = "Fince", ["no"] = "Norveççe",
    };

    public static string NameOf(string code) => Names.TryGetValue(code, out var name) ? Loc.T(name) : code.ToUpperInvariant();
}
