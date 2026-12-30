using System.Security.Claims;

namespace VeloMediator.AspNetCore;

/// <summary>Which claims of the signed-in user the behaviors use.</summary>
public sealed class HttpRequestUserOptions
{
    /// <summary>
    /// The claims with the permanent identifier of the user. The first one that exists is used. The default is
    /// <see cref="ClaimTypes.NameIdentifier"/>, then <c>sub</c>. Do not use anything that can change or be given to somebody else, such as a
    /// name or a mail address.
    /// </summary>
    public IList<string> UserIdClaims { get; } = [ClaimTypes.NameIdentifier, "sub"];

    /// <summary>The claim with the group, for example a tenant or a department. The default is null: there are no groups.</summary>
    public string? GroupIdClaim { get; set; }
}
