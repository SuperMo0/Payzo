using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Modules.Accounts.Welcome;

namespace Payzo.Server.Modules.Accounts;

/// <summary>Sign-up, sign-in, PIN, passkeys, phones and freezing.</summary>
internal sealed class AccountsModule : IModule
{
    private const string OnePerProcessor = "one-per-processor";

    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<AccountsDbContext>(AccountsDbContext.Schema);

        builder.Services.AddOptions<SignInOptions>()
            .BindConfiguration(SignInOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<SignInOptions>, SignInOptions.Validator>();
        builder.Services.AddOptions<SessionLifetimes>()
            .BindConfiguration(SessionLifetimes.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton<Phones>();
        builder.Services.AddSingleton<SignInLog>();
        builder.Services.AddSingleton<SignInCodes>();
        builder.Services.AddSingleton<DeveloperInbox>();
        builder.Services.AddSingleton<ICodeSender>(services =>
            services.GetRequiredService<IOptions<SignInOptions>>().Value.CodeSender switch
            {
                CodeSender.DeveloperInbox => services.GetRequiredService<DeveloperInbox>(),
                var other => throw new InvalidOperationException($"Nothing sends codes with {other}."),
            });
        builder.Services.AddSingleton<SignInAttempts>();
        builder.Services.AddScoped<CustomerDirectory>();
        builder.Services.AddScoped<SignInState>();

        builder.Services.AddCustomerIdentity();
        builder.Services.AddSessions();

        // Hashing a PIN keeps a processor and 64 MB busy. Further requests wait, so they can't slow everybody else down.
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status503ServiceUnavailable;
            options.AddConcurrencyLimiter(OnePerProcessor, limiter =>
                (limiter.PermitLimit, limiter.QueueLimit) = (Environment.ProcessorCount, 100));
        });
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGetMe();
        api.MapGetWelcome();

        api.MapGetSession();
        api.MapSignOut();

        var beforeSignIn = api.MapGroup("").AllowAnonymous();
        beforeSignIn.MapGetSignIn();
        beforeSignIn.MapAskForCode();
        beforeSignIn.MapCheckCode();

        var withPin = beforeSignIn.MapGroup("").RequireRateLimiting(OnePerProcessor);
        withPin.MapSignIn();
        withPin.MapSignUp();

        if (api.ServiceProvider.GetRequiredService<IOptions<SignInOptions>>().Value.CodeSender == CodeSender.DeveloperInbox)
        {
            api.MapReadDeveloperInbox();
        }
    }
}
