# Test

Sorumlu: Yusuf Ali Başer · Backend: xUnit, ASP.NET Core `WebApplicationFactory`, SQLite (bellek içi), Testcontainers (PostgreSQL) · Frontend: Vitest

## Çalıştırma

Depo kök klasöründen:

```bash
dotnet test Backend.Tests          # backend
cd Frontend && npm ci && npm test  # frontend
```

Testler için Supabase bağlantısı, `user-secrets` veya `.env` gerekmez. Gerekli ayarlar test kodunun içinde sahte değerlerle verilir. PostgreSQL testleri için Docker gerekir; Docker yoksa bu testler hata vermez, atlanır.

Her iki test grubu da GitHub Actions CI hattında (`.github/workflows/ci.yml`) `main`'e gelen her commit'te ve açılan her pull request'te otomatik çalışır.

## Nasıl çalışır?

Testler iki türdür:

| Tür | Nasıl | Veritabanı |
|-----|-------|------------|
| **Birim testleri** | Bir sınıfı (ör. `JwtTokenService`) doğrudan çağırır. | Yok |
| **Uç nokta (entegrasyon) testleri** | `WebApplicationFactory` uygulamayı bellekte başlatır, testler gerçek HTTP istekleri gönderir ve durum kodunu/yanıt gövdesini kontrol eder. | Senaryoya göre |

Uç nokta testlerinde üç ayrı test ortamı (factory) kullanılır:

- **`ApiTestFactory`** (`Backend.Tests/Infrastructure/`): Veritabanına hiç ulaşmadan cevaplanan senaryolar içindir: yetki kontrolü, girdi doğrulama, bozuk cursor. Bağlantı dizesi bilerek ulaşılamayan bir adrese işaret eder; bir test yanlışlıkla veritabanına giderse hemen fark edilir. `CreateValidToken()` ve `CreateCustomToken()` ile geçerli, sahte veya süresi dolmuş token üretir.
- **`AuthTestFactory`** (`Endpoints/AuthEndpointsTests.cs`): Veritabanı gerektiren başarılı akışlar içindir. Her test bellekte yeni ve boş bir SQLite veritabanı açar (`EnsureCreated`), test bitince veritabanı silinir. Testler birbirinin verisini görmez.
- **`PostgresTestFactory`** (`Backend.Tests/Infrastructure/`): Bildirim üreten akışlar (takip, beğeni, yanıt) ve mesajlaşma içindir. `NotificationWriter` PostgreSQL'e özgü ham SQL kullandığı için bu akışlar SQLite'ta çalışmaz. Testcontainers ile Docker'da geçici bir PostgreSQL 15 açılır, `database/schema.sql` olduğu gibi uygulanır; tablo adları, `citext` ve kısıtlar gerçek veritabanıyla aynıdır. Tüm PostgreSQL testleri tek konteyneri paylaşır; her test kendi benzersiz kullanıcılarını oluşturduğu için birbirini etkilemez. Testler bitince konteyner silinir. `[DockerFact]` özniteliği Docker yoksa testi atlar.

Ayarlar `UseSetting` ile verilir; `Program.cs` `Jwt:Secret` değerini uygulama kurulurken okuduğu için `ConfigureAppConfiguration` ile verilen değerler oraya geç ulaşır.

## Test dosyaları

| Dosya | Kapsam |
|-------|--------|
| `Services/CursorEncodingTests.cs` | Cursor'ın URL-güvenli kodlanması ve geri çözülmesi; bozuk, boş, çok uzun girdide `null` dönmesi |
| `Services/TweetPagingTests.cs` | "Daha eski tweetler" filtresi; aynı zamanlı tweetlerde `Id` ile sıralama |
| `Services/JwtTokenServiceTests.cs` | Token içeriği (`sub`, kullanıcı adı), issuer/audience, 30 dk süre, yanlış anahtarla doğrulanamama |
| `Endpoints/AuthEndpointsTests.cs` | Kayıt/giriş girdi doğrulaması |
| `Endpoints/AuthFlowTests.cs` | Kayıt → token → korumalı uç nokta; giriş (kullanıcı adı/e-posta); tekrarlanan kullanıcı adı/e-posta (büyük/küçük harf duyarsız); şifrenin BCrypt ile saklanması ve yanıtta dönmemesi; yanlış şifre ve olmayan kullanıcı için `401` |
| `Endpoints/UserEndpointsTests.cs` | Olmayan profil `404`, tokensız profil güncelleme `401` |
| `Endpoints/ProfileAndFollowEndpointsTests.cs` | Tokensız takip/takipten çıkma; görünen ad, bio, konum uzunlukları; web sitesi ve avatar için yalnızca `http/https` (`javascript:` ve `data:` adresleri reddedilir); birden fazla hatanın birlikte bildirilmesi |
| `Endpoints/TweetFlowTests.cs` | Tweet atma (içerik kırpma, tam 280 emoji); id ile görüntüleme; genel/kişisel akışta ve profil sayacında görünme; kendi tweetini silme (soft delete), silinen tweetin akışlardan ve profil listesinden çıkması; başkasının tweetini silmeye çalışınca `403`; olmayan veya ikinci kez silinen tweet için `404` |
| `Endpoints/EmojiLengthTests.cs` | Görünen ad, bio ve konumda emojilerin tek karakter sayılması: sınırdaki değerler kabul, bir fazlası `400` (kayıt ve profil güncelleme) |
| `Endpoints/TweetEndpointsTests.cs` | Tokensız, sahte ve süresi dolmuş token; tweet içeriği 1-280 karakter (boşluk, `null`, 281 karakter, 281 emoji); geçersiz id biçimi |
| `Endpoints/FeedEndpointsTests.cs` | Tokensız kişisel akış; genel ve kişisel akışta bozuk cursor |
| `Endpoints/MessageEndpointsTests.cs` | Tokensız mesaj işlemleri; mesaj içeriği 1-1000 karakter; bozuk cursor |
| `Endpoints/NotificationEndpointsTests.cs` | Tokensız bildirim işlemleri; bozuk cursor; geçersiz bildirim id'si |
| `Endpoints/SocialFlowPostgresTests.cs` | **PostgreSQL:** takip (sayaçlar, listeler, bildirim, tekrar takip, kendini takip, ana akışa düşme/çıkma); beğeni (sayaç, bildirim, tekrar beğeni, kendi tweetinde bildirim olmaması, geri alma); yanıt (sayaç, liste, bildirim); bildirimleri tek tek/topluca okundu yapma, başkasının bildirimine `404`; mesajlaşma (okunmamış sayısı, sohbet listesi, okundu olma, iki taraftan sıralı görünme, kendine mesaj, olmayan kullanıcı, üçüncü kişinin sohbeti görememesi) |

