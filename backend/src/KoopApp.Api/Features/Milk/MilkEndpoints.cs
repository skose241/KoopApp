using KoopApp.Api.Authorization;
using KoopApp.Api.Common.Cqrs;
using KoopApp.Api.Common.Errors;
using KoopApp.Api.Features.Members;
using KoopApp.Api.Features.Milk.Entry;
using KoopApp.Api.Features.Milk.Import;
using KoopApp.Api.Features.Milk.Records;
using KoopApp.Api.Features.Milk.Reports;

namespace KoopApp.Api.Features.Milk;

public sealed record SaveMilkBatchRequest(IReadOnlyList<MilkEntryInput> Entries);

public sealed record CorrectMilkRecordRequest(decimal QuantityKg, string Reason, string? Note = null);

public sealed record DeleteMilkRecordRequest(string Reason);

public static class MilkEndpoints
{
    public static IEndpointRouteBuilder MapMilkEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/milk").WithTags("Milk");

        // --- Giriş: vardiya tablosu ---
        // Çalışan "kayıt girme" (Create) ya da Muhasebe "her kaydı ekleme/düzeltme" (Edit.Any) izniyle; tarih kuralı handler'da.
        group.MapGet("/shift-sheet", async (
                DateOnly date, MilkShift shift,
                IQueryHandler<GetShiftSheetQuery, Outcome<ShiftSheetDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetShiftSheetQuery(date, shift), ct)).ToHttp(Results.Ok))
            .WithName("GetShiftSheet")
            .WithSummary("Vardiya tablosu: tarih + vardiya için AKTİF üyeler (ad, üye kodu; TC/telefon yok) ve varsa mevcut kayıtları.")
            .Produces<ShiftSheetDto>().Produces(StatusCodes.Status400BadRequest)
            .RequireAnyPermission(Permissions.MilkRecordsCreate, Permissions.MilkRecordsEditAny);

        group.MapPost("/records/batch", async (
                SaveMilkBatchRequest r, ICommandHandler<SaveMilkBatchCommand, Outcome<SaveMilkBatchResult>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new SaveMilkBatchCommand(r.Entries), ct)).ToHttp(Results.Ok))
            .WithName("SaveMilkBatch")
            .WithSummary("Toplu süt kaydı (vardiya tablosu / mobil eşitleme). SATIR BAZLI sonuç döner: geçerli satırlar kaydedilir, hatalı satırlar nedeniyle reddedilir; "
                         + "aynı clientRecordId tekrar gelirse yeniden yazılmaz, ilk sonuç döner (alreadySaved). İstek geçerliyse her zaman 200.")
            .Produces<SaveMilkBatchResult>().Produces(StatusCodes.Status400BadRequest)
            .RequireAnyPermission(Permissions.MilkRecordsCreate, Permissions.MilkRecordsEditAny);

        // --- Düzeltme / silme ---
        group.MapPut("/records/{id:guid}", async (
                Guid id, CorrectMilkRecordRequest r, ICommandHandler<CorrectMilkRecordCommand, Outcome<MilkRecordDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new CorrectMilkRecordCommand(id, r.QuantityKg, r.Note, r.Reason), ct)).ToHttp(Results.Ok))
            .WithName("CorrectMilkRecord")
            .WithSummary("Süt kaydını düzelt (miktar/not; gerekçe zorunlu). Çalışan yalnızca kendi girdiği ve girildiği gün içindeki kaydı; Muhasebe her kaydı. Eski/yeni değer audit'e yazılır.")
            .Produces<MilkRecordDto>().Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequireAnyPermission(Permissions.MilkRecordsEditOwnSameDay, Permissions.MilkRecordsEditAny);

        group.MapPost("/records/{id:guid}/delete", async (
                Guid id, DeleteMilkRecordRequest r, ICommandHandler<DeleteMilkRecordCommand, Outcome<bool>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new DeleteMilkRecordCommand(id, r.Reason), ct)).ToHttp(_ => Results.NoContent()))
            .WithName("DeleteMilkRecord")
            .WithSummary("Süt kaydını sil (gerekçe zorunlu; yumuşak silme, geçmişte audit'te kalır). Yetki kuralı düzeltmeyle aynıdır.")
            .Produces(StatusCodes.Status204NoContent).Produces(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status404NotFound).Produces(StatusCodes.Status409Conflict)
            .RequireAnyPermission(Permissions.MilkRecordsEditOwnSameDay, Permissions.MilkRecordsEditAny);

        // --- Personel görünümü: Milk.Records.View.All ---
        group.MapGet("/records", async (
                IQueryHandler<ListMilkRecordsQuery, MilkRecordPage> handler, CancellationToken ct,
                DateOnly from, DateOnly to, Guid? memberId = null, MilkShift? shift = null, int page = 1, int pageSize = 50) =>
                TypedResults.Ok(await handler.HandleAsync(new ListMilkRecordsQuery(from, to, memberId, shift, page, pageSize), ct)))
            .WithName("ListMilkRecords")
            .WithSummary("Süt kayıtları listesi (tarih aralığı, üye, vardiya filtresi; sayfalı; filtreye uyan toplam kg dahil).")
            .Produces<MilkRecordPage>().Produces(StatusCodes.Status400BadRequest)
            .RequirePermission(Permissions.MilkRecordsViewAll);

        group.MapGet("/daily", async (
                DateOnly from, DateOnly to, Guid? memberId,
                IQueryHandler<GetMilkDailyQuery, Outcome<MilkDailyDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetMilkDailyQuery(from, to, memberId), ct)).ToHttp(Results.Ok))
            .WithName("GetMilkDaily")
            .WithSummary("Günlük toplamlar (kg + bilgi amaçlı brüt tutar). memberId verilmezse tüm üyelerin toplamı.")
            .Produces<MilkDailyDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.MilkRecordsViewAll);

        group.MapGet("/monthly", async (
                string month, Guid memberId,
                IQueryHandler<GetMilkMonthlyQuery, Outcome<MilkMonthlyDto>> handler, CancellationToken ct) =>
                (await handler.HandleAsync(new GetMilkMonthlyQuery(month, memberId), ct)).ToHttp(Results.Ok))
            .WithName("GetMilkMonthly")
            .WithSummary("Bir üyenin aylık süt özeti ve RESMİ brüt kazancı (fiyat dönemlerine göre dökümlü; fiyatsız gün uyarısıyla). month = yyyy-MM.")
            .Produces<MilkMonthlyDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.MilkRecordsViewAll);

        group.MapGet("/monthly-totals", async (
                string month, IQueryHandler<GetMilkMonthlyTotalsQuery, MilkMonthlyTotalsDto> handler, CancellationToken ct) =>
                TypedResults.Ok(await handler.HandleAsync(new GetMilkMonthlyTotalsQuery(month), ct)))
            .WithName("GetMilkMonthlyTotals")
            .WithSummary("Ay için tüm üyelerin kg ve resmi brüt kazanç toplamları. month = yyyy-MM.")
            .Produces<MilkMonthlyTotalsDto>().Produces(StatusCodes.Status400BadRequest)
            .RequirePermission(Permissions.MilkRecordsViewAll);

        // --- Excel'den geçmiş süt kayıtları (Gunluk_Sut_Kayitlari): önizleme -> uygula. Muhasebe'nin içe aktarma izni VE her kaydı ekleme izni
        // (Edit.Any) gerekir: geçmiş tarihli süt yazan içe aktarma, bu yetkinin dolaylı yolu olmasın. ---
        group.MapPost("/import/preview", async (
                IFormFile file, IQueryHandler<PreviewMilkImportQuery, MilkImportReport> handler, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                return Results.Ok(await handler.HandleAsync(new PreviewMilkImportQuery(stream, file.FileName, file.Length), ct));
            })
            .WithName("PreviewMilkImport")
            .WithSummary("Süt kayıtları Excel'i önizleme: hiçbir şey yazmaz; satır satır Create/Unchanged/Error. Bilinmeyen üye kodu hatadır.")
            .Produces<MilkImportReport>().Produces(StatusCodes.Status400BadRequest)
            .DisableAntiforgery() // Çerez değil Bearer token kullanılır: CSRF riski yok.
            .RequirePermission(Permissions.MembersRecordsImport)
            .RequirePermission(Permissions.MilkRecordsEditAny);

        group.MapPost("/import", async (
                IFormFile file, ICommandHandler<ImportMilkCommand, MilkImportReport> handler, CancellationToken ct) =>
            {
                await using var stream = file.OpenReadStream();
                return Results.Ok(await handler.HandleAsync(new ImportMilkCommand(stream, file.FileName, file.Length), ct));
            })
            .WithName("ImportMilk")
            .WithSummary("Süt kayıtları Excel'ini uygula. Tek satırda bile hata varsa hiçbir şey yazılmaz (200 + applied=false). Tekrar yüklenebilir: aynı miktar atlanır, farklı miktar hata.")
            .Produces<MilkImportReport>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status409Conflict)
            .DisableAntiforgery()
            .RequirePermission(Permissions.MembersRecordsImport)
            .RequirePermission(Permissions.MilkRecordsEditAny);

        // --- Çiftçi görünümü: Milk.Records.View.Own (yalnızca kendi üyeliği; ekranı mobil fazında) ---
        group.MapGet("/me/daily", async (
                DateOnly from, DateOnly to, ICurrentMember me,
                IQueryHandler<GetMilkDailyQuery, Outcome<MilkDailyDto>> handler, CancellationToken ct) =>
                await me.GetMemberIdAsync(ct) is { } memberId
                    ? (await handler.HandleAsync(new GetMilkDailyQuery(from, to, memberId), ct)).ToHttp(Results.Ok)
                    : NoMembership())
            .WithName("GetMyMilkDaily")
            .WithSummary("Çiftçinin KENDİ günlük sütü (sabah/akşam) ve bilgi amaçlı günlük brüt tutarı.")
            .Produces<MilkDailyDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.MilkRecordsViewOwn);

        group.MapGet("/me/monthly", async (
                string month, ICurrentMember me,
                IQueryHandler<GetMilkMonthlyQuery, Outcome<MilkMonthlyDto>> handler, CancellationToken ct) =>
                await me.GetMemberIdAsync(ct) is { } memberId
                    ? (await handler.HandleAsync(new GetMilkMonthlyQuery(month, memberId), ct)).ToHttp(Results.Ok)
                    : NoMembership())
            .WithName("GetMyMilkMonthly")
            .WithSummary("Çiftçinin KENDİ aylık sütü ve resmi brüt kazancı. month = yyyy-MM.")
            .Produces<MilkMonthlyDto>().Produces(StatusCodes.Status400BadRequest).Produces(StatusCodes.Status404NotFound)
            .RequirePermission(Permissions.MilkRecordsViewOwn);

        return app;
    }

    private static IResult NoMembership()
        => ApiProblem.Result(StatusCodes.Status404NotFound, "Üyelik bulunamadı", "Hesabınıza bağlı bir üyelik kaydı yok.", ApiErrorCodes.NotFound);
}
