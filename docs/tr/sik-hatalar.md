# Sık yapılan hatalar

| Gördüğünüz | Nedeni | Yapılacak |
|---|---|---|
| Handler olduğu hâlde `VMED001` | Handler modülü olmayan bir projede veya başka yanıt tipi için yazılmış | Aynı derlemede VMED010 veya VMED003 arayın |
| Çalışırken `No handler is registered for ...` | Modül eklenmemiş, VMED011 uyarısı atlanmış | `m.AddModule<OModul>()` |
| `... was sent from the root service provider` | Scope yok; örneğin zamanlayıcıda veya `Program.cs` içinde | [Scope açın](mesajlar.md#ömürler) |
| Behavior çalışmıyor | Kısıtı mesajı dışarıda bırakıyor veya `AddBehavior` eksik | [Mesaj haritasına](izleme.md#mesaj-haritası) bakın |
| `Unable to resolve service for type ...` | Handler'ın bir bağımlılığı kayıtlı değil | Kaydedin. Açılışta yakalamak için `ValidateOnBuild` kullanın |
| `A second operation was started on this context` | Kendi yazdığınız iki görev aynı `DbContext` nesnesini kullanıyor, örneğin `Task.WhenAll` ile | Sırayla bekleyin veya scope açan `Parallel` stratejisini kullanın |
| Arka plan handler'ı yeni satırı görmüyor | Ayrı scope'ta, belki de kayıttan önce çalışıyor | `SaveChanges` sonrasında yayımlayın |
| Aynı doğrulama iki kez çalışıyor | Bir handler başka istek gönderiyor ([VMED015](../diagnostics/VMED015.md)) | İsteği değil, sınıfı paylaşın |
| Uygulama hemen kapanmıyor | Önce `Background` kuyruğu boşaltılıyor | `ShutdownTimeout` değerini kısaltın |
| Minimal API mesaj parametresini servis sanıyor | Aynı tip servis olarak da kaydedilmiş | Mesajları servis olarak kaydetmeyin veya parametreye `[FromBody]` yazın |
