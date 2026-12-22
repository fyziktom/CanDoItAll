using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedKernel;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Api;

internal sealed class PromptFirewallApiGate {
    private sealed record Window(DateTimeOffset Deadline);
    private readonly IClock clock;
    private readonly ILogger<PromptFirewallApiGate> logger;
    private Window? current;

    public PromptFirewallApiGate(IOptions<ApiAccessOptions> options, IClock clock, ILogger<PromptFirewallApiGate> logger) {
        this.clock = clock;
        this.logger = logger;
        var api = options.Value;
        Available = api.Enabled && api.Authorization.Enabled;
        var now = clock.GetUtcNow();
        if (Available && api.PromptFirewallManagement.EnabledUntilUtc is { } deadline && deadline > now) {
            if (deadline.Offset != TimeSpan.Zero || deadline > now.AddHours(1)) {
                throw new InvalidOperationException("Api:PromptFirewallManagement:EnabledUntilUtc must be UTC and at most one hour after startup.");
            }
            Open(deadline, "host configuration");
        }
    }

    internal bool Available { get; }
    internal DateTimeOffset? OpenUntilUtc => Active?.Deadline;

    private Window? Active {
        get {
            var window = Volatile.Read(ref current);
            if (window is null || window.Deadline > clock.GetUtcNow()) {
                return window;
            }
            Interlocked.CompareExchange(ref current, null, window);
            return null;
        }
    }

    internal void Open(string actor) => Open(clock.GetUtcNow().AddMinutes(15), actor);

    private void Open(DateTimeOffset deadline, string actor) {
        if (!Available) {
            throw new InvalidOperationException("Prompt firewall HTTP administration requires API authorization.");
        }
        Interlocked.Exchange(ref current, new Window(deadline));
        logger.LogInformation("Prompt firewall HTTP administration opened by {Actor} until {Deadline}", actor, deadline);
    }

    internal void Close(string actor) {
        Interlocked.Exchange(ref current, null);
        logger.LogInformation("Prompt firewall HTTP administration closed by {Actor}", actor);
    }

    internal bool Admit(HttpContext http) {
        var credential = http.Features.Get<ValidatedApiCredential>();
        var authorized = credential switch {
            { Kind: ApiCredentialKind.AdministratorSession, Session.IsAdministrator: true } => true,
            { Kind: ApiCredentialKind.Machine } => ApiAuthorizationPolicies.HasScope(http.User, ApiAccessScopeNames.ManagePromptFirewall),
            _ => false
        };
        if (!authorized || Active is not { } window) {
            return false;
        }
        http.Features.Set(window);
        return true;
    }

    internal bool IsCurrent(HttpContext http) =>
        http.Features.Get<Window>() is { } admitted && ReferenceEquals(admitted, Active);
}
