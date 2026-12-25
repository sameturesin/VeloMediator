# Yayın öncesi yapılacaklar

Bu maddeleri proje sahibi tamamlar. Hepsi bitmeden nuget.org'a hiçbir sürüm gönderilmez.

- [ ] **Kurumun yazılı izni.** Kodun açık kaynak ve Apache-2.0 ile yayımlanmasına izin veren imzalı yazı. Apache-2.0 patent izni de içerir; yazı bunu açıkça kapsasın.
- [ ] **Hak sahipliği.** Kodu görev kapsamında yazan kişilerin hakları kimde? Hukuk birimi yazılı cevap versin.
- [ ] **Telif sahibi adı.** `Copyright (c) <yıl> <ad>` satırında ve paketin `Authors` alanında görünecek. Pakete kuruma özel ad girmeyecekse burada nasıl bir ad kullanılacağı ayrıca kararlaştırılmalı.
- [ ] **`VeloMediator` marka araştırması.** TÜRKPATENT, EUIPO ve USPTO kayıtlarında yazılım sınıfları (9 ve 42).
- [ ] **nuget.org kuruluş hesabı.** Üyelerin hepsinde iki adımlı doğrulama açık olsun, en az iki yönetici bulunsun.
- [ ] **Trusted Publishing ilkesi.** nuget.org'da kuruluş adına, depo ve iş akışı dosyası adıyla tanımlanır. Özel depoda ilke önce 7 gün geçici etkindir; bu sürede yayın yapılmazsa yeniden başlatmak gerekir.
- [ ] **`VeloMediator.*` ad ön eki başvurusu.** Metni 3. aşamada hazırlanacak, başvuruyu proje sahibi yapar.
- [ ] **CLA metni için hukuk onayı.** Onaya kadar dışarıdan gelen pull request birleştirilmez.
- [ ] **Kurum içi deneme.** `1.0.0` kararlı sürümden önce en az bir gerçek projede kullanım.
- [ ] **Sürüme özel onay.** `dotnet nuget push` yalnız o sürüm için açıkça "yayımla" denirse çalışır. nuget.org'dan paket silinemez, yalnız listeden gizlenir.
