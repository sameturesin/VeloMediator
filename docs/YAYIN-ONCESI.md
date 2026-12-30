# Yayın öncesi yapılacaklar

Bu maddeleri proje sahibi tamamlar. Hepsi bitmeden nuget.org'a hiçbir sürüm gönderilmez. İstisnalar kendi maddelerinde yazar: ad ön eki ilk paketten sonra, gerçek projede deneme `1.0.0` kararlı sürümden önce, CLA ise dışarıdan ilk katkıdan önce tamamlanır.

- [x] **Yazılı izin.** Gerekmiyor: proje sahibi bunun kişisel bir proje olduğunu, mesai dışında kendi bilgisayarında yazıldığını ve kişisel yazılımı kısıtlayan bir sözleşme veya iş yeri kuralı bulunmadığını bildirdi (2026-12-28). Görev kapsamında yazılmış kod eklenirse izin yeniden gerekir; Apache-2.0 patent izni de içerdiği için yazı bunu açıkça kapsamalıdır.
- [x] **Hak sahipliği.** Haklar proje sahibinde: Samet ÜRESİN. Dayanağı, sahibin yukarıdaki beyanıdır.
- [x] **Telif sahibi adı.** Samet ÜRESİN (2026-12-25). README dosyasında ve paketlerin `Authors` ve `Copyright` alanlarında yazıyor.
- [x] **`VeloMediator` marka araştırması.** TÜRKPATENT, EUIPO ve USPTO kayıtlarında yazılım sınıfları (9 ve 42). İlk arama 2026-12-28'de TMview üzerinde yapıldı: adında "VeloMediator" geçen marka bulunmadı; ofis veya sınıf süzgeci görünmüyordu. "Velo" gibi benzer adlar aranmadı. Proje sahibi bu aramayı yeterli buldu (2026-12-28).
- [x] **nuget.org hesabı.** Proje sahibi, iki adımlı doğrulaması açık olan kişisel hesabı `sameturesin` ile yayımlamayı seçti (2026-12-28). Kuruluş hesabı açılırsa üyelerin hepsinde iki adımlı doğrulama açık olsun, en az iki yönetici bulunsun.
- [x] **Trusted Publishing ilkesi.** nuget.org'da tanımlı ve etkin (2026-12-25). Değerler: iş akışı `.github/workflows/publish.yml`, GitHub ortamı `nuget`, depo `sameturesin/VeloMediator`, paket sahibi `sameturesin`, paket deseni `VeloMediator*`. Paket sahibi şu an kişisel hesap; kuruluş hesabı açılırsa ilke onun adına yeniden tanımlanır.
- [x] **GitHub ortamı `nuget`.** Açıldı, onaylayan `sameturesin` (2026-12-28, `build/check-approval.sh` ile de doğrulandı). Depoda Settings > Environments altında `nuget` adıyla açılmalı ve "Required reviewers" bölümüne siz eklenmelisiniz. Onaylayan kişi yoksa sürüm akışı daha başta durur (`build/check-approval.sh`).
- [x] **Özel güvenlik bildirimi.** Açık (2026-12-28). Settings > Advanced Security altında "Private vulnerability reporting". `SECURITY.md` bu forma yönlendirir.
- [x] **`VeloMediator.*` ad ön eki başvurusu.** nuget.org `VeloMediator` ön ekini `sameturesin` adına ayırdı (2026-12-28). Gönderilen metin aşağıda.
- [ ] **CLA metni için hukuk onayı.** Onaya kadar dışarıdan gelen pull request birleştirilmez.
- [x] **Gerçek projede deneme.** `1.0.0` için proje sahibi, örnek projedeki denemeyi yeterli buldu (2026-12-30). İki sunucu, 24 kez durdurma, PostgreSQL ve SQL Server ile toplam 4.746 sipariş: kayıp veya çift kayıt yok. İlk denemede bir sunucu stack overflow ile kapandı; hata düzeltildi ve deneme baştan yapıldı. Başkasının yazdığı bir uygulamada deneme henüz yok.
- [ ] **Sürüme özel onay.** `1.0.0-preview.1` için verildi ve yayımlandı (2026-12-28). `1.0.0-preview.2` için verildi (2026-12-28) ve yayımlandı (2026-12-29). `1.0.0-preview.3` için verildi ve yayımlandı (2026-12-29). `1.0.0-preview.4` için verildi ve yayımlandı (2026-12-30). `1.0.0` için verildi ve yayımlandı (2026-12-30). `1.1.0` için verildi ve yayımlandı (2026-12-31). Her yeni sürüm için yeniden gerekir. `dotnet nuget push` yalnız o sürüm için açıkça "yayımla" denirse çalışır. nuget.org'dan paket silinemez, yalnız listeden gizlenir.
- [ ] **Depo tanıtımı (isteğe bağlı).** Deponun ana sayfasında About bölümü: "A mediator for .NET that finds your handlers at compile time". Konular: `dotnet`, `csharp`, `mediator`, `cqrs`, `source-generator`, `aot`.

## Ad ön eki başvurusunun metni

Alıcı: `account@nuget.org`. nuget.org hesabına kayıtlı e-posta adresinden gönderin.

> Subject: Package ID prefix reservation: VeloMediator
>
> Hello,
>
> I would like to reserve the package ID prefix `VeloMediator` and `VeloMediator.*` for the nuget.org owner `sameturesin`.
>
> - The prefix is the name of our open source project, https://github.com/sameturesin/VeloMediator. The packages are published from that repository with Trusted Publishing.
> - It is not a common word.
> - The project is a family of packages (`VeloMediator`, `VeloMediator.Abstractions`, `VeloMediator.Testing`, `VeloMediator.Templates`, with more to come). They run code generators at build time, so a foreign package under the same name could harm users.
>
> Please keep the prefix closed for other owners.
>
> Thank you.

## Sürüm çıkarma

İlk sürümün numarası `1.0.0-preview.1`.

1. `CHANGELOG.md` içinde sürümün kendi bölümü olur. Bölüm yoksa akış durur.
2. README ve kılavuzdaki sürüm numaraları güncellenir.
3. GitHub'da Releases > "Draft a new release" sayfasında `main` üzerinde `v1.0.0-preview.1` gibi bir etiket oluşturulur. Komut satırından etiket göndermek de olur.
4. `publish.yml` onaylayan kişi olduğunu denetler, derler, testleri koşar, paketleri yapar ve boş projelerde dener.
5. GitHub sizden `nuget` ortamı için onay ister. **Onay verdiğinizde paketler yayımlanır ve geri alınamaz.**
6. Yayımdan sonra akış, GitHub'daki sürüm sayfasına sürüm notlarını yazar; sayfa yoksa açar.
7. Paketleme, her kitaplığı `1.0.0` ile karşılaştırır (`src/Directory.Build.props`). 1.x içinde uyumluluğu bozan bir paket oluşmaz.
