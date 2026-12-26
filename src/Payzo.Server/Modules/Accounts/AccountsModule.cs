using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using Payzo.Server.Database;
using Payzo.Server.Modules.Accounts.Approvals;
using Payzo.Server.Modules.Accounts.Codes;
using Payzo.Server.Modules.Accounts.Codes.Providers;
using Payzo.Server.Modules.Accounts.Contracts;
using Payzo.Server.Modules.Accounts.Customers;
using Payzo.Server.Modules.Accounts.Passkeys;
using Payzo.Server.Modules.Accounts.Sessions;
using Payzo.Server.Modules.Accounts.SignIn;
using Payzo.Server.Modules.Accounts.Welcome;
using Payzo.Server.Operations;

namespace Payzo.Server.Modules.Accounts;

/// <summary>Sign-up, sign-in, PIN, passkeys, phones and freezing.</summary>
internal sealed class AccountsModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<AccountsDbContext>(AccountsDbContext.Schema);
        builder.Services.AddOptions<SessionLifetimes>()
            .BindConfiguration(SessionLifetimes.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddScoped<ISignedInPhones, SignedInPhones>();
        if (builder.IsWorker())
        {
            return; // it only asks who is signed in where, and gets none of the secrets for the rest
        }

        builder.Services.AddOptions<SignInOptions>()
            .BindConfiguration(SignInOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<SignInOptions>, SignInOptions.Validator>();
        builder.Services.AddOptions<BotCheckOptions>()
            .BindConfiguration(BotCheckOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton<Phones>();
        builder.Services.AddSingleton<SignInLog>();
        builder.Services.AddSingleton<BotCheck>();
        AddCodes(builder);
        builder.Services.AddSingleton<SignInAttempts>();
        builder.Services.AddSingleton<PinTurns>();
        builder.Services.AddScoped<CustomerDirectory>();
        builder.Services.AddScoped<ICustomerProfile, CustomerProfile>();
        builder.Services.AddScoped<IPhoneBook, PhoneBook>();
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

    /// <summary>Everything around the codes: who gets one, how it is sent, and what it costs.</summary>
    private static void AddCodes(IHostApplicationBuilder builder)
    {
        builder.Services.AddSingleton<CodeLog>();
        builder.Services.AddSingleton<CodeBudget>();
        builder.Services.AddSingleton<CodeGuesses>();
        builder.Services.AddSingleton<Devices>();
        builder.Services.AddSingleton<ReceivedCodes>();
        builder.Services.AddScoped<SentMessages>();
        builder.Services.AddScoped<SignInCodes>();

        builder.Services.AddOptions<TelegramOptions>()
            .BindConfiguration(TelegramOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<TelegramOptions>, TelegramOptions.Validator>();
        builder.Services.AddOptions<SmsOptions>()
            .BindConfiguration(SmsOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<SmsOptions>, SmsOptions.Validator>();

        // The order matters: SMS costs much more, so it comes second. A setting that makes no sense stops the server later.
        if (builder.Configuration[$"{SignInOptions.Section}:{nameof(SignInOptions.CodeSender)}"] == nameof(CodeSender.DeveloperInbox))
        {
            builder.Services.AddSingleton<DeveloperInbox>();
            builder.Services.AddSingleton<ICodeSender>(services => services.GetRequiredService<DeveloperInbox>());
            return;
        }

        if (builder.Configuration[$"{SignInOptions.Section}:{nameof(SignInOptions.CodeSender)}"] == nameof(CodeSender.Screen))
        {
            builder.Services.AddSingleton<ICodeSender, ScreenCodes>();
            return;
        }

        builder.Services.AddCodeProvider<TelegramGateway, TelegramOptions>(
            telegram => telegram.Address, telegram => new AuthenticationHeaderValue("Bearer", telegram.Token));
        if (builder.Configuration.GetValue<bool>($"{SmsOptions.Section}:{nameof(SmsOptions.IsOn)}"))
        {
            builder.Services.AddCodeProvider<InfobipSms, SmsOptions>(
                sms => sms.Address!, sms => new AuthenticationHeaderValue("App", sms.ApiKey));
        }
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
        beforeSignIn.MapGetBotCheck();
        beforeSignIn.MapAskForCode();
        beforeSignIn.MapCheckCode();
        beforeSignIn.MapSignIn();
        beforeSignIn.MapSignUp();

        switch (api.ServiceProvider.GetRequiredService<IOptions<SignInOptions>>().Value.CodeSender)
        {
            case CodeSender.DeveloperInbox:
                api.MapReadDeveloperInbox();
                break;
            case CodeSender.Telegram:
                api.MapTelegramReports();
                break;
        }
    }
}
