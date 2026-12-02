using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Backend.Contracts;

namespace Backend.Tests.Endpoints;

// Tweet akışının BAŞARILI senaryoları: tweet atma, görüntüleme, akışta görünme ve silme.
// İpek'in AuthTestFactory'si kullanılır: her test bellekte yeni ve boş bir SQLite veritabanı açar.
// Beğeni ve yanıt bildirim oluşturduğu için (NotificationWriter) bu dosyada test edilmez.
public class TweetFlowTests
{
    private const string Password = "GucluSifre123";

    // Kayıt olur ve dönen token ile yetkilendirilmiş bir istemci döndürür.
    private static async Task<HttpClient> RegisterAndLoginAsync(AuthTestFactory factory, string username)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(username, "Test " + username, $"{username}@example.com", Password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private static async Task<TweetResponse> PostTweetAsync(HttpClient client, string content)
    {
        var response = await client.PostAsJsonAsync("/api/tweets", new CreateTweetRequest(content, null));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TweetResponse>())!;
    }

    private static async Task<List<Guid>> PublicFeedIdsAsync(HttpClient client)
    {
        var page = (await client.GetFromJsonAsync<PageResponse<TweetResponse>>("/api/feed/public"))!;
        return page.Items.Select(tweet => tweet.Id).ToList();
    }

    // ---- Tweet atma ----

    [Fact]
    public async Task CreateTweet_ValidContent_ReturnsCreatedTweet()
    {
        using var factory = new AuthTestFactory();
        using var client = await RegisterAndLoginAsync(factory, "ali_test");

        var response = await client.PostAsJsonAsync("/api/tweets", new CreateTweetRequest("  Merhaba dünya  ", null));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var tweet = (await response.Content.ReadFromJsonAsync<TweetResponse>())!;
        Assert.Equal($"/api/tweets/{tweet.Id}", response.Headers.Location?.OriginalString);
        Assert.Equal("Merhaba dünya", tweet.Content);   // baştaki/sondaki boşluklar kırpılmalı
        Assert.Equal("ali_test", tweet.Author.Username);
        Assert.False(tweet.IsDeleted);
        Assert.Null(tweet.ParentId);
        Assert.Equal(0, tweet.LikeCount);
        Assert.Equal(0, tweet.ReplyCount);
        Assert.False(tweet.IsLiked);
    }

    [Fact]
    public async Task CreateTweet_Exactly280Emojis_IsAccepted()
    {
        // Sınır değer: 280 emoji tam 280 karakterdir ve kabul edilmelidir.
        using var factory = new AuthTestFactory();
        using var client = await RegisterAndLoginAsync(factory, "ali_test");
        var content = string.Concat(Enumerable.Repeat("😀", 280));

        var tweet = await PostTweetAsync(client, content);

        Assert.Equal(content, tweet.Content);
    }

