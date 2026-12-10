using System.Collections.Immutable;
using CanDoItAll.Modules.Workspace.ApiAccess.Contracts;
using Microsoft.Extensions.Options;
using static CanDoItAll.Modules.Workspace.ApiAccess.ApiAccessScopeNames;

namespace CanDoItAll.Modules.Workspace.ApiAccess.Presentation;

public sealed class ApiAccessConfigurationOwner(IApiTokenService tokens, IApiTokenAdministrationAccess access,
    IOptions<ApiAccessOptions> options) : IApiAccessConfigurationOwner {
    public Task<ApiAccessConfiguration> ReadAsync(CancellationToken cancellationToken) {
        cancellationToken.ThrowIfCancellationRequested();
        var status = tokens.GetStatus();
        return Task.FromResult(new ApiAccessConfiguration(status.ApiEnabled, status.OpenApiEnabled, status.SwaggerUiEnabled,
            status.AuthorizationEnabled, status.SigningKeyConfigured, status.Issuer, status.Audience,
            status.DefaultTokenLifetimeMinutes, status.MaxTokenLifetimeMinutes, status.UserAuthenticationEnabled,
            status.AccessManagementEnabled, status.UserTokenLifetimeMinutes, options.Value.BootstrapAdmin.UserName,
            ApiScopeCatalog.All.Select(scope => new ApiScopeChoice(scope.Name, scope.Label, scope.Description, scope.Section,
                scope.UserSelectable, scope.MachineSelectable, scope.Sensitive)).ToImmutableArray(), ApiAccessScopeNames.Api) {
            UserPresets = [
                new("Project reader", [ReadProjects]),
                new("Project author", [ReadProjects, WriteProjectStructure, ReadWorkflows, ReadProcesses, ReadAgents, SubmitTransfer]),
                new("Project manager", [ReadProjects, WriteProjects, ReadWorkflows, WriteWorkflows, ExecuteWorkflows, ReadProcesses,
                    WriteProcesses, ExecuteProcesses, ReadAgents, ExecuteAgents, DelegateWorkspaceAccess, ManageTransfers])
            ]
        });
    }

    public ValueTask<bool> CanManageAsync(CancellationToken cancellationToken) => access.CanManageAsync(cancellationToken);
}
