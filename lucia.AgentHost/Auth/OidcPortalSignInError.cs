namespace lucia.AgentHost.Auth;

public enum OidcPortalSignInError
{
    None,

    /// <summary>
    /// The provider response had no usable issuer and subject.
    /// </summary>
    Failed,

    /// <summary>
    /// The account isn't linked to an active family member.
    /// </summary>
    Unlinked,

    /// <summary>
    /// The account belongs to a member who isn't an administrator.
    /// </summary>
    NotAdministrator,
}
