# TUR085 · Aday ayrıntıları için erişilebilirlik kabulü

Android (TalkBack ve fiziksel klavye) ve Windows (Narrator ve klavye) için ayrı kanıt tutun. Yalnız sentetik envanter ve belgeler kullanın. Uygulama sürümünü, commit'i, işletim sistemi sürümünü ve erişilebilirlik aracını kaydedin.

| Kontrol | Uygulama | Beklenen sonuç |
|---|---|---|
| 1. Boş envanter | Ayrıntısı olmayan bir çalışma alanı açın. | Ayrıntı düğmesi ve liste odak sırasında bulunmaz. İlk özet yoksa eski envanter uyarısı görünmez. |
| 2. Açma ve kapatma | Aday içeren sentetik envanterde klavyeyle düğmeye gidin. Enter veya Boşluk ile açın. Ayrıntılara ilerleyip kaydırın. Düğmeye dönüp kapatın. | Düğmenin etiketi eylemi belirtir. Açık liste klavyeyle erişilebilir. Kapalı liste odak sırasında bulunmaz. |
| 3. Ekran okuyucu | Düğmeyi açıp kapatın ve açık listeye ilerleyin. | Uygun yerelleştirilmiş düğme etiketi, ayrıntı başlığı ve salt okunur içerik duyulur. Android durum bilgisi açık/kapalı değişir. |
| 4. Eski envanter | Önceki sonuç görünürken güvenli sentetik bir yenilemenin başarısız veya geçersiz olması durumunu gözlemleyin. | Uyarı, ayrıntılardan önce görünür. Ekran okuyucu duyurusu ayrı kaydedilir. Açık liste korunur. |
| 5. Başarılı yenileme | Geçerli envanteri yeniden yükleyin. | Uyarı kalkar ve liste kapanır. Odak ayrıntılardaysa aç/kapat düğmesine, aday kalmadıysa yenileme düğmesine gider. Başka bir denetimdeki odak yerinde kalır. |
| 6. Yerelleştirme | 2–5. kontrolleri TR ve EN için tekrarlayın. | Başlık, eylem ve uyarı seçilen dilde sunulur. |

Her kontrol için PASS, FAIL veya NOT RUN kaydedin. Yalnız gözlenen davranışı doğrulanmış sayın. Kaynak kontrolleri yerleşimi ve işaretlemeyi, birim ve başsız testler yenileme durumunu kapsar. Ekran okuyucu duyurusu, odak akışı ve gerçek arayüz davranışı cihazda doğrulanır. Fiziksel kabul bu turda NOT RUN.

Orijinallere yazılmaz. Otomatik geri yükleme ve fiziksel silme kapalıdır.
