using Payzo.Server.Database;
using Payzo.Server.Modules.Admin.Audit;
using Payzo.Server.Modules.Admin.Contracts;

namespace Payzo.Server.Modules.Admin;

/// <summary>Staff cases, second-person approvals and the audit log.</summary>
internal sealed class AdminModule : IModule
{
    public void AddServices(IHostApplicationBuilder builder)
    {
        builder.AddModuleDatabase<AdminDbContext>(AdminDbContext.Schema);
        builder.Services.AddSingleton<IAuditLog, AuditLog>();
    }
}
