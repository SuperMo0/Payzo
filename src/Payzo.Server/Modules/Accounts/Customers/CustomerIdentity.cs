using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Payzo.Server.Modules.Accounts.Passkeys;

namespace Payzo.Server.Modules.Accounts.Customers;

internal static class CustomerIdentity
{
    /// <summary>ASP.NET Core Identity keeps the accounts, checks PINs and counts wrong ones.</summary>
    public static void AddCustomerIdentity(this IServiceCollection services)
    {
        services.AddIdentityCore<Customer>(options =>
            {
                // Six digits. ObviousPins says which ones aren't allowed.
                options.Password = new()
                {
                    RequiredLength = 6,
                    RequireDigit = false,
                    RequireLowercase = false,
                    RequireUppercase = false,
                    RequireNonAlphanumeric = false,
                };
                // CustomerDirectory decides about pauses.
                options.Lockout.MaxFailedAccessAttempts = int.MaxValue;
            })
            .AddUserStore<CustomerStore>()
            .AddPasswordValidator<ObviousPins>()
            .AddTokenProvider<DataProtectorTokenProvider<Customer>>(TokenOptions.DefaultProvider); // for a new PIN
        services.AddScoped(provider => (CustomerStore)provider.GetRequiredService<IUserStore<Customer>>());
        services.AddSingleton<IPasswordHasher<Customer>, PinHasher>();
        // It looks for others with the same name, whom row-level security hides. The table's index refuses a second one.
        services.RemoveAll<IUserValidator<Customer>>();
    }
}
