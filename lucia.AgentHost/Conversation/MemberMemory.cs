using lucia.Agents.Abstractions;
using lucia.Agents.Family;

namespace lucia.AgentHost.Conversation;

/// <summary>
/// Whose personal memory a member's app chats use. The app's sign-in proves who the member is, so
/// their chats share the memories of the voice profile linked to them, and "remember…" works the
/// same by voice or in the app. A member with no linked voice gets an app-only memory.
/// </summary>
public static class MemberMemory
{
    public static async Task<string> OwnerAsync(IFamilyMemberStore members, string memberId, CancellationToken cancellationToken)
    {
        var identities = await members.ListIdentitiesAsync(memberId, cancellationToken).ConfigureAwait(false);
        return identities.FirstOrDefault(link => link.Kind == MemberIdentityKind.SpeakerProfile)?.Subject
            ?? MemberAppRequest.HistoryUserId(memberId);
    }
}
