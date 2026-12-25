using Microsoft.Extensions.Options;

namespace Payzo.Server.Operations;

/// <summary>Where people open the app. The setting is <c>SignIn:PublicAddress</c>, because the codes for signing in needed it first.</summary>
internal sealed class OwnWebsite
{
    public const string Section = "SignIn";

    /// <summary>What is wrong if <see cref="IsGood"/> says no.</summary>
    public const string Wrong = $"{Section}:{nameof(PublicAddress)} has to be Payzo's own address, such as https://payzo.example";

    public Uri? PublicAddress { get; init; }

    /// <summary>On a developer's own computer it may be without HTTPS.</summary>
    public static bool IsGood(Uri? address, IHostEnvironment environment) =>
        address is not null && address.IsAbsoluteUri && address.PathAndQuery == "/"
        && (address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && environment.IsDevelopment()));

    internal sealed class Validator(IHostEnvironment environment) : IValidateOptions<OwnWebsite>
    {
        public ValidateOptionsResult Validate(string? name, OwnWebsite options) =>
            IsGood(options.PublicAddress, environment) ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(Wrong);
    }
}
