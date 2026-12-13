using Tevrin.Auth.Account;

namespace Tevrin.Auth.Pages.Account;

/// <summary>FR-536, §7.2: <c>/account/signedout</c>, where <c>/connect/endsession</c> ends without a registered
/// post-logout URI.</summary>
public sealed class SignedOutModel(AuthWebLinks links) : AccountPageModel(links)
{
    public void OnGet()
    {
    }
}
