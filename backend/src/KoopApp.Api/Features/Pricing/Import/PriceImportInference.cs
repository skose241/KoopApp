using KoopApp.Api.Features.Imports;

namespace KoopApp.Api.Features.Pricing.Import;

/// <summary>
/// Excel'deki serbest metinlerden (birim, kategori, ürün adı) sistem değerlerini çıkarır. Saf ve veritabanından bağımsızdır; birim testlerle sınanır.
/// </summary>
internal static class PriceImportInference
{
    /// <summary>"kg", "Çuval Adedi", "Adet", "Sulama Saati", "Kira Saati" -> birim. Tanınmazsa null.</summary>
    public static ProductUnit? ParseUnit(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var key = ExcelSupport.Key(text);
        if (key is "kg" or "kilo" or "kilogram")
        {
            return ProductUnit.Kg;
        }

        // Sırayla "içerir": "Çuval Adedi" hem çuval hem adet içerir; çuval önce bakılır (belge: yem/gübre çuval adedi).
        if (key.Contains("cuval", StringComparison.Ordinal))
        {
            return ProductUnit.Bag;
        }

        if (key.Contains("adet", StringComparison.Ordinal))
        {
            return ProductUnit.Piece;
        }

        return key.Contains("saat", StringComparison.Ordinal) ? ProductUnit.Hour : null;
    }

    /// <summary>"Süt/Yem/Gübre/İlaç/Su/Makine" (ya da enum adı) -> kategori.</summary>
    public static ProductCategory? ParseCategory(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return ExcelSupport.Key(text) switch
        {
            "sut" or "milk" => ProductCategory.Milk,
            "yem" or "feed" => ProductCategory.Feed,
            "gubre" or "fertilizer" => ProductCategory.Fertilizer,
            "ilac" or "medicine" => ProductCategory.Medicine,
            "su" or "sulama" or "water" => ProductCategory.Water,
            "makine" or "makina" or "machine" => ProductCategory.Machine,
            _ => null,
        };
    }

    /// <summary>
    /// Kategori sütunu yoksa ürün adından çıkarım. Sıra önemli: "Besi / Süt Yemi" hem "süt" hem "yem" içerir ve YEM'dir;
    /// bu yüzden süt EN SON bakılır ve yalnızca kg birimiyle kabul edilir.
    /// </summary>
    public static ProductCategory? InferCategory(string name, ProductUnit? unit)
    {
        var key = ExcelSupport.Key(name);
        if (key.Contains("yem", StringComparison.Ordinal))
        {
            return ProductCategory.Feed;
        }

        if (key.Contains("gubre", StringComparison.Ordinal))
        {
            return ProductCategory.Fertilizer;
        }

        if (key.Contains("ilac", StringComparison.Ordinal))
        {
            return ProductCategory.Medicine;
        }

        if (key.Contains("sulama", StringComparison.Ordinal))
        {
            return ProductCategory.Water;
        }

        if (key.Contains("makine", StringComparison.Ordinal) || key.Contains("traktor", StringComparison.Ordinal) || key.Contains("kiralama", StringComparison.Ordinal))
        {
            return ProductCategory.Machine;
        }

        return key.Contains("sut", StringComparison.Ordinal) && unit == ProductUnit.Kg ? ProductCategory.Milk : null;
    }

    /// <summary>"Çiğ Süt (₺/kg)" gibi etiketin sonundaki "(₺/birim)" kısmından birim ipucu. Yoksa null.</summary>
    public static ProductUnit? UnitHint(string label)
    {
        var open = label.LastIndexOf('(');
        var close = label.LastIndexOf(')');
        if (open < 0 || close < open)
        {
            return null;
        }

        var inside = label[(open + 1)..close];
        var slash = inside.IndexOf('/');
        return slash < 0 ? null : ParseUnit(inside[(slash + 1)..]);
    }

    /// <summary>Etiketin sonundaki parantezli kısmı atar ("Çiğ Süt (₺/kg)" -> "Çiğ Süt").</summary>
    public static string StripTrailingParenthesis(string label)
    {
        var t = label.Trim();
        if (t.EndsWith(')'))
        {
            var open = t.LastIndexOf('(');
            if (open > 0)
            {
                return t[..open].Trim();
            }
        }

        return t;
    }

    public static string CodePrefix(ProductCategory category) => category switch
    {
        ProductCategory.Feed => "YEM",
        ProductCategory.Fertilizer => "GUB",
        ProductCategory.Medicine => "ILC",
        ProductCategory.Water => "SU",
        ProductCategory.Machine => "MAK",
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };
}

/// <summary>Geçmiş tablosundaki ürün etiketini ("Besi/Süt Yemi (₺/çuval)") bilinen ürünlerden birine eşler.</summary>
/// <typeparam name="T">Ürün referansı (eşleşen aday).</typeparam>
internal static class ProductLabelMatcher<T> where T : class
{
    public sealed record Candidate(T Item, IReadOnlyCollection<string> Names);

    public sealed record Result(T? Match, string? Error);

    /// <summary>
    /// Üç aşama, her aşamada TEK ürün eşleşmeli (birden çoksa belirsizdir -> hata; tahminle yanlış ürüne fiyat yazılmaz):
    /// (1) ad aynı (parantez sonu atılmış halleriyle), (2) etiketin her kelimesi ürün adındaki bir kelimenin başı ("Çiğ Süt" ⊂ "Alınan Süt (Çiğ İnek Sütü)"),
    /// (3) ürün adının her kelimesi etiketin içinde ("Süt" ⊂ "Çiğ Süt").
    /// </summary>
    public static Result Match(string label, IReadOnlyList<Candidate> candidates)
    {
        var stripped = PriceImportInference.StripTrailingParenthesis(label);
        if (stripped.Length == 0)
        {
            return new Result(null, "Ürün adı boş.");
        }

        var labelKey = ExcelSupport.Key(stripped);
        var labelWords = ExcelSupport.Words(stripped);

        var stages = new Func<Candidate, bool>[]
        {
            c => c.Names.Any(n => ExcelSupport.Key(n) == labelKey || ExcelSupport.Key(PriceImportInference.StripTrailingParenthesis(n)) == labelKey),
            c => c.Names.Any(n => AllWordsStartAnother(labelWords, ExcelSupport.Words(n))),
            c => c.Names.Any(n =>
            {
                var words = ExcelSupport.Words(PriceImportInference.StripTrailingParenthesis(n));
                return words.Length > 0 && AllWordsStartAnother(words, labelWords);
            }),
        };

        foreach (var stage in stages)
        {
            var hits = candidates.Where(stage).Select(c => c.Item).Distinct().ToList();
            if (hits.Count == 1)
            {
                return new Result(hits[0], null);
            }

            if (hits.Count > 1)
            {
                return new Result(null, $"'{stripped}' birden fazla ürünle eşleşiyor; ürün adını güncel fiyat tablosundaki adla aynı yazın.");
            }
        }

        return new Result(null,
            $"'{stripped}' için eşleşen ürün bulunamadı. Ürün adını güncel fiyat tablosundaki ya da Ürünler ekranındaki adla aynı yazın.");
    }

    /// <summary>Küçük kümenin her kelimesi büyük kümedeki bir kelimenin aynısı ya da (en az 3 harfli ise) başı mı?</summary>
    private static bool AllWordsStartAnother(string[] small, string[] big)
        => small.Length > 0 && small.All(w => big.Any(b => b == w || (w.Length >= 3 && b.StartsWith(w, StringComparison.Ordinal))));
}
