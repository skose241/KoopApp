# Roller ve İzinler

> Durum: **Onaylandı (2026-12-03).** Faz 1'de bu belgeye göre kodlanır. Değişiklik gerekirse önce bu belge güncellenir, sonra kod.

## Temel ilkeler

1. **İzin tabanlı yapı:** Sistemde yetki kontrolü her zaman **izin** üzerinden yapılır (örn. `Milk.Record.Create`), asla rol adı üzerinden yapılmaz. Rol, yalnızca bir **izin paketidir**.
   * **Neden:** Kooperatif ileride "muhasebe de süt girebilsin" gibi bir değişiklik isterse kod değişmez; yalnızca rolün izin paketi güncellenir.
2. **Bir kişi birden fazla role sahip olabilir.** Köyde bir çalışan aynı zamanda süt veren bir üye (çiftçi) olabilir. Kişinin izinleri, rollerinin izinlerinin birleşimidir.
3. **Kapsam (scope):** Bazı izinler "kendi kaydı" ile "tüm kayıtlar" arasında ayrılır. Çiftçi yalnızca **kendi** süt kaydını, borcunu, talebini görür.
4. **Kendi kaydı üzerinde işlem serbesttir:** Bir kişi, yetkisi varsa kendisiyle ilgili işlemleri de yapabilir (örn. hem çalışan hem çiftçi olan kişi kendi su başvurusunu yerleştirebilir). Sistem bunu engellemez.
   * **Neden:** Kooperatifte bazı işleri tek kişi yürütür; onu onaylayacak ikinci bir kişi yoktur ve engelleme işi kilitler. Denetim, aşağıdaki işlem kaydı ile sağlanır: bu tür işlemler kayıtta açıkça görülebilir.
5. **İşlem kaydı (audit):** Veri değiştiren her işlemde **kim yaptı**, **kimin adına yaptı**, **ne zaman** ve **eski/yeni değer** saklanır. Bu kayıtlar silinemez ve düzenlenemez. Sistemin denetim mekanizması budur.
   * **Kişisel veri istisnası (KVKK):** Ad, telefon gibi kişisel alanlar değiştiğinde kayda yalnızca **"değişti"** bilgisi yazılır (kim, ne zaman, hangi alan); eski/yeni değer yazılmaz. TC hiç yazılmaz. Mali değerler (tutarlar) eski/yeni değerleriyle tam yazılır.
   * **Neden:** Silinemez kayıtta kişisel veri tutulursa, KVKK kapsamındaki silme/anonimleştirme talepleri yerine getirilemez.
6. **Rol izinlerini kim değiştirir:** Yalnızca Admin, yönetim kurulunun talebiyle. Her değişiklik işlem kaydına düşer.
7. **İki aşamalı onay (para işlemleri):** Aylık hakediş muhasebe tarafından hazırlanır, yönetim kurulu tarafından onaylanınca kesinleşir ve o ay kilitlenir. Kilitli aydaki hiçbir mali kayıt değiştirilemez; düzeltme gerekirse sonraki aya **düzeltme kaydı** olarak girilir.
   * **Neden:** Çiftçiye ödeme yapıldıktan sonra geçmiş ayın değişmesi, ödenen tutarla sistemdeki tutarın tutmamasına yol açar.
8. **Admin mali veriye erişemez:** Admin yalnızca teknik yönetim yapar (kullanıcı/rol, sistem ayarları). Süt, borç ve hakediş verilerini göremez ve değiştiremez. Mali düzeltmeleri muhasebe yapar.
   * **Neden:** Teknik erişimi olan kişinin aynı zamanda para kayıtlarını değiştirebilmesi kötüye kullanıma ve hataya açık bir kapı olur.
   * **Dolaylı yollar da kapalıdır:** Admin'in mali veriye dolaylı ulaştığı işlemlere de izin verilmez (örn. açılış bakiyesi içeren Excel içe aktarma). Rol yönetimi yazılırken sunucu, Admin rolüne mali izin eklenmesini **reddetmelidir**.
   * **Hesap ele geçirmeye karşı:** Aktif hesabı olan bir kullanıcının telefonu toplu işlemlerle (Excel) değiştirilemez; telefon değişikliği ayrı ve doğrulamalı bir işlemle yapılır (OTP o telefona gittiği için telefonu değiştiren, hesabı ele geçirebilir).

## Roller

| Rol | Kısa tanım |
| --- | --- |
| **Çiftçi** | Kooperatif üyesi. Kendi süt, kazanç, borç ve talep bilgilerini görür, talep oluşturur. (Mobil) |
| **Çalışan** | Günlük süt verisini girer, talepleri onaylar/yerleştirir, çiftçi adına işlem yapar, depo teslimatlarını yapar. (Mobil + web) |
| **Kasiyer** | Alışveriş merkezinde veresiye satışları girer; muhasebenin onayladığı nakit borcu kasadan öder ve fişini girer. (Web/mobil) |
| **Muhasebe** | Sözleşme ve fiyat verilerini girer, nakit borcu onaylar, hakedişi hazırlar, mali kayıtları düzeltir. (Web) |
| **Yönetim Kurulu** | Raporları ve tüm mali verileri görür, aylık hakedişi onaylayıp kesinleştirir, kooperatif kurallarını belirler. (Web) |
| **Admin** | Teknik sorumlu. Kullanıcı/rol yönetimi ve sistem ayarları. Mali veriye erişimi yoktur. (Web) |

