using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Backend.Contracts;
using Backend.Tests.Infrastructure;

namespace Backend.Tests.Endpoints;

// Takip, beğeni, yanıt, bildirim ve mesajlaşmanın BAŞARILI akışları.
// Bu işlemler bildirim oluşturur; NotificationWriter PostgreSQL'e özgü ham SQL kullandığı için
// SQLite'ta değil, Docker'da açılan gerçek bir PostgreSQL'de (PostgresTestFactory) test edilir.
// Docker yoksa testler atlanır.
[Collection(PostgresCollection.Name)]
public class SocialFlowPostgresTests
{
    private const string Password = "GucluSifre123";
    private readonly PostgresTestFactory _factory;

    public SocialFlowPostgresTests(PostgresTestFactory factory) => _factory = factory;

    private sealed record TestUser(HttpClient Client, string Username, Guid Id);

    // Her çağrıda benzersiz bir kullanıcı oluşturur; testler aynı veritabanını paylaştığı için çakışmaz.
    private async Task<TestUser> NewUserAsync()
    {
        var username = "u" + Guid.NewGuid().ToString("N")[..10];
        var client = _factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest(username, "Test " + username, $"{username}@example.com", Password));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var auth = (await response.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return new TestUser(client, username, auth.User.Id);
    }

