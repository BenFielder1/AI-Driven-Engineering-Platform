using System.Text;
using Tevrin.Auth.Hardening;

namespace Tevrin.UnitTests.Auth;

/// <summary>FR-477: the client a token request names, for the per-client rate limit and the audit event. The secret is
/// never returned.</summary>
public class ClientIdentityTests
{
    private static string Basic(string id, string secret) =>
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(id + ":" + secret));

    [Fact]
    public void FR477_client_secret_basic_gives_the_client_id_only() =>
        Assert.Equal("c1", ClientIdentity.FromRequest(Basic("c1", "s3cret"), formClientId: null));

    [Fact]
    public void FR477_client_secret_basic_ids_are_form_decoded() =>
        Assert.Equal("my app:1", ClientIdentity.FromRequest(Basic("my+app%3A1", "x"), formClientId: null));

    [Fact]
    public void FR477_client_secret_post_gives_the_form_client_id() =>
        Assert.Equal("c2", ClientIdentity.FromRequest(authorizationHeader: null, formClientId: "c2"));

    [Theory]
    [InlineData("Basic !!!not-base64")]
    [InlineData("Basic Y2xpZW50")] // "client": no colon
    [InlineData("Bearer abc")]
    public void FR477_unreadable_credentials_name_no_client(string header) =>
        Assert.Null(ClientIdentity.FromRequest(header, formClientId: null));

    [Fact]
    public void FR477_long_client_ids_are_bounded() =>
        Assert.Equal(ClientIdentity.MaxLength, ClientIdentity.FromRequest(null, new string('a', 500))!.Length);

    [Fact]
    public void FR477_the_secret_is_never_part_of_the_identity()
    {
        var id = ClientIdentity.FromRequest(Basic("c1", "very-secret-value"), formClientId: null);

        Assert.DoesNotContain("very-secret-value", id, StringComparison.Ordinal);
    }
}
