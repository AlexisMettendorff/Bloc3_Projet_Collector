using System.Net;
using System.Net.Http.Json;
using Collector.Notifications.Api.Features;
using Collector.Testing;

namespace Collector.Notifications.IntegrationTests;

public sealed class SubscriptionsApiTests(NotificationsApiFixture fixture) : NotificationsApiTestBase(fixture)
{
    private static Uri SubscriptionUri(Guid itemId) => new($"/api/subscriptions/items/{itemId}", UriKind.Relative);

    private async Task<List<SubscriptionView>> SubscriptionsOfAsync(TestUser buyer)
    {
        using var client = Api.CreateClientFor(buyer);
        return (await client.GetFromJsonAsync<List<SubscriptionView>>("/api/me/subscriptions", Json))!;
    }

    [Fact]
    public async Task Following_is_idempotent_and_unfollowing_removes_the_item()
    {
        var itemId = Guid.CreateVersion7();
        using var claire = Api.CreateClientFor(TestUsers.Claire);

        using var first = await claire.PutAsync(SubscriptionUri(itemId), null);
        using var second = await claire.PutAsync(SubscriptionUri(itemId), null);
        var followed = await SubscriptionsOfAsync(TestUsers.Claire);
        using var removed = await claire.DeleteAsync(SubscriptionUri(itemId));
        var afterUnfollow = await SubscriptionsOfAsync(TestUsers.Claire);

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (first.StatusCode, second.StatusCode));
        Assert.Equal(itemId, Assert.Single(followed).ItemId);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Empty(afterUnfollow);
    }

    [Fact]
    public async Task Subscriptions_are_private_to_each_buyer()
    {
        await FollowAsync(TestUsers.Claire, Guid.CreateVersion7());

        Assert.Empty(await SubscriptionsOfAsync(TestUsers.David));
    }

    [Fact]
    public async Task Anonymous_visitor_cannot_follow_an_item()
    {
        using var anonymous = Api.CreateClient();

        using var response = await anonymous.PutAsync(SubscriptionUri(Guid.CreateVersion7()), null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task User_without_buyer_role_cannot_follow_nor_read_notifications()
    {
        using var bob = Api.CreateClientFor(TestUsers.Bob);

        using var follow = await bob.PutAsync(SubscriptionUri(Guid.CreateVersion7()), null);
        using var notifications = await bob.GetAsync(new Uri("/api/me/notifications", UriKind.Relative));

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (follow.StatusCode, notifications.StatusCode));
    }

    [Fact]
    public async Task Number_of_followed_items_is_capped()
    {
        using var claire = Api.CreateClientFor(TestUsers.Claire);
        for (var i = 0; i < NotificationEndpoints.MaxSubscriptionsPerBuyer; i++)
        {
            using var ok = await claire.PutAsync(SubscriptionUri(Guid.CreateVersion7()), null);
        }

        using var refused = await claire.PutAsync(SubscriptionUri(Guid.CreateVersion7()), null);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(NotificationEndpoints.MaxSubscriptionsPerBuyer, (await SubscriptionsOfAsync(TestUsers.Claire)).Count);
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoint_returns_200(string url)
    {
        using var client = Api.CreateClient();

        using var response = await client.GetAsync(new Uri(url, UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
