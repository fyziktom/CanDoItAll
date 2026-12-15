namespace CanDoItAll.Modules.SchedulerPlanner;

public sealed record SchedulerMandate(Guid InstanceId, Guid ProfileId, Guid PlanId, Guid DefinitionRevision,
    Guid? AccountId, long? AuthenticationRevision, string? AdministratorGeneration, DateTimeOffset GrantedAtUtc);

public interface ISchedulerMandatePolicy {
    Task RequireOperatorAsync(CancellationToken token);
    Task<SchedulerMandate> AuthorizeAsync(SchedulerPlan plan, CancellationToken token);
    Task<bool> IsCurrentAsync(SchedulerMandate mandate, CancellationToken token);
}

internal sealed class UnavailableSchedulerMandates : ISchedulerMandatePolicy {
    public Task RequireOperatorAsync(CancellationToken token) => throw Unavailable();
    public Task<SchedulerMandate> AuthorizeAsync(SchedulerPlan plan, CancellationToken token) => throw Unavailable();
    public Task<bool> IsCurrentAsync(SchedulerMandate mandate, CancellationToken token) => throw Unavailable();

    private static UnauthorizedAccessException Unavailable() =>
        new("Shared scheduling requires a registered account and mandate policy.");
}