    [Fact]
    public async Task ReplyToNonExistingTweet_ReturnsNotFound()
    {
        using var factory = new AuthTestFactory();
        using var client = await RegisterAndLoginAsync(factory, "ali_test");

        var response = await client.PostAsJsonAsync("/api/tweets", new CreateTweetRequest("Yanıt", Guid.NewGuid()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Görüntüleme ve akışlar ----

    [Fact]
    public async Task CreatedTweet_CanBeReadByIdWithoutLogin()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Herkese açık tweet");
        using var anonymous = factory.CreateClient();

        var tweet = await anonymous.GetFromJsonAsync<TweetResponse>($"/api/tweets/{created.Id}");

        Assert.NotNull(tweet);
        Assert.Equal(created.Id, tweet!.Id);
        Assert.Equal("Herkese açık tweet", tweet.Content);
    }

    [Fact]
    public async Task GetTweet_NonExisting_ReturnsNotFound()
    {
        using var factory = new AuthTestFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/api/tweets/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreatedTweet_AppearsInPublicFeed()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Akışta görünmeli");
        using var anonymous = factory.CreateClient();

        var ids = await PublicFeedIdsAsync(anonymous);

        Assert.Contains(created.Id, ids);
    }

    [Fact]
    public async Task CreatedTweet_AppearsInAuthorsHomeFeed()
    {
        // Kişisel akış, takip edilenlerin yanında kullanıcının kendi tweetlerini de içerir.
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Kendi akışımda");

        var page = (await author.GetFromJsonAsync<PageResponse<TweetResponse>>("/api/feed/home"))!;

        Assert.Contains(page.Items, tweet => tweet.Id == created.Id);
    }

    [Fact]
    public async Task CreatedTweet_IncreasesProfileTweetCount()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        await PostTweetAsync(author, "Birinci");
        await PostTweetAsync(author, "İkinci");

        var profile = await author.GetFromJsonAsync<UserProfile>("/api/users/ali_test");

        Assert.Equal(2, profile!.TweetCount);
    }

    // ---- Silme ----

    [Fact]
    public async Task DeleteOwnTweet_ReturnsNoContent_AndTweetIsMarkedDeleted()
    {
        // Silme "yumuşak" (soft delete) yapılır: kayıt durur ama içerik boşaltılır ve silindi olarak işaretlenir.
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Silinecek tweet");

        var deleteResponse = await author.DeleteAsync($"/api/tweets/{created.Id}");
        var tweet = await author.GetFromJsonAsync<TweetResponse>($"/api/tweets/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.True(tweet!.IsDeleted);
        Assert.Null(tweet.Content);
    }

    // docs/backend.md: "Silinen tweetler ... akışlarda listelenmez."
    // Bu test ilk yazıldığında başarısız oldu ve hatayı ortaya çıkardı; 2e611bd ile düzeltildi.
    [Fact]
    public async Task DeletedTweet_DisappearsFromPublicFeed()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Silinecek tweet");

        var deleteResponse = await author.DeleteAsync($"/api/tweets/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, deleteResponse.StatusCode);
        Assert.DoesNotContain(created.Id, await PublicFeedIdsAsync(author));
    }

    [Fact]
    public async Task DeletedTweet_DisappearsFromHomeFeedAndProfileTweets()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Silinecek tweet");

        await author.DeleteAsync($"/api/tweets/{created.Id}");

        var home = (await author.GetFromJsonAsync<PageResponse<TweetResponse>>("/api/feed/home"))!;
        var profileTweets = (await author.GetFromJsonAsync<PageResponse<TweetResponse>>("/api/users/ali_test/tweets"))!;
        Assert.DoesNotContain(home.Items, tweet => tweet.Id == created.Id);
        Assert.DoesNotContain(profileTweets.Items, tweet => tweet.Id == created.Id);
    }

    [Fact]
    public async Task DeletedTweet_DecreasesProfileTweetCount()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Silinecek tweet");

        await author.DeleteAsync($"/api/tweets/{created.Id}");

        var profile = await author.GetFromJsonAsync<UserProfile>("/api/users/ali_test");
        Assert.Equal(0, profile!.TweetCount);
    }

    [Fact]
    public async Task DeleteSomeoneElsesTweet_ReturnsForbidden_AndTweetStays()
    {
        // Güvenlik: kullanıcı yalnızca kendi tweetini silebilmeli.
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        using var other = await RegisterAndLoginAsync(factory, "veli_test");
        var created = await PostTweetAsync(author, "Ali'nin tweeti");

        var response = await other.DeleteAsync($"/api/tweets/{created.Id}");
        var tweet = await author.GetFromJsonAsync<TweetResponse>($"/api/tweets/{created.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(tweet!.IsDeleted);
        Assert.Equal("Ali'nin tweeti", tweet.Content);
    }

    [Fact]
    public async Task DeleteNonExistingTweet_ReturnsNotFound()
    {
        using var factory = new AuthTestFactory();
        using var client = await RegisterAndLoginAsync(factory, "ali_test");

        var response = await client.DeleteAsync($"/api/tweets/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeleteSameTweetTwice_SecondTimeReturnsNotFound()
    {
        using var factory = new AuthTestFactory();
        using var author = await RegisterAndLoginAsync(factory, "ali_test");
        var created = await PostTweetAsync(author, "Silinecek tweet");

        var first = await author.DeleteAsync($"/api/tweets/{created.Id}");
        var second = await author.DeleteAsync($"/api/tweets/{created.Id}");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }
}