    private static async Task<TweetResponse> PostTweetAsync(TestUser user, string content, Guid? parentId = null)
    {
        var response = await user.Client.PostAsJsonAsync("/api/tweets", new CreateTweetRequest(content, parentId));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<TweetResponse>())!;
    }

    private static async Task<T> GetAsync<T>(TestUser user, string url) =>
        (await user.Client.GetFromJsonAsync<T>(url))!;

    private static Task<PageResponse<NotificationResponse>> NotificationsAsync(TestUser user) =>
        GetAsync<PageResponse<NotificationResponse>>(user, "/api/notifications");

    private static async Task<int> UnreadNotificationsAsync(TestUser user) =>
        (await GetAsync<CountResponse>(user, "/api/notifications/unread-count")).Count;

    private static async Task<int> UnreadMessagesAsync(TestUser user) =>
        (await GetAsync<CountResponse>(user, "/api/messages/unread-count")).Count;

    private static async Task AssertValidationErrorFor(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(body.RootElement.GetProperty("errors").TryGetProperty(field, out _),
            $"Yanıtta '{field}' alanı için doğrulama hatası bekleniyordu.");
    }

    // ================= Takip =================

    [DockerFact]
    public async Task Follow_UpdatesCountsAndFollowerLists()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();

        var response = await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, (await GetAsync<UserProfile>(ali, $"/api/users/{veli.Username}")).FollowerCount);
        Assert.Equal(1, (await GetAsync<UserProfile>(ali, $"/api/users/{ali.Username}")).FollowingCount);
        Assert.Contains(await GetAsync<List<UserSummary>>(ali, $"/api/users/{veli.Username}/followers"),
            user => user.Username == ali.Username);
        Assert.Contains(await GetAsync<List<UserSummary>>(ali, $"/api/users/{ali.Username}/following"),
            user => user.Username == veli.Username);
    }

    [DockerFact]
    public async Task Follow_CreatesFollowNotificationForTarget()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();

        await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);

        var notification = Assert.Single((await NotificationsAsync(veli)).Items);
        Assert.Equal("follow", notification.Type);
        Assert.Equal(ali.Username, notification.Actor.Username);
        Assert.Null(notification.TweetId);
        Assert.Null(notification.ReadAt);
        Assert.Equal(1, await UnreadNotificationsAsync(veli));
    }

    [DockerFact]
    public async Task FollowTwice_KeepsSingleFollowAndSingleNotification()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();

        await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);
        var second = await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);

        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(1, (await GetAsync<UserProfile>(ali, $"/api/users/{veli.Username}")).FollowerCount);
        Assert.Single((await NotificationsAsync(veli)).Items);
    }

    [DockerFact]
    public async Task FollowSelf_ReturnsValidationError()
    {
        var ali = await NewUserAsync();

        var response = await ali.Client.PostAsync($"/api/users/{ali.Username}/follow", null);

        await AssertValidationErrorFor(response, "username");
    }

    [DockerFact]
    public async Task FollowUnknownUser_ReturnsNotFound()
    {
        var ali = await NewUserAsync();

        var response = await ali.Client.PostAsync("/api/users/olmayankisi/follow", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [DockerFact]
    public async Task FollowedUsersTweets_AppearInHomeFeed_AndLeaveAfterUnfollow()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var tweet = await PostTweetAsync(veli, "Veli'nin tweeti");

        var beforeFollow = await GetAsync<PageResponse<TweetResponse>>(ali, "/api/feed/home");
        await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);
        var afterFollow = await GetAsync<PageResponse<TweetResponse>>(ali, "/api/feed/home");
        var unfollow = await ali.Client.DeleteAsync($"/api/users/{veli.Username}/follow");
        var afterUnfollow = await GetAsync<PageResponse<TweetResponse>>(ali, "/api/feed/home");

        Assert.DoesNotContain(beforeFollow.Items, item => item.Id == tweet.Id);
        Assert.Contains(afterFollow.Items, item => item.Id == tweet.Id);
        Assert.Equal(HttpStatusCode.NoContent, unfollow.StatusCode);
        Assert.DoesNotContain(afterUnfollow.Items, item => item.Id == tweet.Id);
        Assert.Equal(0, (await GetAsync<UserProfile>(ali, $"/api/users/{veli.Username}")).FollowerCount);
    }

    // ================= Beğeni =================

    [DockerFact]
    public async Task Like_IncreasesLikeCountAndNotifiesAuthor()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var tweet = await PostTweetAsync(veli, "Beğenilecek tweet");

        var response = await ali.Client.PutAsync($"/api/tweets/{tweet.Id}/like", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var liked = await GetAsync<TweetResponse>(ali, $"/api/tweets/{tweet.Id}");
        Assert.Equal(1, liked.LikeCount);
        Assert.True(liked.IsLiked);
        var notification = Assert.Single((await NotificationsAsync(veli)).Items);
        Assert.Equal("like", notification.Type);
        Assert.Equal(ali.Username, notification.Actor.Username);
        Assert.Equal(tweet.Id, notification.TweetId);
        Assert.Equal("Beğenilecek tweet", notification.TweetContent);
    }

    [DockerFact]
    public async Task LikeTwice_KeepsSingleLikeAndSingleNotification()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var tweet = await PostTweetAsync(veli, "Beğenilecek tweet");

        await ali.Client.PutAsync($"/api/tweets/{tweet.Id}/like", null);
        await ali.Client.PutAsync($"/api/tweets/{tweet.Id}/like", null);

        Assert.Equal(1, (await GetAsync<TweetResponse>(ali, $"/api/tweets/{tweet.Id}")).LikeCount);
        Assert.Single((await NotificationsAsync(veli)).Items);
    }

    [DockerFact]
    public async Task LikeOwnTweet_DoesNotCreateNotification()
    {
        // Kişi kendi hareketinden bildirim almamalı.
        var ali = await NewUserAsync();
        var tweet = await PostTweetAsync(ali, "Kendi tweetim");

        await ali.Client.PutAsync($"/api/tweets/{tweet.Id}/like", null);

        Assert.Equal(1, (await GetAsync<TweetResponse>(ali, $"/api/tweets/{tweet.Id}")).LikeCount);
        Assert.Empty((await NotificationsAsync(ali)).Items);
    }

    [DockerFact]
    public async Task Unlike_DecreasesLikeCount()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var tweet = await PostTweetAsync(veli, "Beğenilecek tweet");
        await ali.Client.PutAsync($"/api/tweets/{tweet.Id}/like", null);

        var response = await ali.Client.DeleteAsync($"/api/tweets/{tweet.Id}/like");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var unliked = await GetAsync<TweetResponse>(ali, $"/api/tweets/{tweet.Id}");
        Assert.Equal(0, unliked.LikeCount);
        Assert.False(unliked.IsLiked);
    }

    // ================= Yanıt =================

    [DockerFact]
    public async Task Reply_IncreasesReplyCountAndNotifiesParentAuthor()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var parent = await PostTweetAsync(veli, "Ana tweet");

        var reply = await PostTweetAsync(ali, "Yanıtım", parent.Id);

        Assert.Equal(parent.Id, reply.ParentId);
        Assert.Equal("Ana tweet", reply.ParentContent);
        Assert.Equal(1, (await GetAsync<TweetResponse>(ali, $"/api/tweets/{parent.Id}")).ReplyCount);
        Assert.Contains((await GetAsync<PageResponse<TweetResponse>>(ali, $"/api/tweets/{parent.Id}/replies")).Items,
            item => item.Id == reply.Id);
        var notification = Assert.Single((await NotificationsAsync(veli)).Items);
        Assert.Equal("reply", notification.Type);
        Assert.Equal(reply.Id, notification.TweetId);   // yanıt bildiriminde tweet = yanıtın kendisi
    }

    // ================= Bildirimleri okundu işaretleme =================

    [DockerFact]
    public async Task MarkRead_ThenMarkAllRead_UpdatesUnreadCount()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var tweet = await PostTweetAsync(veli, "Tweet");
        await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);
        await ali.Client.PutAsync($"/api/tweets/{tweet.Id}/like", null);
        Assert.Equal(2, await UnreadNotificationsAsync(veli));

        var first = (await NotificationsAsync(veli)).Items[0];
        var markOne = await veli.Client.PutAsync($"/api/notifications/{first.Id}/read", null);
        var afterOne = await UnreadNotificationsAsync(veli);
        var markAll = await veli.Client.PutAsync("/api/notifications/read", null);
        var afterAll = await UnreadNotificationsAsync(veli);

        Assert.Equal(HttpStatusCode.NoContent, markOne.StatusCode);
        Assert.Equal(1, afterOne);
        Assert.Equal(HttpStatusCode.NoContent, markAll.StatusCode);
        Assert.Equal(0, afterAll);
        Assert.All((await NotificationsAsync(veli)).Items, item => Assert.NotNull(item.ReadAt));
    }

    [DockerFact]
    public async Task MarkRead_SomeoneElsesNotification_ReturnsNotFound()
    {
        // Güvenlik: başkasının bildirimi okundu yapılamamalı (varlığı da belli edilmemeli).
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        await ali.Client.PostAsync($"/api/users/{veli.Username}/follow", null);
        var veliNotification = Assert.Single((await NotificationsAsync(veli)).Items);

        var response = await ali.Client.PutAsync($"/api/notifications/{veliNotification.Id}/read", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(1, await UnreadNotificationsAsync(veli));
    }

    // ================= Mesajlaşma =================

    [DockerFact]
    public async Task SendMessage_RecipientSeesItAsUnread_AndReadsIt()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();

        var send = await ali.Client.PostAsJsonAsync($"/api/messages/{veli.Username}", new SendMessageRequest("  Selam Veli  "));

        Assert.Equal(HttpStatusCode.Created, send.StatusCode);
        var sent = (await send.Content.ReadFromJsonAsync<MessageResponse>())!;
        Assert.Equal("Selam Veli", sent.Content);
        Assert.Equal(1, await UnreadMessagesAsync(veli));

        var conversation = Assert.Single(await GetAsync<List<ConversationResponse>>(veli, "/api/messages"));
        Assert.Equal(ali.Username, conversation.User.Username);
        Assert.Equal(1, conversation.UnreadCount);
        Assert.Equal("Selam Veli", conversation.LastMessage.Content);

        // Sohbet açılınca karşı tarafın mesajları okundu olur.
        var page = await GetAsync<PageResponse<MessageResponse>>(veli, $"/api/messages/{ali.Username}");
        Assert.Contains(page.Items, message => message.Id == sent.Id);
        Assert.Equal(0, await UnreadMessagesAsync(veli));
    }

    [DockerFact]
    public async Task Conversation_IsSharedByBothSides_NewestFirst()
    {
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();

        await ali.Client.PostAsJsonAsync($"/api/messages/{veli.Username}", new SendMessageRequest("Birinci"));
        await veli.Client.PostAsJsonAsync($"/api/messages/{ali.Username}", new SendMessageRequest("İkinci"));

        var fromAli = await GetAsync<PageResponse<MessageResponse>>(ali, $"/api/messages/{veli.Username}");
        var fromVeli = await GetAsync<PageResponse<MessageResponse>>(veli, $"/api/messages/{ali.Username}");
        Assert.Equal(new[] { "İkinci", "Birinci" }, fromAli.Items.Select(message => message.Content));
        Assert.Equal(new[] { "İkinci", "Birinci" }, fromVeli.Items.Select(message => message.Content));
    }

    [DockerFact]
    public async Task SendMessageToSelf_ReturnsValidationError()
    {
        var ali = await NewUserAsync();

        var response = await ali.Client.PostAsJsonAsync($"/api/messages/{ali.Username}", new SendMessageRequest("Kendime"));

        await AssertValidationErrorFor(response, "username");
    }

    [DockerFact]
    public async Task SendMessageToUnknownUser_ReturnsNotFound()
    {
        var ali = await NewUserAsync();

        var response = await ali.Client.PostAsJsonAsync("/api/messages/olmayankisi", new SendMessageRequest("Selam"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [DockerFact]
    public async Task Messages_AreNotVisibleToThirdPerson()
    {
        // Gizlilik: üçüncü bir kişi başkalarının sohbetini görememeli.
        var ali = await NewUserAsync();
        var veli = await NewUserAsync();
        var ayse = await NewUserAsync();
        await ali.Client.PostAsJsonAsync($"/api/messages/{veli.Username}", new SendMessageRequest("Özel mesaj"));

        var ayseWithAli = await GetAsync<PageResponse<MessageResponse>>(ayse, $"/api/messages/{ali.Username}");
        var ayseConversations = await GetAsync<List<ConversationResponse>>(ayse, "/api/messages");

        Assert.Empty(ayseWithAli.Items);
        Assert.Empty(ayseConversations);
        Assert.Equal(0, await UnreadMessagesAsync(ayse));
    }
}
