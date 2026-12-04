using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Milk;
using KoopApp.Api.Features.Milk.Import;
using KoopApp.Api.Features.Pricing;
using KoopApp.Api.Features.Pricing.Import;
using KoopApp.Api.TestSupport;

namespace KoopApp.Api.Tests;

/// <summary>Fiyat/süt Excel'inin okunması ve metinden değer çıkarımı (veritabanı gerektirmez).</summary>
public class PriceImportInferenceTests
{
    [Theory]
    [InlineData("kg", ProductUnit.Kg)]
    [InlineData("KG", ProductUnit.Kg)]
    [InlineData("Çuval Adedi", ProductUnit.Bag)]
    [InlineData("çuval", ProductUnit.Bag)]
    [InlineData("Adet", ProductUnit.Piece)]
    [InlineData("Sulama Saati", ProductUnit.Hour)]
    [InlineData("Kira Saati", ProductUnit.Hour)]
    [InlineData("saat", ProductUnit.Hour)]
    public void ParseUnit_RecognizesTheSampleFileUnits(string text, ProductUnit expected)
        => Assert.Equal(expected, PriceImportInference.ParseUnit(text));

    [Theory]
    [InlineData("")]
    [InlineData("litre")]
    [InlineData(null)]
    public void ParseUnit_UnknownIsNull(string? text) => Assert.Null(PriceImportInference.ParseUnit(text));

    [Theory]
    [InlineData("Alınan Süt (Çiğ İnek Sütü)", ProductUnit.Kg, ProductCategory.Milk)]
    [InlineData("Besi / Süt Yemi (50 kg Çuval)", ProductUnit.Bag, ProductCategory.Feed)] // "süt" geçse de YEM
    [InlineData("Taban Gübresi DAP (50 kg Çuval)", ProductUnit.Bag, ProductCategory.Fertilizer)]
    [InlineData("Üre Gübresi (50 kg Çuval)", ProductUnit.Bag, ProductCategory.Fertilizer)]
    [InlineData("Zirai İlaç (Genel Standart Birim)", ProductUnit.Piece, ProductCategory.Medicine)]
    [InlineData("Tarımsal Sulama Hizmeti", ProductUnit.Hour, ProductCategory.Water)]
    [InlineData("Tarım Makinesi Kiralama (Traktör/Ekipman)", ProductUnit.Hour, ProductCategory.Machine)]
    public void InferCategory_FromTheSampleFileNames(string name, ProductUnit unit, ProductCategory expected)
        => Assert.Equal(expected, PriceImportInference.InferCategory(name, unit));

    [Fact]
    public void InferCategory_UnknownName_IsNull_AndMilkNeedsKg()
    {
        Assert.Null(PriceImportInference.InferCategory("Bilinmeyen Kalem", ProductUnit.Bag));
        Assert.Null(PriceImportInference.InferCategory("Süt Kovası", ProductUnit.Piece));
    }

    [Theory]
    [InlineData("Çiğ Süt (₺/kg)", ProductUnit.Kg)]
    [InlineData("Besi/Süt Yemi (₺/çuval)", ProductUnit.Bag)]
    [InlineData("Sulama (₺/saat)", ProductUnit.Hour)]
    public void UnitHint_ReadsTheTrailingParenthesis(string label, ProductUnit expected)
        => Assert.Equal(expected, PriceImportInference.UnitHint(label));

    [Fact]
    public void UnitHint_AbsentWhenNoParenthesis() => Assert.Null(PriceImportInference.UnitHint("Çiğ Süt"));

    // Etiket eşleştirme: örnek dosyadaki adlar.
    private sealed class Product(string name)
    {
        public string Name { get; } = name;
    }

    private static readonly Product Milk = new("Süt");
    private static readonly Product Feed = new("Besi / Süt Yemi (50 kg Çuval)");
    private static readonly Product Dap = new("Taban Gübresi DAP (50 kg Çuval)");
    private static readonly Product Urea = new("Üre Gübresi (50 kg Çuval)");
    private static readonly Product Water = new("Tarımsal Sulama Hizmeti");

    private static IReadOnlyList<ProductLabelMatcher<Product>.Candidate> Candidates(params (Product P, string[] Names)[] all)
        => all.Select(a => new ProductLabelMatcher<Product>.Candidate(a.P, a.Names)).ToList();

    private static readonly IReadOnlyList<ProductLabelMatcher<Product>.Candidate> SampleCandidates = Candidates(
        (Milk, ["Süt", "Alınan Süt (Çiğ İnek Sütü)"]),
        (Feed, [Feed.Name]),
        (Dap, [Dap.Name]),
        (Urea, [Urea.Name]),
        (Water, [Water.Name]));