### Frontend (`Frontend/tests/`)

Servisler gerçek backend'e gitmez; `fetch` taklit edilir (mock), `sessionStorage` ve `FormData` için `happy-dom` kullanılır.

| Dosya | Kapsam |
|-------|--------|
| `services/authService.test.js` | Kayıt/giriş isteğinin adresi ve gövdesi (alanların kırpılması, şifrenin kırpılmaması); başarıda token ve kullanıcının `sessionStorage`'a yazılması; doğrulama hatalarının birleştirilmesi; `401`, `500`, ağ hatası ve eksik `accessToken`; API adresi tanımsızken istek atılmaması |
| `services/tweetService.test.js` | Tweet atma (kırpma, `parentId`, doğrulama hatası, ağ hatası, girişsiz istek atmama); beğeni `PUT` / geri alma `DELETE`, `204` cevabı, id'nin URL için kodlanması; yanıtlar ve cursor; silme ve `403` |
| `services/feedService.test.js` | Genel akış (girişsiz, cursor, beklenmeyen format); kişisel akış (girişsiz istek atmama, token, bozuk cursor `400`, ağ hatası) |
| `services/profileService.test.js` | Profil getirme (kırpma, boş ad, `404`, eksik veri); profil tweetleri; profil güncelleme (boş alanların `null` gönderilmesi, doğrulama hatası); avatar yükleme (girişsiz/dosyasız istek atmama, yalnızca JPEG/PNG/WebP, 4 MB sınırı, `multipart` form verisi); takip `POST` / bırakma `DELETE`, `@` temizleme; takipçi/takip edilen listeleri; öneriler |

## Henüz test edilmeyenler

| Konu | Neden |
|------|-------|
| Kullanıcı önerileri ve avatar yükleme (backend) | Frontend birleşmesiyle eklenen `/api/users/suggestions` ve `/api/users/me/avatar` uç noktalarının backend testleri sıradaki iştir. |
| Frontend sayfaları (arayüz) | Sayfa ve bileşenlerin tarayıcıda uçtan uca denenmesi için manuel test senaryoları hazırlanacaktır. |

## Testlerin bulduğu hatalar

| Hata | Nasıl bulundu | Düzeltme |
|------|---------------|----------|
| Silinen tweetler akışlarda listeleniyordu (`docs/backend.md`'ye aykırı). | `TweetFlowTests`: tweet atılıp silindikten sonra genel akış kontrol edildi. `ProjectTweets` içindeki `IgnoreQueryFilters()` tüm sorgunun soft delete filtresini kapatıyordu. | `2e611bd`: `TweetPaging.ReadAsync` içine `DeletedAt == null` eklendi. |
| Profil alanlarında emojiler 2 karakter sayılıyordu. | Doğrulama kodu incelenirken fark edildi; tweet ve mesajda karakterler `EnumerateRunes()` ile sayılırken profilde `string.Length` kullanılıyordu. | `2e611bd`: `EnumerateRunes().Count()` kullanıldı; `EmojiLengthTests` ile doğrulandı. |

## Yapay zeka kullanımı

Testlerin taslakları Claude ile hazırlandı. Her test dosyası incelendi, Codespace'te `dotnet test` / `npm test` ile çalıştırıldı ve GitHub'a pull request ile gönderildi. Örneğin ilk denemede `Jwt:Secret` hatasıyla açılmayan uç nokta testleri, ayarların `ConfigureAppConfiguration` yerine `UseSetting` ile verilmesiyle düzeltildi.
