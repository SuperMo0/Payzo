using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Modules.Accounts.Welcome;

namespace Payzo.Server.Modules.Accounts;

/// <summary>Sign-up, sign-in, PIN, passkeys, phones and freezing.</summary>
internal sealed class AccountsModule : IModule
{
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
        builder.Services.AddSingleton<PinTurns>();
        builder.Services.AddScoped<CustomerDirectory>();
        builder.Services.AddScoped<ICustomerProfile, CustomerProfile>();
        builder.Services.AddScoped<SignInState>();
        builder.Services.AddScoped<OneTimeNotes>();
        builder.Services.AddScoped<ApprovalsInAdvance>();
        builder.Services.AddScoped<IApprovalsInAdvance>(services => services.GetRequiredService<ApprovalsInAdvance>());
        builder.Services.AddScoped<Proofs>();
        builder.Services.AddScoped<IApprovals>(services => services.GetRequiredService<Proofs>());

        builder.Services.AddCustomerIdentity();
        builder.Services.AddSessions();
        builder.Services.AddPasskeys();
    }

    public void MapEndpoints(IEndpointRouteBuilder api)
    {
        api.MapGetMe();
        api.MapChangePin();
        api.MapTurnPasskeyOnOrOff();
        api.MapApprove();
        api.MapGetWelcome();

        api.MapGetSession();
        api.MapSignOut();
        api.MapNoteActivity();
        api.MapUnlock();

        var beforeSignIn = api.MapGroup("").AllowAnonymous();
        beforeSignIn.MapGetSignIn();
        beforeSignIn.MapAskForCode();
        beforeSignIn.MapCheckCode();
        beforeSignIn.MapSignIn();
        beforeSignIn.MapSignUp();

        if (api.ServiceProvider.GetRequiredService<IOptions<SignInOptions>>().Value.CodeSender == CodeSender.DeveloperInbox)
        {
            api.MapReadDeveloperInbox();
        }
    }
}
