using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Payzo.Server.Database;
using Payzo.Server.Security;

namespace Payzo.Server.Modules.Accounts.Sessions;

/// <summary>
/// Access tokens: signed JSON Web Tokens that the app sends with every request, and keeps only in memory.
/// They hold the ids of the customer and the session, and nothing about the person.
/// </summary>
internal sealed class AccessTokens(IOptions<Keys> keys, TimeProvider time) : IConfigureNamedOptions<JwtBearerOptions>
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private const string Issuer = "payzo";
    private const string Type = "at+jwt";
    private static readonly JsonWebTokenHandler Handler = new();

    private readonly KeyVersions _keys = keys.Value.AccessTokens;

    public string Create(Guid customerId, Guid sessionId)
    {
        var now = time.GetUtcNow().UtcDateTime;
        return Handler.CreateToken(new SecurityTokenDescriptor
        {
            TokenType = Type,
            Issuer = Issuer,
            Audience = Issuer,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + Lifetime,
            Subject = new(
            [
                new(JwtRegisteredClaimNames.Sub, customerId.ToString()),
                new(JwtRegisteredClaimNames.Sid, sessionId.ToString()),
            ]),
            SigningCredentials = new(KeyOf(_keys.Current, _keys.CurrentKey), SecurityAlgorithms.HmacSha256),
        });
    }

    /// <summary>How the server checks the token of each request.</summary>
    public void Configure(string? name, JwtBearerOptions options)
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new()
        {
            ValidIssuer = Issuer,
            ValidAudience = Issuer,
            ValidTypes = [Type],
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            IssuerSigningKeys = _keys.Versions.Keys.Select(version => KeyOf(version, Convert.FromBase64String(_keys.Versions[version]))),
            // The start isn't checked, because the clocks of the two copies are never exactly the same.
            LifetimeValidator = (_, expires, _, _) => expires > time.GetUtcNow().UtcDateTime,
        };
        options.Events = new() { OnTokenValidated = SetCustomerAsync };
    }

    public void Configure(JwtBearerOptions options) => Configure(name: null, options);

    /// <summary>
    /// From here on, the request is for this customer. The session has to be there still, so signing out counts at
    /// once and not when the token expires.
    /// </summary>
    private static async Task SetCustomerAsync(TokenValidatedContext context)
    {
        var services = context.HttpContext.RequestServices;
        var cancellationToken = context.HttpContext.RequestAborted;
        services.GetRequiredService<CurrentCustomer>().Set(IdIn(context.Principal, JwtRegisteredClaimNames.Sub));
        var sessionId = IdIn(context.Principal, JwtRegisteredClaimNames.Sid);

        var database = services.GetRequiredService<AccountsDbContext>();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await database.Sessions.AnyAsync(session => session.Id == sessionId, cancellationToken))
        {
            context.Fail("The session is over.");
        }
    }

    private static Guid IdIn(ClaimsPrincipal? person, string claim) => Guid.Parse(person!.FindFirstValue(claim)!);

    private static SymmetricSecurityKey KeyOf(byte version, byte[] key) => new(key) { KeyId = $"{version}" };
}
