# Hakediş ve Borç Kuralları (Faz 3)

> Durum: **taslak — proje 2026-12-04 durduruldu; onaylanmadı, kodlanmadı.** Yeni mimaride referans olarak kullanılabilir.
> Faz 3'te kodlanacak hizmet hareketleri, market veresiyesi, nakit borç, borç kısıtı ve aylık hakediş kurallarını tanımlar. Kod bu belgeye göre yazılır.
> Yetkiler [`roller-ve-izinler.md`](roller-ve-izinler.md)'den gelir. Fiyat ve süt kazancı kuralları [`sut-ve-fiyat-kurallari.md`](sut-ve-fiyat-kurallari.md)'dedir.

## Kullanıcı kararları (2026-12-04)

* **Hizmet defteri Faz 3'te:** Yem, gübre, ilaç, sulama ve makine bedelleri "hizmet hareketi" olarak şimdiden tutulur. Faz 3'te Muhasebe elle ya da Excel'den girer; Faz 4'teki siparişler ve rezervasyonlar da aynı deftere yazar.
* **Market verisi kasa uygulamasından gelir:** Kasiyer barkodla satışı kooperatifin **mevcut kasa uygulamasında** yapar; bizim sistemde fiş elle girilmez. Alışveriş ve borç bilgileri kasa uygulamasından çekilir. Kasa uygulamasının veriyi nasıl verdiği (dosya / API) **kooperatife sorulacak**; şimdilik **esnek dosya yükleme** (Excel/CSV, sütunlar eşleştirilebilir) yapılır, API varsa sonra ona geçilir.
* **Bizde tutulan market kaydı = fiş tutarı + kısa açıklama.** Ürün satırları saklanmaz. Açıklama sonraki ay silinir, tutar kalır.
* **Borç kısıtı:** Geçmiş kayıtlara göre çiftçi önümüzdeki 2 ayda da eksi bakiyede kalacaksa borç verilmez (§4). Kısıt **nakit borç ve veresiye** için geçerlidir. Sağlanmazsa **engellenir**; Yönetim Kurulu gerekçe yazarak tek seferlik istisna tanıyabilir. Veresiye kasa uygulamasında yapıldığı için kontrol bir **sorgu ekranıyla** yapılır (§4).
* **Nakit borç:** onay bizde (Muhasebe, kısıt kontrollü), ödeme kasada; kasadan gelen ödeme bizdeki onayla eşleştirilir (§3).
* **Ödeme takibi:** Onaylanan hakedişte Muhasebe her çiftçi için "ödendi" işaretler (tarih + yöntem: elden / banka). Banka entegrasyonu yok.

## 1. Hizmet hareketleri

* **Alanlar:** üye, tarih, ürün (Faz 2 ürün listesinden; süt hariç), miktar (ürünün biriminde), birim fiyat ve tutar, not, giren kişi, kaynak (elle / Excel / ileride sipariş).
* **Tutar** = miktar × **hareket tarihinde geçerli** birim fiyat, kuruşa yuvarlanır (yarımda sıfırdan uzağa). Birim fiyat kayda yazılır, sonradan fiyat değişse de kayıt değişmez.
* **Fiyatı tanımlı olmayan tarihte hizmet hareketi girilemez** (borçlandırma fiyatsız olamaz). Süt kaydından farkı budur.
* Miktar > 0; en fazla 2 ondalık.
* Girme, düzeltme ve silme (gerekçeli, soft delete, audit): Muhasebe. Kilitli ayda değişiklik yok.

## 2. Market veresiye (kasa uygulamasından)

* **Satış kasa uygulamasında** barkodla yapılır. Bizim sisteme kasa verisi **yüklenir**: Excel/CSV dosyası, önizleme → onay, hepsi-ya-da-hiçbiri.
* **Sütun eşleştirme:** Kasa dosyasının biçimi henüz bilinmediği için yükleme ekranında sütunlar eşleştirilir (fiş no, tarih-saat, üye, işlem türü veresiye/nakit borç, tutar, açıklama/ürünler, kasiyer). Eşleştirme kaydedilir, sonraki yüklemelerde yeniden sorulmaz.
* **Üye eşleşmesi** üye koduyla yapılır (kasa uygulamasının üyeyi nasıl tanıdığı kooperatife sorulacak). Eşleşmeyen satır hata olur.
* **Fiş no tekildir:** aynı fiş tekrar yüklenirse atlanır; aynı fiş farklı tutarla gelirse hata satırı olur (sessizce üzerine yazılmaz).
* **Açıklama:** Kasadan gelen ürün adları kısa açıklama olarak saklanır (en fazla 200 karakter, gerisi kesilir).
* **Yükleme yetkisi:** Kasiyer ve Muhasebe. Kasiyer yalnızca yükleme sonucunu görür (kaç fiş, hangi satırlar hatalı); üyelerin bakiyesini görmez.
* **Düzeltme / silme:** yalnızca Muhasebe, gerekçeli, audit'li (asıl düzeltme kasa uygulamasında yapılır; bizdeki kayıt ona göre güncellenir). Kilitli ayda değişiklik yok.
* **Açıklama temizliği:** Bir ayın hakedişi Kurul tarafından onaylanınca o ayın fiş açıklamaları silinir; tutar, tarih, üye ve kasiyer kalır. (CLAUDE.md: "diğer ay ürün açıklaması kaybolmalıdır".) Audit kayıtlarında da açıklama yalnızca "değişti" olarak tutulur.
* Kısıtı aşan bir veresiye fişi yüklenirse (kasada sorgu yapılmamış ya da sonucu dikkate alınmamış) kayıt yine alınır (olmuş bir işlemdir) ama Muhasebe'ye **uyarı** olarak listelenir.

