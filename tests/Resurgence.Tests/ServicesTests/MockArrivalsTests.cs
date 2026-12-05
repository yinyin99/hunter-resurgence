using Resurgence.Services.Mocks;

namespace Resurgence.Tests.ServicesTests;

/// <summary>The development hooks that let something arrive some time after the service was made: a message, a friend request.</summary>
public class MockArrivalsTests
{
    [Fact]
    public async Task AMessageAndAFriendRequestArriveOnlyOnceAndOnlyWhenTheirTimeIsUp()
    {
        var messages = new MockMessagesService("messages:incoming") { Arrival = TimeSpan.FromHours(1) };
        var friends = new MockFriendsService("friends:incoming") { Arrival = TimeSpan.FromHours(1) };

        Assert.Equal(["Moss_Walker", "Ranger_Test"], (await messages.ConversationsAsync()).Select(c => c.Handle));
        Assert.Empty(await friends.RequestsAsync());
        Assert.Equal(3, (await messages.ThreadAsync("Ranger_Test")).Count);

        messages.Arrival = friends.Arrival = TimeSpan.Zero;

        var conversations = await messages.ConversationsAsync();
        Assert.Equal(("Ranger_Test", "Are you coming tonight?", true), (conversations[0].Handle, conversations[0].Last, conversations[0].Unread));
        var thread = await messages.ThreadAsync("Ranger_Test");
        Assert.Equal((4, false, "Are you coming tonight?"), (thread.Count, thread[0].Mine, thread[0].Text));
        Assert.Equal(["Pine_Walker"], (await friends.RequestsAsync()).Select(r => r.Handle));
        Assert.Equal(4, (await messages.ThreadAsync("Ranger_Test")).Count);
        Assert.Single(await friends.RequestsAsync());
    }
}
