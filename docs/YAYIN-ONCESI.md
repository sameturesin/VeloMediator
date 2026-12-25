# Yayın öncesi yapılacaklar

Bu maddeleri proje sahibi tamamlar. Hepsi bitmeden nuget.org'a hiçbir sürüm gönderilmez.

- [ ] **Kurumun yazılı izni.** Kodun açık kaynak ve Apache-2.0 ile yayımlanmasına izin veren imzalı yazı. Apache-2.0 patent izni de içerir; yazı bunu açıkça kapsasın.
- [ ] **Hak sahipliği.** Kodu görev kapsamında yazan kişilerin hakları kimde? Hukuk birimi yazılı cevap versin.
- [x] **Telif sahibi adı.** Samet ÜRESİN (2026-12-25). README dosyasında ve paketlerin `Authors` ve `Copyright` alanlarında yazıyor. Yukarıdaki hak sahipliği maddesinin cevabı farklı çıkarsa yayımdan önce değiştirilir.
- [ ] **`VeloMediator` marka araştırması.** TÜRKPATENT, EUIPO ve USPTO kayıtlarında yazılım sınıfları (9 ve 42).
- [ ] **nuget.org kuruluş hesabı.** Üyelerin hepsinde iki adımlı doğrulama açık olsun, en az iki yönetici bulunsun.
- [ ] **Trusted Publishing ilkesi.** Değerler: iş akışı `.github/workflows/publish.yml`, GitHub ortamı `nuget`, depo `sameturesin/VeloMediator`, paket sahibi `sameturesin`, paket deseni `VeloMediator*`. Paket sahibi şu an kişisel hesap; kuruluş hesabı açılırsa ilke onun adına yeniden tanımlanır.
- [ ] **GitHub ortamı `nuget`.** Depoda Settings > Environments altında `nuget` adıyla açılmalı ve "Required reviewers" bölümüne siz eklenmelisiniz. Bu yapılmazsa sürüm etiketi onay beklemeden yayımlar.
- [ ] **Özel güvenlik bildirimi.** Settings > Advanced Security altında "Private vulnerability reporting" açılmalı. `SECURITY.md` bu forma yönlendirir.
- [ ] **`VeloMediator.*` ad ön eki başvurusu.** Metin aşağıda. İlk paket yayımlandıktan sonra gönderilmesi daha uygun; nuget.org sahibin kim olduğuna oradan bakar.
- [ ] **CLA metni için hukuk onayı.** Onaya kadar dışarıdan gelen pull request birleştirilmez.
- [ ] **Kurum içi deneme.** `1.0.0` kararlı sürümden önce en az bir gerçek projede kullanım.
- [ ] **Sürüme özel onay.** `dotnet nuget push` yalnız o sürüm için açıkça "yayımla" denirse çalışır. nuget.org'dan paket silinemez, yalnız listeden gizlenir.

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

1. `CHANGELOG.md` içinde "Unreleased" bölümü sürüm numarasını alır.
2. `main` üzerinde `v1.0.0-preview.1` gibi bir etiket oluşturulup gönderilir.
3. `publish.yml` derler, testleri koşar, paketleri yapar ve boş bir projede dener.
4. GitHub sizden `nuget` ortamı için onay ister. **Onay verdiğinizde paketler yayımlanır ve geri alınamaz.**
