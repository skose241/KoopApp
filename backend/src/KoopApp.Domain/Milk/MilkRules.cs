namespace KoopApp.Domain.Milk;

/// <summary>Süt kaydı girişinde tarihin durumu (docs/sut-ve-fiyat-kurallari.md §2).</summary>
public enum EntryDateCheck
{
    Allowed,

    /// <summary>Gelecek tarihe kayıt yok.</summary>
    InFuture,

    /// <summary>Çalışan yalnızca bugün ve dün girebilir; daha eskisi yalnızca "her kaydı düzenleyebilen" (Muhasebe) girer.</summary>
    TooOldForEmployee,
}

/// <summary>Süt kaydı kuralları: veritabanından bağımsız, doğrudan test edilir.</summary>
public static class MilkRules
{
    /// <summary>Tek vardiyada üye başına üst sınır (kg). Yanlış yazımı (ör. 540 yerine 5400) yakalamak içindir.</summary>
    public const decimal MaxKgPerShift = 2000m;

    public const int MaxNoteLength = 500;

    public enum QuantityCheck
    {
        Valid,

        /// <summary>0 ya da negatif (süt vermeyen üye için kayıt açılmaz).</summary>
        NotPositive,

        /// <summary>İkiden fazla ondalık basamak.</summary>
        TooManyDecimals,

        TooLarge,
    }

    public static QuantityCheck CheckQuantity(decimal kg)
    {
        if (kg <= 0)
        {
            return QuantityCheck.NotPositive;
        }

        if (decimal.Round(kg, 2) != kg)
        {
            return QuantityCheck.TooManyDecimals;
        }

        return kg > MaxKgPerShift ? QuantityCheck.TooLarge : QuantityCheck.Valid;
    }

    /// <param name="canBackdate">Çağıran her kaydı ekleyip düzeltebiliyorsa (Milk.Records.Edit.Any) true.</param>
    public static EntryDateCheck CheckEntryDate(DateOnly date, DateOnly today, bool canBackdate)
    {
        if (date > today)
        {
            return EntryDateCheck.InFuture;
        }

        // Dün dahil: akşam vardiyası defterden ertesi sabah aktarılabilsin.
        return canBackdate || date >= today.AddDays(-1) ? EntryDateCheck.Allowed : EntryDateCheck.TooOldForEmployee;
    }

    /// <summary>
    /// Çalışanın kendi kaydını düzeltme/silme hakkı: yalnızca kendi girdiği ve KAYDIN GİRİLDİĞİ gün (Türkiye) içinde.
    /// (Kaydın tarihine değil giriş anına bakılır: dünün kaydı bugün girildiyse bugün düzeltilebilir.)
    /// </summary>
    public static bool IsOwnSameDayEdit(Guid? enteredByUserId, Guid actingUserId, DateTime createdAtUtc, DateOnly today)
        => enteredByUserId == actingUserId && TurkeyTime.DateOfUtc(createdAtUtc) == today;
}
