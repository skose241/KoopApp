using System.Text.RegularExpressions;
using KoopApp.Api.Authorization;

namespace KoopApp.Api.Tests.Support;

/// <summary>
/// docs/roller-ve-izinler.md dosyasını DOĞRUDAN okur: izin matrisi (rol sütunlarındaki ✅/👤 işaretleri) ve ilke 9'daki mali rol listesi.
/// Test, kendi içinde tuttuğu bir kopyayla değil belgenin kendisiyle karşılaştırır; belge değişirse kod ve test birlikte değişmek zorundadır.
/// </summary>
internal static class PermissionDocument
{
    public const string RelativePath = "docs/roller-ve-izinler.md";

    public enum Cell { None, Own, Yes }

    /// <param name="Label">Belgedeki satır başlığı (dipnot işaretleri ve ** temizlenmiş).</param>
    public sealed record Row(string Label, IReadOnlyDictionary<string, Cell> ByRole);

    // Başlık hücresi -> rol adı
    private static readonly Dictionary<string, string> RoleColumns = new()
    {
        ["Çiftçi"] = Roles.Farmer,
        ["Çalışan"] = Roles.Employee,
        ["Kasiyer"] = Roles.Cashier,
        ["Muhasebe"] = Roles.Accounting,
        ["Yön. Kurulu"] = Roles.Board,
        ["Admin"] = Roles.Admin,
    };

    public static string FindPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, RelativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"'{RelativePath}' bulunamadı (depo kökünden aranıyor). Belge ↔ katalog testi belgeyi okuyabilmeli.");
    }

    public static string ReadAll() => File.ReadAllText(FindPath());

    /// <summary>"## İzin matrisi" bölümündeki tüm tabloların izin satırları.</summary>
    public static IReadOnlyList<Row> ReadMatrix()
    {
        var text = ReadAll();
        var start = text.IndexOf("## İzin matrisi", StringComparison.Ordinal);
        var end = text.IndexOf("## Alınan kararlar", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "Belgede '## İzin matrisi' / '## Alınan kararlar' başlıkları bulunamadı.");

        var rows = new List<Row>();
        string?[]? columns = null;
        foreach (var raw in text[start..end].Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith('|'))
            {
                continue;
            }

            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells[0] == "İzin")
            {
                columns = cells.Select(c => RoleColumns.GetValueOrDefault(c)).ToArray();
                Assert.True(columns.Skip(1).All(c => c is not null), $"Belgede tanınmayan rol sütunu: {line}");
                continue;
            }

            if (cells.All(c => Regex.IsMatch(c, "^:?-+:?$")))
            {
                continue; // ayırıcı satır
            }

            Assert.NotNull(columns);
            var byRole = new Dictionary<string, Cell>();
            for (var i = 1; i < cells.Length; i++)
            {
                byRole[columns![i]!] = cells[i].Contains("👤") ? Cell.Own : cells[i].Contains("✅") ? Cell.Yes : Cell.None;
            }

            rows.Add(new Row(NormalizeLabel(cells[0]), byRole));
        }

        return rows;
    }

    /// <summary>İlke 9'daki "bugünkü matrise göre Çiftçi dışındaki ..." listesinden mali rol adları.</summary>
    public static IReadOnlySet<string> ReadFinancialRolesFromPrinciple9()
    {
        var match = Regex.Match(ReadAll(), @"bugünkü matrise göre Çiftçi dışındaki ([^)]+)\)");
        Assert.True(match.Success, "Belgede ilke 9'daki mali rol listesi ('bugünkü matrise göre Çiftçi dışındaki ...') bulunamadı.");

        var names = Regex.Split(match.Groups[1].Value, @",\s*|\s+ve\s+").Select(n => n.Trim()).Where(n => n.Length > 0);
        return names.Select(display => Roles.All.Single(r => r.DisplayName == display).Name).ToHashSet();
    }

    private static string NormalizeLabel(string label)
        => Regex.Replace(label.Replace("*", string.Empty), "[¹²³⁴⁵⁶⁷⁸⁹⁰]", string.Empty).Trim();
}
