using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Wayfinder.Engine.Abstractions;
using Wayfinder.Models.ServiceDesign;

namespace Wayfinder.Exchange.ReferenceApp;

/// <summary>
/// Signs every request in as one data officer. This app is a local reference that is never deployed,
/// so it has no sign-in page; a real host authenticates people and resolves their own access profile.
/// </summary>
internal sealed class ReferenceUser(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "reference-user";
    public const string Id = "data.officer";
    public const string Role = "data-team";
    public const string Tenant = "reference";

    /// <summary>What the data officer may see and do: the data team's queue.</summary>
    public static ActorProfile Profile() => new()
    {
        VisibleQueues = ["data-team"],
        StartableQueues = ["data-team"],
        ActionableQueues = ["data-team"],
        RestrictToInstanceOwner = false,
    };

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Id), new Claim(ClaimTypes.Name, "Data officer"), new Claim(ClaimTypes.Role, Role)],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
