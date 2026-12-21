using Sira.Api.Data;

namespace Sira.Api.Auth;

/// <summary>Who is asking. Filled in when the access token is checked, which includes a look at the session.</summary>
public sealed class CurrentUser
{
    private User? _user;

    public void Set(User user) => _user = user;

    private User User => _user ?? throw new InvalidOperationException("Nobody is signed in here.");

    public Guid Id => User.Id;
    public Role Role => User.Role;
    public UserKind Kind => User.Kind;
    public DateTime? ExpiresAt => User.ExpiresAt;
    /// <summary>Also asked when nobody is signed in: the rules of a policy are all looked at, even after the first has failed.</summary>
    public bool IsRecruiter => _user?.Role == Role.Recruiter;
}
