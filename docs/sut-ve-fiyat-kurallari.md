# Süt ve Fiyat Kuralları (Faz 2)

> Durum: **kullanıcı tarafından onaylandı** (2026-12-04).
> Bu belge Faz 2'de kodlanacak süt kaydı, ürün/fiyat ve sözleşme kurallarını tanımlar. Kod bu belgeye göre yazılır; belge değişmeden kural değişmez.
> Yetkiler [`roller-ve-izinler.md`](roller-ve-izinler.md)'deki matristen gelir; burada yeniden tanımlanmaz.

## Kullanıcı kararları (2026-12-04)

* **Süt fiyatı herkese tek:** Kooperatifin çiftçiye ödediği tek bir süt birim fiyatı vardır, tarihli geçmişiyle tutulur. Yağ oranı/kaliteye göre fiyat ve süt firmasının kooperatife ödediği fiyat şimdilik yok.
* **Süt girişi vardiya tablosuyla:** Çalışan tarih + sabah/akşam seçer, tüm aktif üyeler tabloda listelenir, her satıra kg yazılır, tek seferde kaydedilir.
* **Çiftçi ekranı yalnızca mobilde:** Faz 2'de çiftçinin kendi süt/kazanç/fiyat verisini veren **API uçları** yazılır; ekranı mobil fazında yapılır. Web panelinde personel fiyat geçmişini ve grafiğini görür.
* **Excel'den yükleme Faz 2'de:** Fiyat geçmişi ve geçmiş süt kayıtları, üye yüklemesindeki gibi önizleme → onay adımlarıyla yüklenir.

## 1. Ürünler, sözleşmeler, fiyatlar

* **Ürün (fiyatlanan kalem):** Süt, her yem türü, her gübre/ilaç, sulama saati, makine kira saati ayrı birer üründür. Fiyat hizmet türüne değil **ürüne** bağlıdır (iki farklı yem türü iki ayrı ürün).
  * Alanlar: kod, ad, kategori (Süt, Yem, Gübre, İlaç, Su, Makine), birim (kg, çuval, adet, saat), sözleşmeli firma (isteğe bağlı), aktif/pasif.
  * Birimler `CLAUDE.md` "Verilen Hizmetlerdeki Tanımlamalar" ile aynıdır.
  * **Süt** sistemde tek ve sabit bir üründür (silinemez, pasifleştirilemez).
