using FakeItEasy;
using lucia.AgentHost.Conversation;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;

namespace lucia.Tests.Family;

public sealed class MemberMemoryTests
{
    [Fact]
    public async Task AppChats_ShareMemoryWithTheMembersLinkedVoice_OrGetTheirOwnWithoutOne()
    {
        var members = A.Fake<IFamilyMemberStore>();
        A.CallTo(() => members.ListIdentitiesAsync("alex", A<CancellationToken>._)).Returns(
        [
            new MemberIdentityLink { MemberId = "alex", Kind = MemberIdentityKind.Oidc, Subject = "sub-1" },
            new MemberIdentityLink { MemberId = "alex", Kind = MemberIdentityKind.SpeakerProfile, Subject = "profile-alex" },
        ]);
        A.CallTo(() => members.ListIdentitiesAsync("sam", A<CancellationToken>._)).Returns([]);

        Assert.Equal("profile-alex", await MemberMemory.OwnerAsync(members, "alex", CancellationToken.None));
        Assert.Equal("member:sam", await MemberMemory.OwnerAsync(members, "sam", CancellationToken.None));
    }
}