## 3. Nakit borç (avans)

* **Akış:** Muhasebe talebi bizim sistemde girer ve onaylar (tek adım; çiftçinin mobilden talep etmesi mobil fazında). Onay anında borç kısıtı kontrol edilir (§4).
* Kasiyer **onaylı ve ödenmemiş** borçların listesini bizim sistemde görür (üye adı, üye no, onaylı tutar, son geçerlilik); ödemeyi kasa uygulamasında yapar.
* Kasa verisi yüklenince nakit borç satırları bizdeki onaylarla **eşleştirilir**: aynı üye, onay geçerlilik süresi içinde, tutar ≤ onaylı tutar → onay "ödendi" olur.
* **Onaysız ya da onayı aşan ödeme** kayıt olarak alınır (para çıkmıştır) ama Muhasebe'ye **uyarı** olarak listelenir.
* **Borç, ödendiği tarihin ayına** yazılır (hakedişte o ayın kesintisi).
* Onaylanıp ödenmemiş talep Muhasebe tarafından gerekçeyle iptal edilebilir. Onaylanıp 7 gün içinde ödenmeyen talep kendiliğinden düşer (kısıt yeniden kontrol edilmeden eski onayla para çıkmasın diye).

## 4. Borç kısıtı

* **Bu ayki durum** = önceki aydan devir (− borç ya da 0) + bu ay şimdiye kadarki brüt süt kazancı − bu ayki hizmet, market ve nakit borç kesintileri − bekleyen (onaylı, ödenmemiş) nakit borçlar.
* **Tahmini aylık net** = son 3 **onaylanmış** hakediş ayında (brüt süt − tüm kesintiler, devir hariç) değerlerinin ortalaması. 3'ten az onaylı ay varsa olanların ortalaması; hiç yoksa 0.
* **Kural:** `bu ayki durum − istenen tutar + 2 × tahmini aylık net ≥ 0` ise borç verilir; değilse **engellenir**.
* **Gösterim:**
  * Muhasebe onay ekranında hesabın ayrıntısını görür (durum, tahmin, sonuç).
  * **Veresiye sorgu ekranı (Kasiyer):** Kasiyer veresiye satıştan önce üyeyi arar ve satış tutarını girer; yalnızca **"uygun" / "uygun değil — muhasebeye başvurun"** cevabını görür, tutar/bakiye görmez. Her sorgu kaydedilir (kim, hangi üye, ne zaman, sonuç).
  * Sorgunun doğruluğu yüklenmiş son kasa verisine bağlıdır; ekranda son yükleme zamanı gösterilir.
* **Kurul istisnası:** Yönetim Kurulu bir üye için gerekçeli, **tek seferlik** istisna tanır: en fazla tutar ve son geçerlilik tarihi (en çok 7 gün). Kısıtı geçemeyen bir veresiye sorgusunda ya da nakit borç onayında kullanılır ve tükenir (sorgu "uygun — Kurul istisnası" döner). Hepsi audit'lidir.

## 5. Aylık hakediş

* **Dönem:** takvim ayı. Her kayıt kendi tarihinin ayına aittir (nakit borç: ödeme tarihi).
* **Hesap** (örnek Excel `Ay_Sonu_Mahsuplasma` ile aynı):
  ```text
  Brüt süt kazancı  = Faz 2 aylık brüt (fiyat dönemlerine göre)
  Toplam kesinti    = Hizmetler (yem, gübre, ilaç, su, makine) + Market veresiye + Nakit borç + Düzeltmeler + Önceki aydan devir
  Net ödenecek      = max(0, Brüt − Toplam kesinti)
  Sonraki aya devir = max(0, Toplam kesinti − Brüt)
  ```