    [Theory]
    [InlineData("Çiğ Süt (₺/kg)", "Süt")]
    [InlineData("Besi/Süt Yemi (₺/çuval)", "Besi / Süt Yemi (50 kg Çuval)")]
    [InlineData("DAP Gübre (₺/çuval)", "Taban Gübresi DAP (50 kg Çuval)")]
    [InlineData("Sulama (₺/saat)", "Tarımsal Sulama Hizmeti")]
    [InlineData("Üre Gübresi", "Üre Gübresi (50 kg Çuval)")]
    public void Matcher_ResolvesTheSampleHistoryLabels(string label, string expectedProductName)
    {
        var result = ProductLabelMatcher<Product>.Match(label, SampleCandidates);

        Assert.Null(result.Error);
        Assert.Equal(expectedProductName, result.Match!.Name);
    }

    [Fact]
    public void Matcher_Ambiguous_IsAnError_NotAGuess()
    {
        // "Gübre" hem DAP'a hem Üre'ye uyar: tahmin edip yanlış ürüne fiyat yazılmaz.
        var result = ProductLabelMatcher<Product>.Match("Gübre", SampleCandidates);

        Assert.Null(result.Match);
        Assert.Contains("birden fazla", result.Error);
    }

    [Fact]
    public void Matcher_Unknown_IsAnError()
    {
        var result = ProductLabelMatcher<Product>.Match("Traktör Lastiği", SampleCandidates);

        Assert.Null(result.Match);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void Matcher_ShortWordsAreNotPrefixMatched()
    {
        // "Su" (2 harf) "Süt"ün ya da "Sulama"nın başı sayılmaz; yalnızca tam kelime eşleşir.
        var result = ProductLabelMatcher<Product>.Match("Su", SampleCandidates);

        Assert.Null(result.Match);
    }
}

public class PriceSheetReaderTests
{
    private static RawPriceSheet Read(PriceWorkbookBuilder builder)
    {
        using var stream = new MemoryStream(builder.Build());
        return PriceSheetReader.Read(stream);
    }

    [Fact]
    public void Read_FindsBothTables_ByHeaderText()
    {
        var builder = new PriceWorkbookBuilder { MonthHeaders = ["Ekim 2026", "Kasım 2026"] }
            .AddCurrent("Alınan Süt (Çiğ İnek Sütü)", "kg", 18.5, "Ege Süt A.Ş.", "01.11.2026")
            .AddCurrent("Besi / Süt Yemi (50 kg Çuval)", "Çuval Adedi", 640, "Bereket Yem San.", new DateTime(2026, 11, 1));
        builder.AddHistory("Çiğ Süt (₺/kg)", 18, 18.5).AddHistory("Boş Hücreli", null, 5);

        var sheet = Read(builder);

        Assert.Equal(2, sheet.Current.Count);
        Assert.Equal("Alınan Süt (Çiğ İnek Sütü)", sheet.Current[0].Name);
        Assert.Equal("18.5", sheet.Current[0].Price);
        Assert.Equal("01.11.2026", sheet.Current[0].Start);
        Assert.Equal("2026-11-01", sheet.Current[1].Start); // tarih hücresi ISO metne çevrilir
        Assert.Equal("Bereket Yem San.", sheet.Current[1].Firm);

        Assert.Equal(2, sheet.History.Count);
        Assert.Equal("Çiğ Süt (₺/kg)", sheet.History[0].Label);
        Assert.Equal([(new DateOnly(2026, 10, 1), "18"), (new DateOnly(2026, 11, 1), "18.5")], sheet.History[0].Cells);
        Assert.Equal([(new DateOnly(2026, 11, 1), "5")], sheet.History[1].Cells); // boş hücre okunmaz
    }

    [Fact]
    public void Read_CurrentTableStartDates_AreNotMistakenForMonthHeaders()
    {
        // Güncel tablonun veri satırlarındaki "01.11.2026" gibi tarihler ay başlığı sanılmamalı.
        var builder = new PriceWorkbookBuilder().AddCurrent("Üre Gübresi", "Çuval Adedi", 890, "Gübretaş", "01.11.2026");

        var sheet = Read(builder);

        Assert.Single(sheet.Current);
        Assert.Empty(sheet.History);
    }

