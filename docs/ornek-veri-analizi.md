# Örnek Veri Analizi (`kooperatif-ornek.xlsx`)

> Kaynak dosya kişisel veri içerebileceği için **repoda tutulmaz** (`.gitignore`). Bu belge yalnızca dosyanın **yapısını** ve ondan çıkan **iş kurallarını** içerir; isim, TC, telefon gibi hiçbir kişisel veri buraya kopyalanmaz.
>
> İncelenen tarih: 2026-12-03. Dosya Kasım 2026'nın bir aylık işleyişini örnekliyor: 15 üye, ~870 süt kaydı, 62 hizmet hareketi, 29 market/borç fişi.

## Sayfalar ve sistemdeki karşılıkları

| Sayfa | İçerik | Sistemdeki karşılığı | Faz |
| --- | --- | --- | --- |
| `Ciftci_Uye_Listesi` | Üye kayıtları (ilk yükleme / OTP aktivasyon şablonu) | Üye + kullanıcı hesabı, açılış bakiyesi | 1 |
| `Sozlesme_ve_Fiyatlar` | Ürün/hizmet, birim, fiyat, sözleşmeli firma, geçerlilik başlangıcı + 6 aylık fiyat geçmişi | Sözleşme ve tarihli fiyat kayıtları | 2 |
| `Gunluk_Sut_Kayitlari` | Tarih, vardiya, üye, miktar, giriş kaynağı, giren çalışan | Süt kayıtları | 2 |
| `Market_ve_Nakit_Borc` | Fiş, tarih, üye, işlem türü, geçici açıklama, tutar, kasiyer | Alışveriş/borç hareketleri | 3 |
| `Ay_Sonu_Mahsuplasma` | Üye bazında aylık hakediş tablosu (formüllerle) | Aylık hakediş hesabı | 3 |
| `Hizmet_ve_Siparisler` | Yem/gübre/ilaç/sulama/makine hareketleri, talep kanalı, onaylayan | Talepler ve teslimatlar | 4–5 |
| `Depo_Stok_Durumu` | Stok, kritik eşik, stok durumu | Depo stoğu | 4 |

## Üye listesi sütunları (Faz 1 içe aktarma)

| Excel sütunu | Sistemdeki alan | Not |
| --- | --- | --- |
| Üye Kodu (`CFT-001`) | `MemberCode` | Kooperatifin kendi üye numarası, benzersiz. Diğer tüm sayfalar üyeye bu kodla bağlanıyor → içe aktarmada **eşleştirme anahtarı**. |
| TC Kimlik No | `NationalId` (şifreli + arama için hash) | KVKK kuralı. İçe aktarmada TC algoritması (kontrol haneleri) doğrulanır. |
| Adı Soyadı | `FullName` | |
| Cep Telefonu (`05xx...`) | `PhoneNumber` | Tek biçime çevrilir (`+905xxxxxxxxx`). OTP bu numaraya gider. |
| Mahalle / Mevki | `Neighborhood` | Su bölge kısıtlarıyla ileride ilişkilendirilebilir. |
| Hesap Durumu | — (alınmaz) | Sistem durumu; yeni sistemde her üye "aktivasyon bekliyor" olarak başlar. |
| Önceki Dönem Devir Borcu (₺) | Açılış bakiyesi (mali kayıt) | İlk ayın hakedişinde "önceki aydan devir" olarak düşülür. |

**Önemli:** Örnek dosyadaki TC numaraları gerçek TC algoritmasına uymuyor (uydurma oldukları için beklenen durum). Testlerde algoritmaya uyan sahte TC'ler üretilecek; gerçek içe aktarmada geçersiz TC'li satır hata olarak raporlanacak.

## Excel formüllerinden çıkan hakediş kuralı

`Ay_Sonu_Mahsuplasma` sayfasındaki formüller, `CLAUDE.md`'deki işleyişle örtüşüyor:

```text
Brüt süt kazancı   = Aylık toplam süt (kg) × süt birim fiyatı
Toplam kesinti     = Yem + Gübre + İlaç + Sulama + Makine + Market veresiye + Nakit borç + Önceki aydan devir
Net ödenecek       = max(0, Brüt − Toplam kesinti)
Sonraki aya devir  = max(0, Toplam kesinti − Brüt)
```

Bu tablo, Faz 3'te hakediş hesabının **kabul testi** olarak kullanılacak: sistemin aynı girdilerle Excel'le aynı sonucu üretmesi beklenir.

**Excel'den farkı (karar, 2026-12-03):** Excel ayın tamamını tek bir fiyatla hesaplıyor. Sistemde ise her süt/hizmet kaydı **kendi tarihinde geçerli olan fiyatla** hesaplanır (ay ortasında fiyat değişirse 1–15 eski, 16–30 yeni fiyat). Ay içinde fiyat değişmediği sürece sonuç Excel'le aynıdır.

## Örnek dosyaya göre alınan kararlar (2026-12-03)

* **Sulama sınırı iki katmanlı:** hem tek seferlik sınır (örn. 4 saat aralıksız) hem aylık toplam sınır (örn. 15 saat/ay). İkisini de kooperatif ayarlar.
* **Nakit borç iki adımlı:** muhasebe onaylar, kasiyer kasadan öder ve fişi girer (Excel'deki "Kasiyer / Onaylayan" sütunu bunu yansıtıyor).
* **Fiyat:** kayıt tarihindeki geçerli fiyat kullanılır (yukarıya bakın).
* **Çalışanlar tek "Çalışan" rolünde:** Görev ayrımı (süt/saha, depo/sulama) izinlere yansıtılmaz; kim neyi yaptı işlem kaydında görünür. Gerekirse ileride rol bölünür, kod değişmez.

## Diğer gözlemler

* **Süt kaydı:** Sabah/akşam vardiyası ve **giriş kaynağı** (`MANUEL_CALISAN` / `OTOMATIK_CIHAZ`) var. Cihazdan otomatik giriş şimdiden veri modelinde yer almalı.
* **Çalışanlar üye listesinde yok.** Excel'de üç çalışan görevle birlikte geçiyor (Süt/Saha, Depo/Sulama, Market/Kasa). Çalışan hesapları ayrıca oluşturulacak.
* **Talep kanalı:** "Çiftçi Mobil Uygulama" ve "Çalışan Vekaleti" → "kimin adına" bilgisinin önemini doğruluyor.
* **Fiyat ürün bazında:** İki farklı yem türü var (besi/süt yemi ve buzağı yemi); fiyat "hizmet türü"ne değil **ürüne** bağlı tutulmalı.
* **Market açıklaması geçici:** Açıklama sonraki ay temizlenir, tutar kalır (`CLAUDE.md` ile aynı).
* **Depo:** Kritik eşik altına düşen ürün için uyarı ("KRİTİK STOK - SİPARİŞ VER").
