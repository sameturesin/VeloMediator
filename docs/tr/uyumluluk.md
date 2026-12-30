# Sürümler ve uyumluluk

Sürüm numaraları `1.0.0`'dan itibaren [Semantic Versioning](https://semver.org/) kurallarına uyar. Kısaca: 1.x içindeki bir güncelleme kodunuzda değişiklik gerektirmez.

| Bölüm | 1.x boyunca |
|---|---|
| Public tipler ve metotlar | Hiçbiri kaldırılmaz, değiştirilmez. Kodunuz derlenir; eski bir 1.x ile derlenmiş assembly'ler yeniden derlenmeden çalışır |
| Interface'ler, örneğin `ISender` veya `IAuditWriter` | Yeni üye gelebilir, ama hep varsayılan gövdesiyle. Kendi uygulamalarınız ve test sınıflarınız yine derlenir |
| Modüllerinizde üretilen kod | Daha yeni çalışma zamanı paketiyle çalışır. Çözümdeki bir projeyi ötekilerden önce güncelleyebilirsiniz |
| Hatasız kodunuzun davranışı | Belgelerde yazdığı gibi kalır. Belgeye aykırı bir şeyin düzeltilmesi uyumluluğu bozan değişiklik sayılmaz ve [değişiklik günlüğünde](../../CHANGELOG.md) yazar |
| Derleme uyarıları | Yeni uyarı gelebilir; `TreatWarningsAsErrors` açıksa derlemeyi durdurur. Yeni hata yalnız zaten çalışırken bozulacak kod için gelir |
| `VeloMediator.EntityFrameworkCore` tabloları | Yeni sütun veya tablo gelebilir. Değişiklik günlüğü bunu sürümün en başında söyler, migration'ı `dotnet ef migrations add` yazar. Sütun kaldırılmaz |
| Saklanan veri: outbox mesajları, idempotency anahtarları | Yeni sürümler okuyabilir. [Kendi mesaj tipleriniz](efcore.md#ad-ve-sürüm) sizin sorumluluğunuzdadır |
| İz, ölçüm, etiket adları ve hata kodları | Aynı kalır. Yenileri eklenebilir |
| .NET sürümleri | Microsoft'un desteklediği hiçbir sürüm bırakılmaz. Bırakmak yeni bir ana sürüm gerektirir |

Aşağıdakiler kapsam dışıdır, çünkü sizin kodunuz için değildir:

- `VeloMediator.Internal` ad alanı. Üretilen kod kullanır, bu yüzden yalnız o kod için uyumlu kalır
- hazır behavior'ların constructor'ları. Onları container çağırır ve yeni parametre alabilirler
- hata, uyarı, log ve üretilen dosyaların metni, mesaj haritasının biçimi

## Bir şeyin kaldırılması gerekirse

Önce bir ara sürümde `[Obsolete]` ile işaretlenir ve yerine ne kullanılacağı mesajda yazar. En erken bir sonraki ana sürümde kaldırılır.

## Hangi sürümler düzeltme alır

Son ana sürümün son ara sürümü. Bkz. [SECURITY.md](../../SECURITY.md).

Bütün VeloMediator paketlerinde aynı sürümü kullanın.
