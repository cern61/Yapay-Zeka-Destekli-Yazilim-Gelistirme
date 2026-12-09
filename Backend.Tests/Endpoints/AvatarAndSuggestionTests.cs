using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Backend.Contracts;
using Backend.Data;
using Backend.Models;
using Backend.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Backend.Tests.Endpoints;

// Avatar yükleme (POST /api/users/me/avatar) ve kullanıcı önerileri (GET /api/users/suggestions).
// Doğrulama senaryoları veritabanına gitmeden ApiTestFactory ile,
// başarılı akışlar İpek'in SQLite'lı AuthTestFactory'si ile test edilir.
// Supabase Storage'a gerçek istek atılmaz: IHttpClientFactory sahte bir sunucuyla değiştirilir.
public class AvatarAndSuggestionTests : IClassFixture<ApiTestFactory>
{
    private const string Password = "GucluSifre123";
    private const string SupabaseUrl = "https://test.supabase.co";

    // Gerçek dosya imzaları (dosyanın ilk baytları)
    private static readonly byte[] PngHeader = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegHeader = [0xFF, 0xD8, 0xFF, 0xE0];
    private static readonly byte[] GifHeader = "GIF89a"u8.ToArray();

    private readonly ApiTestFactory _apiFactory;

    public AvatarAndSuggestionTests(ApiTestFactory apiFactory) => _apiFactory = apiFactory;

    private static byte[] Image(byte[] header, int totalSize = 1024)
    {
        var bytes = new byte[totalSize];
        header.CopyTo(bytes, 0);
        return bytes;
    }