* İlk ayın "önceki aydan devir"i, Faz 1'deki **açılış bakiyesidir** (`AsOfPeriod` = düşüleceği ilk ay).
* **Akış:**
  1. **Muhasebe hazırlar** (taslak): tüm üyeler için hesaplanır; taslak istenildiği kadar yeniden hesaplanabilir. Fiyatsız süt günü varsa uyarı gösterilir.
  2. **Kurul onaylar** ya da gerekçeyle **geri gönderir**. Onayda o anki taslak değerler dondurulur (üye başına ayrıntı satırlarıyla saklanır).
  3. Onaylanan ay **kilitlenir**: o aya ait süt, hizmet, market, nakit borç ve düzeltme kayıtları değiştirilemez/silinemez; o ayı etkileyen fiyat iptal edilemez. (Faz 2'deki `IMilkPeriodLock` kontrol noktası bu kilide bağlanır.)
  4. Ay **sırayla** onaylanır: bir ay, önceki ay onaylanmadan onaylanamaz (devir zinciri).
* **Kilit sonrası düzeltme:** Muhasebe, açık bir ayda gerekçeli **düzeltme kaydı** girer (üye, tutar + ya da −, gerekçe, hangi aya ilişkin olduğu). Hakedişte kesintiye eklenir (− tutar çiftçi lehinedir).
* **Ödendi işareti:** Onaylanmış hakedişte, neti > 0 olan her üye için Muhasebe "ödendi" işaretler (tarih, yöntem: elden / banka, isteğe bağlı not). Geri alınabilir (gerekçeli, audit'li).
* **Para:** her yerde `decimal` / `numeric`; tutarlar kuruşa yuvarlı tutulur.

## 6. Görünümler ve çıktılar

* **Muhasebe / Kurul (web):** hakediş ekranı (ay seçimi, üye listesi: brüt, kesinti kalemleri, net, devir, ödeme durumu; taslak/onay/geri gönderme); üye ayrıntısı; market ve nakit borç listeleri; hizmet hareketleri; düzeltme kayıtları; Kurul istisnaları.
* **Kasiyer (web):** veresiye uygunluk sorgusu; onaylı nakit borç listesi; kasa dosyası yükleme.
* **Muhasebe uyarı listesi:** kısıtı aşan veresiye, onaysız/onayı aşan nakit borç ödemesi, eşleşmeyen satırlar.
* **Çiftçi (API, ekranı mobilde):** kendi aylık hakediş dökümü (onaylı aylar), bu ayın tahmini durumu, kendi market/borç/hizmet hareketleri.
* **PDF:** üye başına aylık hakediş dökümü ve kooperatif aylık özet raporu (QuestPDF).

## 7. Excel'den yükleme (yalnızca Muhasebe)

* Kasa verisi §2'deki gibi (sütun eşleştirmeli). Örnek dosyadaki `Market_ve_Nakit_Borc` sayfası hazır bir eşleştirme şablonu olarak sunulur.
* Hizmet hareketleri: örnek dosyadaki `Hizmet_ve_Siparisler` sayfası biçiminde; Faz 2'deki gibi önizleme → onay, hepsi-ya-da-hiçbiri, tekrar yüklenebilir (aynı kayıt atlanır, farklı değer hata).
* Excel'den gelen geçmiş kayıtlar borç kısıtına tabi değildir (olmuş işlemlerdir); kilitli aya yükleme yapılamaz.
* **Kabul testi:** örnek Excel'in `Ay_Sonu_Mahsuplasma` sayfasındaki sonuçlar, aynı girdilerle sistemin hesabıyla birebir karşılaştırılır (testte sahte veriyle aynı yapı kurulur; gerçek dosya repoya girmez).

## 8. İzin değişiklikleri (`roller-ve-izinler.md`'ye işlenecek)

| İzin | Kimde |
| --- | --- |
| Hizmet hareketi girme / düzeltme | Muhasebe |
| Kasa verisi yükleme | Kasiyer, Muhasebe |
| Veresiye uygunluk sorgusu | Kasiyer |
| Onaylı nakit borç listesini görme | Kasiyer, Muhasebe |
| Herhangi bir veresiye fişini / nakit borcu düzeltme, iptal | Muhasebe |
| Düzeltme kaydı girme | Muhasebe |
| Hakediş "ödendi" işaretleme | Muhasebe |
| Borç kısıtı istisnası tanıma | Yönetim Kurulu |
| Hakedişi geri gönderme | Yönetim Kurulu |

> **Mevcut matristen kalkanlar:** "Alışveriş (veresiye) işlemi girme" ve "Onaylanmış nakit borcu ödeme (fiş girme)" Kasiyer izinleri; bunların yerini kasa verisi yükleme ve sorgu izinleri alır.

## Kooperatife sorulacaklar

Kasa uygulamasıyla ilgili sorular: [`kooperatife-sorulacaklar.md`](kooperatife-sorulacaklar.md).