## İzin matrisi

İşaretler: ✅ = var · 👤 = yalnızca kendi kaydı · boş = yok

### Üyeler ve kullanıcılar

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Üye bilgilerini görüntüleme | 👤 | ✅ | ✅ ¹ | ✅ | ✅ | ✅ |
| Üye ekleme/düzenleme | | | | ✅ | | ✅ |
| Excel'den üye içe aktarma ⁵ | | | | ✅ | | |
| Üyeyi pasifleştirme | | | | | ✅ | ✅ |
| Kullanıcı ve rol yönetimi | | | | | | ✅ |

¹ Kasiyer yalnızca satış yaparken üyeyi seçebilecek kadar bilgi görür (ad, üye no). TC ve telefon görmez.

### Süt

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Süt kayıtlarını görüntüleme | 👤 | ✅ | | ✅ | ✅ | |
| Günlük süt kaydı girme | | ✅ | | | | |
| Kendi girdiği süt kaydını **aynı gün içinde** düzeltme | | ✅ | | | | |
| Herhangi bir süt kaydını düzeltme (kilitli olmayan aylarda) | | | | ✅ | | |

### Sözleşme, fiyat ve hizmet dönemleri

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Güncel fiyatları ve fiyat geçmişini görme | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| Sözleşme ve fiyat girme | | | | ✅ | | |
| Hizmet dönemlerini ve su/makine kurallarını tanımlama | | | | | ✅ | |

### Talepler (yem, gübre/ilaç, su, makine)

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Talep oluşturma | 👤 | ✅ (çiftçi adına) | | | | |
| Talepleri görüntüleme | 👤 | ✅ | | ✅ | ✅ | |
| Talep onaylama / su yerleştirme / makine onayı | | ✅ | | | | |
| Depoda teslim edildi olarak işaretleme | | ✅ | | | | |

### Alışveriş merkezi, borç ve depo

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Alışveriş/borç hareketlerini görme | 👤 | | ✅ ² | ✅ | ✅ | |
| Alışveriş (veresiye) işlemi girme | | | ✅ | | | |
| Nakit borç (avans) onaylama | | | | ✅ | | |
| Onaylanmış nakit borcu ödeme (fiş girme) ⁴ | | | ✅ | | | |
| Depo stoğunu görme | ✅ | ✅ | ✅ | ✅ | ✅ | ✅ |
| Stok giriş/çıkış kaydı | | ✅ | | ✅ | | |

² Kasiyer yalnızca kendi girdiği alışveriş işlemlerini görür.

⁵ Excel içe aktarma açılış bakiyesi (mali veri) içerdiği için yalnızca Muhasebe'dedir; Admin'den 2026-12-03 incelemesi sonrası kaldırıldı.

⁴ Kasiyer yalnızca muhasebenin onayladığı bir nakit borç talebini ödeyebilir; onaysız nakit borç girilemez. Ödenen tutar onaylanan tutarı aşamaz.

### Hakediş ve raporlar

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Hakediş dökümünü görme | 👤 | | | ✅ | ✅ | |
| Aylık hakedişi hesaplatma ve hazırlama (taslak) | | | | ✅ | | |
| Hakedişi onaylama ve ayı kilitleme | | | | | ✅ | |
| Raporlar ve Excel/PDF dışa aktarma | | | | ✅ | ✅ | |

### Sistem

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| İşlem kayıtlarını (audit) görüntüleme | | | | | ✅ | ✅ ³ |
| SMS gönderimi ve bildirim ayarları | | | | | | ✅ |
| Sistem ayarları | | | | | | ✅ |

³ Admin yalnızca teknik işlem kayıtlarını (giriş, rol değişikliği vb.) görür; mali kayıtların eski/yeni değerlerini görmez.

## Alınan kararlar (2026-12-03)
* Süt kaydı düzeltme: çalışan kendi girdiğini aynı gün içinde düzeltir; sonrasında yalnızca muhasebe düzeltir.
* Hakediş: muhasebe hazırlar, yönetim kurulu onaylar; onaylanan ay kilitlenir.
* Alışveriş merkezi için ayrı **Kasiyer** rolü. Nakit borç iki adımlı: **muhasebe onaylar, kasiyer kasadan öder** ve fişi girer.
* Admin mali verilere erişemez; yalnızca teknik yönetim yapar.
* Çıkar çatışması kuralı **uygulanmaz**: yetkisi olan kişi kendisiyle ilgili işlemi de yapabilir. Denetim işlem kaydı (audit) ile sağlanır.
* Faz 1 incelemesi sonrası: Excel içe aktarma yalnızca Muhasebe'de; audit'te kişisel alanlar için yalnızca "değişti" yazılır; aktif hesabın telefonu Excel'le değiştirilemez; Admin rolüne mali izin eklenemez (sunucu kuralı).