    [Fact]
    public void Read_OnlyHistoryTable_IsEnough()
    {
        var builder = new PriceWorkbookBuilder { MonthHeaders = ["Haziran 2026"] };
        builder.AddHistory("Sulama (₺/saat)", 240);

        var sheet = Read(builder);

        Assert.Empty(sheet.Current);
        Assert.Single(sheet.History);
    }

    [Fact]
    public void Read_SheetWithOtherName_IsFoundByHeaders()
    {
        var builder = new PriceWorkbookBuilder { SheetName = "Fiyatlar" }.AddCurrent("Üre Gübresi", "Çuval Adedi", 890, null, "01.11.2026");

        Assert.Single(Read(builder).Current);
    }

    [Fact]
    public void Read_MissingRequiredHeader_IsABadRequest()
    {
        var builder = new PriceWorkbookBuilder { Headers = ["Hizmet / Ürün Adı", "Ölçü Birimi", "Sözleşmeli Firma"] }
            .AddCurrent("X", "kg", 1, "F", "01.11.2026");

        var ex = Assert.Throws<BadRequestException>(() => Read(builder));
        Assert.Contains("başlık", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Haziran 2026", 2026, 6)]
    [InlineData("Ağustos 2026", 2026, 8)]
    [InlineData("EYLÜL 2026", 2026, 9)]
    [InlineData("2026-06", 2026, 6)]
    [InlineData("06.2026", 2026, 6)]
    public void TryParseMonth_AcceptsTheCommonWritings(string text, int year, int month)
    {
        Assert.True(PriceSheetReader.TryParseMonth(text, out var date));
        Assert.Equal(new DateOnly(year, month, 1), date);
    }

    [Theory]
    [InlineData("18.5")]
    [InlineData("Ürün")]
    [InlineData("Haziran")]
    [InlineData("")]
    public void TryParseMonth_RejectsNonMonths(string text) => Assert.False(PriceSheetReader.TryParseMonth(text, out _));
}

public class MilkSheetReaderTests
{
    private static IReadOnlyList<RawMilkRow> Read(MilkWorkbookBuilder builder)
    {
        using var stream = new MemoryStream(builder.Build());
        return MilkSheetReader.Read(stream);
    }

    [Fact]
    public void Read_MapsColumnsByHeaderText_AndIgnoresPersonalAndComputedColumns()
    {
        var builder = new MilkWorkbookBuilder()
            .Add("01.11.2026", "Sabah", "CFT-001", 54.1)
            .Add(new DateTime(2026, 11, 1), "Akşam", "CFT-003", "15,7", "Giren Çalışan");

        var rows = Read(builder);

        Assert.Equal(2, rows.Count);
        Assert.Equal(5, rows[0].RowNumber);
        Assert.Equal("01.11.2026", rows[0].Date);
        Assert.Equal("Sabah", rows[0].Shift);
        Assert.Equal("CFT-001", rows[0].MemberCode);
        Assert.Equal("54.1", rows[0].Quantity);
        Assert.Equal("2026-11-01", rows[1].Date);
        Assert.Equal("15,7", rows[1].Quantity);
        Assert.Equal("Giren Çalışan", rows[1].Worker);
        Assert.StartsWith("SUT-", rows[0].RecordId);
    }

    [Fact]
    public void Read_MissingQuantityHeader_IsABadRequest()
    {
        var builder = new MilkWorkbookBuilder { Headers = ["Kayıt ID", "Tarih", "Vardiya", "Üye Kodu"] };

        var ex = Assert.Throws<BadRequestException>(() => Read(builder));
        Assert.Contains("Miktar", ex.Message);
    }

    [Theory]
    [InlineData("Sabah", MilkShift.Morning)]
    [InlineData("SABAH", MilkShift.Morning)]
    [InlineData("Akşam", MilkShift.Evening)]
    [InlineData("aksam", MilkShift.Evening)]
    public void ParseShift(string text, MilkShift expected) => Assert.Equal(expected, MilkImportAnalyzer.ParseShift(text));

    [Fact]
    public void ParseShift_Unknown_IsNull() => Assert.Null(MilkImportAnalyzer.ParseShift("Öğle"));

    [Fact]
    public void BuildNote_KeepsTheRecordIdAndTheWorker_AndIsCapped()
    {
        Assert.Equal("Excel kayıt: SUT-1001; giren: Test Çalışan", MilkImportAnalyzer.BuildNote("SUT-1001", "Test Çalışan"));
        Assert.Null(MilkImportAnalyzer.BuildNote("", " "));
        Assert.Equal(500, MilkImportAnalyzer.BuildNote("x", new string('a', 900))!.Length);
    }
}
