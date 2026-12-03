using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Members.Import;
using KoopApp.Api.TestSupport;

namespace KoopApp.Api.Tests;

public class MemberImportReaderTests
{
    private static IReadOnlyList<RawMemberRow> Read(MemberWorkbookBuilder builder)
    {
        using var stream = new MemoryStream(builder.Build());
        return MemberImportSheetReader.Read(stream);
    }

    [Theory]
    [InlineData("Üye Kodu", "uyekodu")]
    [InlineData("ÜYE KODU", "uyekodu")]
    [InlineData("  üye   kodu ", "uyekodu")]
    [InlineData("Adı Soyadı", "adisoyadi")]
    [InlineData("ADI SOYADI", "adisoyadi")]
    [InlineData("adi soyadi", "adisoyadi")]
    [InlineData("TC Kimlik No", "tckimlikno")]
    [InlineData("Mahalle / Mevki", "mahallemevki")]
    [InlineData("Önceki Dönem Devir Borcu (₺)", "oncekidonemdevirborcu")]
    public void HeaderNormalization_IgnoresCaseSpacesAndTurkishCharacters(string header, string expected)
        => Assert.Equal(expected, MemberImportHeaders.Normalize(header));

    [Fact]
    public void Read_FindsHeaderBelowNoteRows_AndMapsByHeaderText()
    {
        var id = FakeNationalId.Create();
        var builder = new MemberWorkbookBuilder { NoteRowsAbove = 3 }
            .AddMember("CFT-001", id, "Deneme Kişi Bir", "0532 000 00 01", "Merkez", "1250,50");

        var rows = Read(builder);

        var row = Assert.Single(rows);
        Assert.Equal(5, row.RowNumber); // 3 not + 1 başlık + ilk veri satırı
        Assert.Equal("CFT-001", row.Code);
        Assert.Equal(id, row.NationalId);
        Assert.Equal("Deneme Kişi Bir", row.FullName);
        Assert.Equal("Merkez", row.Neighborhood);
        Assert.Equal("1250,50", row.Balance);
    }

    [Fact]
    public void Read_MapsColumnsRegardlessOfOrderAndCase_AndIgnoresAccountStatus()
    {
        var id = FakeNationalId.Create();
        var builder = new MemberWorkbookBuilder
        {
            NoteRowsAbove = 0,
            // Farklı sıra, büyük harf, "Hesap Durumu" arada.
            Headers = ["ADI SOYADI", "hesap durumu", "ÜYE KODU", "Önceki Dönem Devir Borcu (₺)", "cep telefonu", "TC KİMLİK NO", "mahalle / mevki"],
        };
        builder.Add("Deneme Kişi İki", "Aktif", "CFT-002", "10", "05320000002", id, "Dere");

        var row = Assert.Single(Read(builder));

        Assert.Equal("CFT-002", row.Code);
        Assert.Equal(id, row.NationalId);
        Assert.Equal("Deneme Kişi İki", row.FullName);
        Assert.Equal("05320000002", row.Phone);
        Assert.Equal("Dere", row.Neighborhood);
        Assert.Equal("10", row.Balance);
    }

    [Fact]
    public void Read_SkipsCompletelyEmptyRows()
    {
        var builder = new MemberWorkbookBuilder()
            .AddMember("CFT-001", FakeNationalId.Create(), "Deneme Bir", "05320000001")
            .Add(null, null, null, null, null, "Aktif", null) // yalnızca yok sayılan sütun dolu
            .Add()
            .AddMember("CFT-002", FakeNationalId.Create(), "Deneme İki", "05320000002");

        var rows = Read(builder);

        Assert.Equal(["CFT-001", "CFT-002"], rows.Select(r => r.Code));
        Assert.Equal([5, 8], rows.Select(r => r.RowNumber));
    }

    [Fact]
    public void Read_FallsBackToFirstSheetWithHeaders_WhenNamedSheetMissing()
    {
        var builder = new MemberWorkbookBuilder { SheetName = "Baska_Ad" }
            .AddMember("CFT-001", FakeNationalId.Create(), "Deneme Bir", "05320000001");

        Assert.Single(Read(builder));
    }

    [Fact]
    public void Read_MissingRequiredHeader_ThrowsClearTurkishError()
    {
        var builder = new MemberWorkbookBuilder
        {
            Headers = ["Üye Kodu", "Adı Soyadı", "Cep Telefonu", "Önceki Dönem Devir Borcu (₺)"], // TC yok
        };
        builder.Add("CFT-001", "Deneme", "05320000001", "0");

        var ex = Assert.Throws<BadRequestException>(() => Read(builder));

        Assert.Contains("TC Kimlik No", ex.Message);
        Assert.Contains("eksik", ex.Message);
    }

    [Fact]
    public void Read_MissingBalanceHeader_IsAlsoRequired()
    {
        var builder = new MemberWorkbookBuilder { Headers = ["Üye Kodu", "TC Kimlik No", "Adı Soyadı", "Cep Telefonu"] };
        builder.Add("CFT-001", "1", "Deneme", "05320000001");

        var ex = Assert.Throws<BadRequestException>(() => Read(builder));
        Assert.Contains("Önceki Dönem Devir Borcu", ex.Message);
    }

    [Fact]
    public void Read_NotAnExcelFile_ThrowsClearError()
    {
        using var stream = new MemoryStream("bu bir excel değil"u8.ToArray());

        var ex = Assert.Throws<BadRequestException>(() => MemberImportSheetReader.Read(stream));

        Assert.Contains("okunamadı", ex.Message);
    }

    [Fact]
    public void Read_MoreThanMaxRows_Throws()
    {
        var builder = new MemberWorkbookBuilder { NoteRowsAbove = 0 };
        for (var i = 0; i <= MemberImportOptions.MaxRows; i++)
        {
            builder.AddMember($"CFT-{i + 1}", "1", "Deneme", "1");
        }

        var ex = Assert.Throws<BadRequestException>(() => Read(builder));
        Assert.Contains("5000", ex.Message);
    }
}
