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
   * **Hesap ele geçirmeye karşı:** Aktif hesabı olan bir kullanıcının telefonu toplu işlemlerle (Excel) değiştirilemez; telefon değişikliği ayrı ve doğrulamalı bir işlemle yapılır (OTP o telefona gittiği için telefonu değiştiren, hesabı ele geçirebilir). Ayrıntı: ilke 10.
9. **Mali rol ataması iki adımlıdır** *(2026-12-03, kullanıcı kararı)*: İçinde en az bir **mali izin** bulunan rol "mali rol"dür (rol adına değil, izin içeriğine bakılır; bugünkü matrise göre Çiftçi dışındaki Çalışan, Kasiyer, Muhasebe ve Yönetim Kurulu). Admin bir kişiye mali rol atamayı **önerir**; atama ancak bir **Yönetim Kurulu** üyesi onaylayınca geçerli olur. Kurul reddedebilir, Admin bekleyen öneriyi geri çekebilir. **Kurulum istisnası** *(2026-12-04, kullanıcı kararı)*: sistemde hiç aktif Yönetim Kurulu üyesi yokken ilk Kurul üyesi kurulum yapılandırmasından (`Bootstrap:Board`) öneri/onay olmadan atanır; bu atama işlem kaydına "kurulum yapılandırmasıyla atandı" olarak yazılır ve Admin ile aynı kişi olamaz. Sonraki tüm mali rol atamaları öneri + Kurul onayı kuralına tabidir. (Geliştirme ortamındaki demo verisi hesapları da rolleri doğrudan alır; demo verisi production'da açılamaz.)
   * **Admin rolü ile mali rol aynı kişide birleşemez.** Sunucu bu birleşimi hem öneri hem onay anında reddeder.
   * Mali rolün **kaldırılması** yetki azalttığı için onay beklemez; Admin doğrudan yapar.
   * **Mali izin:** başkalarının mali verisini gören ya da değiştiren izinler: süt, sözleşme/fiyat girişi, alışveriş/borç, hakediş, mali raporlar, açılış bakiyesi ve Excel içe aktarma. **Yalnızca kendi kaydı (👤) kapsamındaki izinler ve fiyatları görme mali izin sayılmaz.** Hangi iznin mali olduğu izin kataloğunda işaretlenir ve testle bu belgeye bağlanır.
   * Bu tanımla Çiftçi rolü mali rol değildir; Admin doğrudan atar. Admin aynı zamanda üye (çiftçi) olabilir, çünkü Çiftçi rolüyle yalnızca kendi verisini görür.
   * **Neden:** Admin kendine ya da güvendiği birine mali rol vererek "Admin mali veriye erişemez" kuralını dolaylı yoldan aşmasın.
10. **Telefon değişikliği** *(2026-12-03, kullanıcı kararı)*: Ayrı bir izindir (Çalışan, Muhasebe); **Admin'de yoktur**. Kişinin telefonu yalnızca bu izinle değiştirilir (üye düzenleme ekranından değiştirilemez).
    * **Aktif hesapta:** yeni telefona SMS kodu gider, kod girilince değişiklik geçerli olur. Eski telefona "numaranız değiştirildi; siz yapmadıysanız kooperatife bildirin" SMS'i gider. Değişiklikten sonra **72 saat** boyunca yeni telefonla "PIN'imi unuttum" kullanılamaz; mevcut PIN çalışmaya devam eder.
    * **Henüz aktive edilmemiş hesapta:** değişiklik hemen geçerli olur (yeni telefona SMS kodu doğrulaması yine yapılır).
    * Telefon değiştirme yetkisi olan, telefonu değişecek kişiyi (üye ya da personel) ad ve maskeli TC ile arayabilir; rol ve hesap ayrıntılarını görmez.
    * **Neden:** Değişikliği yapan personel numarayı kendi telefonuyla değiştirirse SMS kodu ona gelir. Bekleme süresi ve eski telefona giden bildirim, gerçek sahibinin durumu fark edip itiraz etmesine zaman tanır.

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
| Excel'den içe aktarma (üye listesi, fiyat geçmişi, geçmiş süt kayıtları) ⁵ | | | | ✅ | | |
| Üyeyi pasifleştirme | | | | | ✅ | ✅ |
| Telefon numarasını değiştirme ⁶ | | ✅ | | ✅ | | |
| Kullanıcı ve rol yönetimi ⁷ | | | | | | ✅ |
| Mali rol atamasını onaylama ⁷ | | | | | ✅ | |

⁶ Ayrıntı: ilke 10. Aktif hesapta yeni telefona SMS doğrulaması, eski telefona bildirim, 72 saat "PIN'imi unuttum" beklemesi.

⁷ Admin mali rol atamasını yalnızca önerir; Yönetim Kurulu onaylayınca geçerli olur. Admin rolü mali bir rolle aynı kişide birleşemez (ilke 9).

¹ Kasiyer yalnızca satış yaparken üyeyi seçebilecek kadar bilgi görür (ad, üye no). TC ve telefon görmez.

### Süt

| İzin | Çiftçi | Çalışan | Kasiyer | Muhasebe | Yön. Kurulu | Admin |
| --- | --- | --- | --- | --- | --- | --- |
| Süt kayıtlarını görüntüleme | 👤 | ✅ | | ✅ | ✅ | |
| Günlük süt kaydı girme | | ✅ | | | | |
| Kendi girdiği süt kaydını **aynı gün içinde** düzeltme veya silme | | ✅ | | | | |
| Herhangi bir süt kaydını ekleme (geçmiş tarihli dahil), düzeltme veya silme (kilitli olmayan aylarda) | | | | ✅ | | |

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
* Kullanıcı yönetimi kararları: mali rol ataması Admin önerir + Yönetim Kurulu onaylar; Admin rolü mali rolle birleşemez (ilke 9). Telefon değişikliği ayrı izin, Admin'de yok; aktif hesapta yeni telefona SMS + eski telefona bildirim + 72 saat bekleme (ilke 10). Rol izinlerinin panelden düzenlenmesi şimdilik **yok**; izin matrisi bu belge ve kodla birlikte değişir.
