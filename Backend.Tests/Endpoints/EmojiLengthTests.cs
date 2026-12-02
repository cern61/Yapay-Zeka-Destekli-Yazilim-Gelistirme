using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Backend.Contracts;

namespace Backend.Tests.Endpoints;

// Görünen ad, bio ve konumda karakter sınırları emoji dahil "görünen karakter" (rune) olarak sayılmalı.
// Bir emoji C#'ta 2 char yer kaplar; eskiden .Length kullanıldığı için emojili profiller haksız yere
// reddediliyordu. Bu testler 2e611bd düzeltmesini doğrular.
// İpek'in AuthTestFactory'si kullanılır: her test bellekte yeni ve boş bir SQLite veritabanı açar.
public class EmojiLengthTests
{
    private const string Password = "GucluSifre123";

    private static string Emojis(int count) => string.Concat(Enumerable.Repeat("😀", count));

    private static async Task<HttpClient> RegisterAndLoginAsync(AuthTestFactory factory)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("ali_test", "Ali Test", "ali@example.com", Password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private static async Task AssertValidationErrorFor(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty(field, out _),
            $"Yanıtta '{field}' alanı için doğrulama hatası bekleniyordu.");
    }

    // ---- Kayıt: görünen ad 1-50 karakter ----

    [Fact]
    public async Task Register_DisplayNameWith50Emojis_IsAccepted()
    {
        using var factory = new AuthTestFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("ali_test", Emojis(50), "ali@example.com", Password));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        Assert.Equal(Emojis(50), body.User.DisplayName);
    }

    [Fact]
    public async Task Register_DisplayNameWith51Emojis_ReturnsValidationError()
    {
        using var factory = new AuthTestFactory();
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest("ali_test", Emojis(51), "ali@example.com", Password));

        await AssertValidationErrorFor(response, "displayName");
    }

    // ---- Profil güncelleme: sınırda emoji kabul edilmeli, bir fazlası reddedilmeli ----

    [Fact]
    public async Task UpdateProfile_EmojiFieldsAtTheLimit_AreAccepted()
    {
        // Görünen ad 50, bio 160, konum 30 emoji: hepsi tam sınırda ve kabul edilmeli.
        using var factory = new AuthTestFactory();
        using var client = await RegisterAndLoginAsync(factory);

        var response = await client.PutAsJsonAsync("/api/users/me",
            new UpdateProfileRequest(Emojis(50), Emojis(160), Emojis(30), null, null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = (await response.Content.ReadFromJsonAsync<UserProfile>())!;
        Assert.Equal(Emojis(50), profile.DisplayName);
        Assert.Equal(Emojis(160), profile.Bio);
        Assert.Equal(Emojis(30), profile.Location);
    }

    [Theory]
    [InlineData("displayName", 51)]
    [InlineData("bio", 161)]
    [InlineData("location", 31)]
    public async Task UpdateProfile_OneEmojiOverTheLimit_ReturnsValidationError(string field, int emojiCount)
    {
        using var factory = new AuthTestFactory();
        using var client = await RegisterAndLoginAsync(factory);
        var request = new Dictionary<string, string?>
        {
            ["displayName"] = "Ali Test",
            ["bio"] = null,
            ["location"] = null,
            [field] = Emojis(emojiCount)
        };

        var response = await client.PutAsJsonAsync("/api/users/me", request);

        await AssertValidationErrorFor(response, field);
    }
}