    private static MultipartFormDataContent AvatarForm(byte[] content, string contentType, string fieldName = "file")
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, fieldName, "avatar" } };
    }

    private HttpClient AuthorizedApiClient()
    {
        var client = _apiFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", ApiTestFactory.CreateValidToken());
        return client;
    }

    private static async Task<string?> MessageOf(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.TryGetProperty("message", out var message) ? message.GetString() : null;
    }

    private static async Task<(HttpClient Client, AuthResponse Auth)> RegisterAsync(
        WebApplicationFactory<Program> factory, string username)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(username, "Test " + username, $"{username}@example.com", Password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, auth);
    }

    // SQLite test veritabanı + sahte Supabase Storage
    private static WebApplicationFactory<Program> FactoryWithFakeStorage(
        AuthTestFactory baseFactory, FakeStorageHandler storage) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Supabase:Url", SupabaseUrl);
            builder.UseSetting("Supabase:SecretKey", "test-secret-key");
            builder.ConfigureTestServices(services =>
                services.AddSingleton<IHttpClientFactory>(new FakeHttpClientFactory(storage)));
        });

    // ================= Avatar: doğrulama (veritabanı gerekmez) =================

    [Fact]
    public async Task UploadAvatar_WithoutToken_ReturnsUnauthorized()
    {
        var client = _apiFactory.CreateClient();

        var response = await client.PostAsync("/api/users/me/avatar", AvatarForm(Image(PngHeader), "image/png"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task UploadAvatar_NotMultipart_ReturnsBadRequest()
    {
        var response = await AuthorizedApiClient().PostAsJsonAsync("/api/users/me/avatar", new { file = "abc" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Multipart/form-data bekleniyor.", await MessageOf(response));
    }

    [Fact]
    public async Task UploadAvatar_WithoutFileField_ReturnsBadRequest()
    {
        var response = await AuthorizedApiClient().PostAsync("/api/users/me/avatar",
            AvatarForm(Image(PngHeader), "image/png", fieldName: "baska_alan"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Fotoğraf seçilmedi.", await MessageOf(response));
    }

    [Fact]
    public async Task UploadAvatar_EmptyFile_ReturnsBadRequest()
    {
        var response = await AuthorizedApiClient().PostAsync("/api/users/me/avatar", AvatarForm([], "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Fotoğraf seçilmedi.", await MessageOf(response));
    }

    [Fact]
    public async Task UploadAvatar_LargerThan4MB_ReturnsBadRequest()
    {
        var response = await AuthorizedApiClient().PostAsync("/api/users/me/avatar",
            AvatarForm(Image(PngHeader, 4 * 1024 * 1024 + 1), "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Fotoğraf en fazla 4 MB olabilir.", await MessageOf(response));
    }

    [Theory]
    [InlineData("image/gif")]
    [InlineData("application/pdf")]
    [InlineData("text/plain")]
    public async Task UploadAvatar_UnsupportedType_ReturnsBadRequest(string contentType)
    {
        var response = await AuthorizedApiClient().PostAsync("/api/users/me/avatar",
            AvatarForm(Image(GifHeader), contentType));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Yalnızca JPEG, PNG ve WebP dosyaları kabul edilir.", await MessageOf(response));
    }

    [Fact]
    public async Task UploadAvatar_FakeImage_IsRejectedBySignatureCheck()
    {
        // Güvenlik: "image/png" diye gönderilen ama içi resim olmayan dosya reddedilmeli.
        var fakePng = "<script>alert(1)</script>"u8.ToArray();

        var response = await AuthorizedApiClient().PostAsync("/api/users/me/avatar", AvatarForm(fakePng, "image/png"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Dosya içeriği geçerli bir görsel değil.", await MessageOf(response));
    }

    [Fact]
    public async Task UploadAvatar_DeclaredTypeDoesNotMatchContent_ReturnsBadRequest()
    {
        // JPEG olduğunu söyleyen ama aslında PNG olan dosya
        var response = await AuthorizedApiClient().PostAsync("/api/users/me/avatar",
            AvatarForm(Image(PngHeader), "image/jpeg"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Dosya içeriği geçerli bir görsel değil.", await MessageOf(response));
    }

    // ================= Avatar: başarılı yükleme (SQLite + sahte Supabase) =================

    [Fact]
    public async Task UploadAvatar_ValidPng_UploadsToStorageAndUpdatesProfile()
    {
        using var baseFactory = new AuthTestFactory();
        var storage = new FakeStorageHandler(HttpStatusCode.OK);
        using var factory = FactoryWithFakeStorage(baseFactory, storage);
        var (client, auth) = await RegisterAsync(factory, "ali_test");
        var userFolder = auth.User.Id.ToString("N");

        var response = await client.PostAsync("/api/users/me/avatar", AvatarForm(Image(PngHeader), "image/png"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = (await response.Content.ReadFromJsonAsync<UserProfile>())!;
        Assert.StartsWith($"{SupabaseUrl}/storage/v1/object/public/avatars/{userFolder}/", profile.AvatarUrl);
        Assert.EndsWith(".png", profile.AvatarUrl);

        // Supabase'e giden istek: doğru adres, anahtar ve içerik türü
        var request = Assert.Single(storage.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.StartsWith($"{SupabaseUrl}/storage/v1/object/avatars/{userFolder}/", request.Url);
        Assert.Equal("test-secret-key", request.ApiKey);
        Assert.Equal("Bearer test-secret-key", request.Authorization);
        Assert.Equal("image/png", request.ContentType);
        Assert.Equal(1024, request.BodyLength);

        // Yeni avatar profilde de görünmeli
        var savedProfile = await client.GetFromJsonAsync<UserProfile>("/api/users/ali_test");
        Assert.Equal(profile.AvatarUrl, savedProfile!.AvatarUrl);
    }

    [Fact]
    public async Task UploadAvatar_ValidJpeg_GetsJpgExtension()
    {
        using var baseFactory = new AuthTestFactory();
        var storage = new FakeStorageHandler(HttpStatusCode.OK);
        using var factory = FactoryWithFakeStorage(baseFactory, storage);
        var (client, _) = await RegisterAsync(factory, "ali_test");

        var response = await client.PostAsync("/api/users/me/avatar", AvatarForm(Image(JpegHeader), "image/jpeg"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = (await response.Content.ReadFromJsonAsync<UserProfile>())!;
        Assert.EndsWith(".jpg", profile.AvatarUrl);
    }

    [Fact]
    public async Task UploadAvatar_StorageFails_ReturnsServerErrorAndKeepsOldAvatar()
    {
        using var baseFactory = new AuthTestFactory();
        var storage = new FakeStorageHandler(HttpStatusCode.InternalServerError);
        using var factory = FactoryWithFakeStorage(baseFactory, storage);
        var (client, _) = await RegisterAsync(factory, "ali_test");

        var response = await client.PostAsync("/api/users/me/avatar", AvatarForm(Image(PngHeader), "image/png"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test-secret-key", body);   // gizli anahtar hata mesajında sızmamalı
        var profile = await client.GetFromJsonAsync<UserProfile>("/api/users/ali_test");
        Assert.Null(profile!.AvatarUrl);
    }

    // ================= Kullanıcı önerileri =================

    [Fact]
    public async Task Suggestions_WithoutToken_ReturnsUnauthorized()
    {
        var response = await _apiFactory.CreateClient().GetAsync("/api/users/suggestions");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Suggestions_ExcludeSelfAndFollowedUsers_SortedByUsername()
    {
        using var factory = new AuthTestFactory();
        var (client, me) = await RegisterAsync(factory, "ali_test");
        var (_, followed) = await RegisterAsync(factory, "can_test");
        await RegisterAsync(factory, "veli_test");
        await RegisterAsync(factory, "ayse_test");

        // Takip kaydı doğrudan veritabanına eklenir (takip uç noktası SQLite'ta çalışmayan bildirim kodunu tetikler).
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Follows.Add(new Follow { FollowerId = me.User.Id, FollowingId = followed.User.Id });
            await db.SaveChangesAsync();
        }

        var suggestions = await client.GetFromJsonAsync<List<UserSummary>>("/api/users/suggestions");

        Assert.Equal(new[] { "ayse_test", "veli_test" }, suggestions!.Select(user => user.Username));
    }

    [Fact]
    public async Task Suggestions_ReturnAtMostFiveUsers()
    {
        using var factory = new AuthTestFactory();
        var (client, _) = await RegisterAsync(factory, "ali_test");
        foreach (var name in new[] { "u1_test", "u2_test", "u3_test", "u4_test", "u5_test", "u6_test", "u7_test" })
        {
            await RegisterAsync(factory, name);
        }

        var suggestions = await client.GetFromJsonAsync<List<UserSummary>>("/api/users/suggestions");

        Assert.Equal(new[] { "u1_test", "u2_test", "u3_test", "u4_test", "u5_test" },
            suggestions!.Select(user => user.Username));
    }

    [Fact]
    public async Task Suggestions_WhenNoOtherUsers_ReturnsEmptyList()
    {
        using var factory = new AuthTestFactory();
        var (client, _) = await RegisterAsync(factory, "ali_test");

        var suggestions = await client.GetFromJsonAsync<List<UserSummary>>("/api/users/suggestions");

        Assert.Empty(suggestions!);
    }

    // ================= Sahte Supabase Storage =================

    public sealed record CapturedRequest(
        HttpMethod Method, string Url, string? ApiKey, string? Authorization, string? ContentType, int BodyLength);

    // Supabase'e gidecek HTTP isteklerini yakalar ve verilen durum koduyla cevap verir.
    public sealed class FakeStorageHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            Requests.Add(new CapturedRequest(
                request.Method,
                request.RequestUri!.ToString(),
                request.Headers.TryGetValues("apikey", out var keys) ? keys.Single() : null,
                request.Headers.Authorization?.ToString(),
                request.Content?.Headers.ContentType?.MediaType,
                body.Length));
            return new HttpResponseMessage(status) { Content = new StringContent("{}") };
        }
    }

    private sealed class FakeHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