* **Firma / sözleşme:** firma adı, sözleşme başlangıç–bitiş tarihi, not. Prototipte yalnızca bilgi amaçlıdır; fiyat hesabını etkilemez.
* **Fiyat:** (ürün, geçerlilik başlangıç tarihi, birim fiyat). Bir fiyat, bir sonraki fiyatın başlangıcına kadar geçerlidir.
  * **Asla üzerine yazılmaz.** Yeni fiyat = yeni satır.
  * Aynı ürün için aynı başlangıç tarihli iki geçerli fiyat olamaz.
  * **İleri tarihli fiyat girilebilir** (örn. ay sonunda gelecek ayın fiyatı duyurulur).
  * **Yanlış girilen fiyat** düzeltilmez; Muhasebe gerekçe yazarak **iptal eder**, sonra doğrusunu girer. İptal edilen fiyat geçmişte "iptal" olarak görünür, hesaplarda kullanılmaz. (Faz 3'te: kilitli bir hakediş ayını etkileyen fiyat iptal edilemez.)
  * Birim fiyat `numeric(18,4)` (kuruşun altı da tutulabilir, örn. 18,7550 ₺/kg); tutarlar kuruşa yuvarlanır.

## 2. Süt kayıtları

* **Alanlar:** üye, tarih (Türkiye tarihi), vardiya (sabah/akşam), miktar (kg), giriş kaynağı (çalışan / cihaz / Excel), giren kişi, istemcide üretilen kayıt kimliği.
* **Bir üye için aynı gün ve vardiyada tek kayıt.** İkinci giriş yeni kayıt açmaz; mevcut kaydın düzeltilmesi gerekir.
* **Miktar:** 0'dan büyük, en fazla 2 ondalık (kg), makul üst sınır (tek vardiyada 2.000 kg — yanlış yazımı yakalamak için; aşılırsa kayıt reddedilir).
* **Süt vermeyen üye için kayıt açılmaz** (sıfır kayıt yok). Vardiya tablosunda boş bırakılan satır kaydedilmez.
* **Tarih:** gelecek tarihe kayıt yok. Çalışan **bugün ve dün** için kayıt girebilir (akşam vardiyası defterden ertesi sabah aktarılabilsin diye); daha eski tarihler için yalnızca Muhasebe girer.
* **Düzeltme / silme** (`roller-ve-izinler.md` ile aynı): Çalışan **kendi girdiği** kaydı **aynı gün içinde** düzeltir veya siler; sonrasında yalnızca Muhasebe. Her düzeltme/silme işlem kaydına (audit) eski–yeni değerle yazılır; silmede gerekçe zorunludur. (Faz 3'te: kilitli hakediş ayındaki kayıt değiştirilemez.)
* Vardiya tablosunda yalnızca **aktif** üyeler listelenir.
* **Çift kayıt önleme:** Her kayıt istemcide üretilen benzersiz bir kimlik taşır; aynı kimlikle tekrar gönderilen kayıt ikinci kez yazılmaz, ilk sonuç döner. (Mobil offline eşitleme Faz 6'da bunun üzerine kurulur.)

## 3. Süt kazancı hesabı

* Her süt kaydı **kendi tarihinde geçerli olan** süt fiyatıyla değerlenir.
* **Aylık brüt kazanç:** ay içindeki kayıtlar, geçerli oldukları fiyat dönemlerine göre gruplanır; her grup için `toplam kg × fiyat` hesaplanıp **kuruşa yuvarlanır**, gruplar toplanır. Ay içinde fiyat değişmediyse sonuç örnek Excel'deki `aylık toplam kg × fiyat` ile birebir aynıdır.
* **Günlük kazanç** bilgi amaçlıdır: o günün toplam kg × o günün fiyatı, kuruşa yuvarlanır. Günlüklerin toplamı aylık brütten birkaç kuruş farklı olabilir; resmi tutar aylıktır.
* Yuvarlama: kuruşa, yarım değerde sıfırdan uzağa (`MidpointRounding.AwayFromZero`).
* Fiyatı olmayan bir tarihteki süt kaydı girilebilir ama kazancı "fiyat tanımlı değil" olarak gösterilir; aylık özet bu durumu uyarı olarak belirtir.
* Faz 2'de yalnızca **brüt** süt kazancı hesaplanır; kesintiler ve net ödeme Faz 3'tedir.

## 4. Görünümler

* **Personel (web):** fiyat listesi + fiyat geçmişi grafiği (ürün seçilerek); vardiya tablosu ile süt girişi; süt kayıtları listesi (tarih aralığı, üye, vardiya filtresi) ve günlük/aylık toplamlar.
* **Çiftçi (API, ekranı mobilde):** kendi günlük ve aylık süt miktarı ve brüt kazancı; ürün fiyat geçmişi.

## 5. Excel'den yükleme (yalnızca Muhasebe)

* Örnek dosyadaki `Sozlesme_ve_Fiyatlar` ve `Gunluk_Sut_Kayitlari` sayfaları biçiminde.
* Üye yüklemesindeki gibi: **önizleme → onay**, hepsi-ya-da-hiçbiri, zararlı dosya korumaları aynen.
* Süt kayıtları üyeye **üye koduyla** bağlanır; bilinmeyen üye kodu hata satırıdır.
* **Tekrar yüklenebilir:** aynı üye + tarih + vardiya için aynı miktar zaten varsa atlanır; **farklı miktar** varsa sessizce üzerine yazılmaz, hata satırı olarak gösterilir (düzeltme elle yapılır).
* Fiyatlar: aynı ürün + başlangıç tarihi + aynı fiyat varsa atlanır; farklı fiyat varsa hata satırı. Bilinmeyen ürün önizlemede "yeni ürün oluşturulacak" olarak gösterilir.
* Yüklenen süt kayıtlarının giriş kaynağı "Excel"dir; Excel'deki "giren çalışan" bilgisi not olarak saklanır.
