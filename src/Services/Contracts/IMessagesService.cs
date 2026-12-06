namespace Resurgence.Services;

/// <param name="Avatar">The slot or link of the partner's picture (<see cref="Avatars.Slot"/>).</param>
/// <param name="Profile">Whether the partner is a player with a profile to link to (the server's notice sender and a restored partner without an account there are not).</param>
public sealed record Conversation(string Handle, string Last, DateTime When, bool Unread, string Avatar = Avatars.Default, bool Profile = true);

/// <summary>One message of a thread, newest first; <see cref="Ago"/> is how long ago it was sent.</summary>
public sealed record Message(bool Mine, string Text, TimeSpan Ago);

public interface IMessagesService
{
    /// <summary>Raised when a conversation was marked read, so the status bar reads the unread count again at once.</summary>
    event Action? Changed;

    /// <summary>The conversations, newest first.</summary>
    Task<IReadOnlyList<Conversation>> ConversationsAsync();
    Task<IReadOnlyList<Message>> ThreadAsync(string handle);
    /// <summary>Opening a thread reads it: the unread mark of the conversation is gone; raises <see cref="Changed"/>.</summary>
    Task MarkReadAsync(string handle);
    /// <summary>Sends a message; the error key is Msg.NoUser, Msg.Self or Msg.Failed.</summary>
    Task<Result> SendAsync(string handle, string text);
    Task<bool> OnlyFriendsAsync();
    Task SetOnlyFriendsAsync(bool on);
}
