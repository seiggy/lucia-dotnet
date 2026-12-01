using System.Security.Claims;
using FakeItEasy;
using lucia.AgentHost.Auth;
using lucia.Agents.Abstractions;
using lucia.Agents.Family;

namespace lucia.Tests.Auth;

public sealed class OidcPortalSignInTests
{
    private const string Issuer = "https://id.example";

    private static ClaimsPrincipal External(string? issuerClaim = Issuer, string? subject = "sub-1")
    {
        var claims = new List<Claim>();
        if (issuerClaim is not null)
        {
            claims.Add(new Claim("iss", issuerClaim, ClaimValueTypes.String, Issuer));
        }
        if (subject is not null)
        {
            claims.Add(new Claim("sub", subject, ClaimValueTypes.String, Issuer));
        }
        return new ClaimsPrincipal(new ClaimsIdentity(claims, OidcPortalDefaults.ExternalCookieScheme));
    }

    private static OidcPortalSignIn SignIn(FamilyMember? member)
    {
        var members = A.Fake<IFamilyMemberStore>();
        A.CallTo(() => members.FindByIdentityAsync(A<MemberIdentityKind>._, A<string>._, A<string>._, A<CancellationToken>._))
            .Returns((FamilyMember?)null);
        if (member is not null)
        {
            A.CallTo(() => members.FindByIdentityAsync(MemberIdentityKind.Oidc, Issuer, "sub-1", A<CancellationToken>._))
                .Returns(member);
        }
        return new OidcPortalSignIn(new MemberPrincipalResolver(members, TimeProvider.System));
    }

    [Fact]
    public async Task LinkedAdministrator_IsSignedIn()
    {
        var owner = new FamilyMember { Id = "owner", DisplayName = "Ada", Role = FamilyRole.Administrator };

        var result = await SignIn(owner).ResolveAsync(External(), CancellationToken.None);

        Assert.Equal(OidcPortalSignInError.None, result.Error);
        Assert.Same(owner, result.Member);
        Assert.Equal(Issuer, result.Issuer);
        Assert.Equal("sub-1", result.Subject);
    }

    [Fact]
    public async Task UnlinkedAccount_ReportsTheIdentityToLink()
    {
        var result = await SignIn(null).ResolveAsync(External(), CancellationToken.None);

        Assert.Equal(OidcPortalSignInError.Unlinked, result.Error);
        Assert.Null(result.Member);
        Assert.Equal(Issuer, result.Issuer);
        Assert.Equal("sub-1", result.Subject);
    }

    [Theory]
    [InlineData(FamilyRole.Adult)]
    [InlineData(FamilyRole.Child)]
    [InlineData(FamilyRole.Guest)]
    public async Task LinkedMemberWhoIsNotAnAdministrator_IsRefused(FamilyRole role)
    {
        var member = new FamilyMember { Id = "kid", DisplayName = "Sam", Role = role };

        var result = await SignIn(member).ResolveAsync(External(), CancellationToken.None);

        Assert.Equal(OidcPortalSignInError.NotAdministrator, result.Error);
        Assert.Null(result.Member);
    }

    [Fact]
    public async Task MissingSubject_Fails()
    {
        var result = await SignIn(null).ResolveAsync(External(subject: null), CancellationToken.None);

        Assert.Equal(OidcPortalSignInError.Failed, result.Error);
    }

    [Fact]
    public async Task MissingIssuerClaim_UsesTheTokenIssuerOfTheSubject()
    {
        var owner = new FamilyMember { Id = "owner", DisplayName = "Ada", Role = FamilyRole.Administrator };

        var result = await SignIn(owner).ResolveAsync(External(issuerClaim: null), CancellationToken.None);

        Assert.Equal(OidcPortalSignInError.None, result.Error);
        Assert.Equal(Issuer, result.Issuer);
    }
}
