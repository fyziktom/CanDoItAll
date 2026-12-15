using Bunit;
using CanDoItAll.Modules.Processes;
using CanDoItAll.Processes.Abstractions;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Runtime;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Processes.UI;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Processes;

public sealed partial class ProcessWorkspaceShellTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retired_new_intent_cleanup_cannot_launch_or_clear_successor_busy_state(bool fail) {
        var authority = new LaunchOperatorSource(ProcessPreparedLaunchFixture.Local(Guid.NewGuid()));
        var store = new RetainedLaunchStore(null);
        using var context = CreateContext(out var client, services: LaunchServices(authority, store, new LaunchStateStore(null)));
        client.ShellResultTransform = (_, projection) => projection with {
            Commands = projection.Commands.Select(command => command.Kind == ProcessWorkspaceCommandKind.LaunchRun
                ? command with { IsEnabled = true, DisabledReason = null } : command).ToArray()
        };
        context.JSInterop.Setup<string?>("sessionStorage.getItem", _ => true).SetResult(Guid.NewGuid().ToString("D"));
        var cut = context.Render<ProcessWorkspaceShell>();
        cut.WaitForElement("[data-testid='processes-shell']");
        await InvokeLaunchAsync(cut);
        var removing = context.JSInterop.SetupVoid("sessionStorage.removeItem", _ => true);
        var originalKey = ((IProcessWorkspaceSession)cut.Instance).PendingLaunchStorageKey;
        var clearing = cut.InvokeAsync(() => ((IProcessWorkspaceSession)cut.Instance).StartNewProcessLaunchAsync());
        cut.WaitForAssertion(() => Assert.Single(removing.Invocations));
        Assert.Equal(originalKey, Assert.Single(removing.Invocations).Arguments[0]);
        client.DeferShellRequests = true;
        await cut.InvokeAsync(() => cut.Render(p => p.Add(c => c.ProjectId, Guid.NewGuid())));
        if (fail) {
            removing.SetException(new InvalidOperationException("Retired cleanup details"));
        } else {
            removing.SetVoidResult();
        }
        await clearing;
        Assert.True(((IProcessWorkspaceSession)cut.Instance).IsBusy);
        Assert.Single(authority.ProjectCaptures);
        Assert.Equal(0, store.ContinuationCalls);
        Assert.DoesNotContain("Retired cleanup details", cut.Markup, StringComparison.Ordinal);
        await context.DisposeRenderedComponentsAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retired_feed_receipt_cannot_refresh_or_clear_successor_busy_state(bool fail) {
        using var context = CreateContext(out var client);
        var cut = context.Render<ProcessWorkspaceShell>(p => p.Add(c => c.IsCatalog, true));
        cut.WaitForElement("[data-testid='processes-shell']");
        client.FeedCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var feeding = cut.InvokeAsync(() => cut.Find("[data-testid='processes-feed-defaults']").ClickAsync(new MouseEventArgs()));
        cut.WaitForAssertion(() => Assert.Equal(1, client.FeedDefaultsCommandCount));
        var initialRequests = client.Requests.Count;
        client.DeferShellRequests = true;
        var successorProjectId = Guid.NewGuid();
        await cut.InvokeAsync(() => cut.Render(p => p.Add(c => c.ProjectId, successorProjectId)));
        var successor = await client.DeferredShellRequestStarted.Task.WaitAsync(BunitContext.DefaultWaitTimeout);
        Assert.Equal(successorProjectId, successor.Scope.ProjectId);
        Assert.Equal(initialRequests + 1, client.Requests.Count);
        var requestCount = client.Requests.Count;
        if (fail) {
            client.FeedCompletion.SetException(new InvalidOperationException("Retired feed details"));
        } else {
            client.FeedCompletion.SetResult(new(Guid.NewGuid(), ProcessDefinitionCatalogCommandKind.FeedDefaults,
                ProcessDefinitionCatalogCommandStatus.Accepted, new("retired"), 1, Now, "Retired feed receipt"));
        }
        await feeding;
        Assert.True(((IProcessWorkspaceSession)cut.Instance).IsBusy);
        Assert.Equal(requestCount, client.Requests.Count);
        Assert.DoesNotContain("Retired feed", cut.Markup, StringComparison.Ordinal);
        await context.DisposeRenderedComponentsAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Retired_launch_observation_cannot_clear_the_successor_read_busy_state(bool fail) {
        var store = new RetainedLaunchStore(null);
        using var context = CreateContext(out var client, services: LaunchServices(
            new LaunchOperatorSource(ProcessPreparedLaunchFixture.Local(Guid.NewGuid())), store, new LaunchStateStore(null)));
        client.ShellResultTransform = (_, projection) => projection with {
            Commands = projection.Commands.Select(command => command.Kind == ProcessWorkspaceCommandKind.LaunchRun
                ? command with { IsEnabled = true, DisabledReason = null } : command).ToArray()
        };
        var storage = context.JSInterop.Setup<string?>("sessionStorage.getItem", _ => true);
        var cut = context.Render<ProcessWorkspaceShell>();
        cut.WaitForElement("[data-testid='processes-shell']");
        var launching = InvokeLaunchAsync(cut);
        cut.WaitForAssertion(() => Assert.Single(storage.Invocations));
        client.DeferShellRequests = true;
        await cut.InvokeAsync(() => cut.Render(parameters => parameters.Add(component => component.ProjectId, Guid.NewGuid())));
        if (fail) {
            storage.SetException(new InvalidOperationException("Retired storage failure"));
        } else {
            storage.SetResult(Guid.NewGuid().ToString("D"));
        }
        await launching;
        Assert.True(((IProcessWorkspaceSession)cut.Instance).IsBusy);
        Assert.DoesNotContain("Retired storage failure", cut.Markup, StringComparison.Ordinal);
        Assert.Equal(0, store.ContinuationCalls);
    }

    [Fact]
    public async Task Launch_missing_browser_preparation_remains_explicit_without_creating_a_replacement() {
        var intent = Guid.NewGuid();
        var authority = new LaunchOperatorSource(ProcessPreparedLaunchFixture.Local(Guid.NewGuid()));
        var store = new RetainedLaunchStore(null);
        using var context = CreateLaunchContext(LaunchServices(authority, store, new LaunchStateStore(null)));
        context.JSInterop.Setup<string?>("sessionStorage.getItem", _ => true).SetResult(intent.ToString("D"));
        var cut = context.Render<ProcessWorkspaceShell>();
        cut.WaitForElement("[data-testid='processes-shell']");
        await InvokeLaunchAsync(cut);
        cut.WaitForAssertion(() => Assert.Contains(intent.ToString("D"), cut.Markup, StringComparison.Ordinal));
        Assert.NotNull(cut.Find("[data-testid='processes-launch-new-intent']"));
        Assert.Equal(0, store.ContinuationCalls);
        Assert.Single(authority.ProjectCaptures);
        Assert.Null(authority.ProjectCaptures[0]);
        Assert.DoesNotContain(context.JSInterop.Invocations, invocation => invocation.Identifier == "sessionStorage.setItem");
    }

    [Theory]
    [InlineData(ProcessLaunchContinuationState.Started, true)]
    [InlineData(ProcessLaunchContinuationState.Accepted, false)]
    public async Task Launch_restores_the_accepted_browser_intent_without_recapturing_a_new_project_lifetime(
        ProcessLaunchContinuationState continuation, bool acknowledged) {
        var profile = Guid.NewGuid();
        var project = Guid.NewGuid();
        var originalAuthority = ProcessPreparedLaunchFixture.Local(profile, new(profile, project, Guid.NewGuid()));
        var preparation = ProcessPreparedLaunchFixture.Create(originalAuthority, new(Guid.NewGuid()));
        var request = preparation.Request with { DefinitionKey = "blazor-app-delivery", Execute = true };
        preparation = preparation with { Request = request, RequestFingerprint = ProcessLaunchIntentFingerprint.Compute(request) };
        var retained = new ProcessPreparedLaunchSnapshot(preparation, "retained-component-evidence", 9,
            continuation, ProcessProjectAdmissionFixture.Now, true,
            ProcessLaunchLinkDeliveryState.NotRequested, null, null);
        var store = new RetainedLaunchStore(retained);
        var authorities = new LaunchOperatorSource(originalAuthority with { ProjectAdmission = null });
        using var context = CreateLaunchContext(LaunchServices(authorities, store, new LaunchStateStore(preparation.InitialCommit.Mutation.State)));
        context.JSInterop.Setup<string?>("sessionStorage.getItem", _ => true).SetResult(preparation.CallerIntentId!.Value.Value.ToString("D"));
        var cut = context.Render<ProcessWorkspaceShell>(parameters => parameters.Add(component => component.ProjectId, project));
        cut.WaitForElement("[data-testid='processes-shell']");
        await InvokeLaunchAsync(cut);
        Assert.Contains(preparation.InitialCommit.Mutation.State.RunId.Value.ToString("D"),
            context.Services.GetRequiredService<NavigationManager>().Uri, StringComparison.Ordinal);
        Assert.Single(authorities.ProjectCaptures);
        Assert.Null(authorities.ProjectCaptures[0]);
        Assert.Equal(1, store.ContinuationCalls);
        Assert.Contains(context.JSInterop.Invocations, invocation => invocation.Identifier == "sessionStorage.setItem");
        Assert.Equal(acknowledged, context.JSInterop.Invocations.Any(invocation => invocation.Identifier == "sessionStorage.removeItem"));
    }

    private static BunitContext CreateLaunchContext(Action<IServiceCollection> services) {
        var context = CreateContext(out var client, services: services);
        client.ShellResultTransform = (_, projection) => projection with {
            Authorization = projection.Authorization with { CanLaunchRuns = true },
            Commands = projection.Commands.Select(command => command.Kind == ProcessWorkspaceCommandKind.LaunchRun
                ? command with { IsEnabled = true, DisabledReason = null } : command).ToArray()
        };
        return context;
    }

    // The launch collaborators are registered before the renderer is built.
    private static Action<IServiceCollection> LaunchServices(IProcessLaunchOperatorAuthoritySource authority,
        IProcessPreparedLaunchStore store, IProcessRuntimeStateStore states)
        => services => {
            services.AddSingleton(authority);
            services.AddSingleton(store);
            services.AddSingleton(ObservationOnlyLaunchService(store, states));
        };

    private static Task InvokeLaunchAsync(IRenderedComponent<ProcessWorkspaceShell> cut)
        => cut.Find("[data-testid='processes-command-launchrun']").ClickAsync(new MouseEventArgs());

    private static ProcessLaunchApplicationService ObservationOnlyLaunchService(IProcessPreparedLaunchStore store, IProcessRuntimeStateStore states)
        => new(null!, new FixedProcessProjectionClock(Now), null!, null!, null!, null!, states, null!, null!, null!, null!, null!, null!, null!, store);

    private sealed class LaunchOperatorSource(ProcessLaunchAuthority authority) : IProcessLaunchOperatorAuthoritySource {
        public List<Guid?> ProjectCaptures { get; } = [];
        public Task<ProcessLaunchAuthority> CaptureInteractiveLaunchAsync(Guid? projectId, CancellationToken cancellationToken = default) =>
            CaptureLocalAsync(projectId, ProcessLaunchOperatorSurface.UserInterface, cancellationToken);

        public Task<ProcessLaunchAuthority> CaptureLocalAsync(Guid? projectId, ProcessLaunchOperatorSurface surface,
            CancellationToken cancellationToken = default) {
            ProjectCaptures.Add(projectId);
            if (projectId is not null) {
                throw new InvalidOperationException("The restored launch must use its original project lifetime.");
            }
            return Task.FromResult(authority);
        }
        public Task<ProcessLaunchAuthority> CaptureAuthenticatedAsync(Guid? projectId, string subjectId, DateTimeOffset expiresAtUtc,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class LaunchStateStore(ProcessRuntimeStateSnapshot? state) : IProcessRuntimeStateStore {
        public Task<ProcessRuntimeStateSnapshot?> LoadAsync(ProcessRunId runId, CancellationToken cancellationToken = default)
            => Task.FromResult(state?.RunId == runId ? state : null);
    }

    private sealed class RetainedLaunchStore(ProcessPreparedLaunchSnapshot? saved) : IProcessPreparedLaunchStore {
        public int ContinuationCalls { get; private set; }
        public Task<ProcessPreparedLaunchSnapshot?> FindByIntentAsync(ProcessLaunchIntentId intentId, CancellationToken cancellationToken = default)
            => Task.FromResult(saved?.Preparation.CallerIntentId == intentId ? saved : null);
        public Task<ProcessPreparedLaunchSnapshot?> GetAsync(ProcessLaunchAdmissionId admissionId, CancellationToken cancellationToken = default)
            => Task.FromResult(saved?.Preparation.AdmissionId == admissionId ? saved : null);
        public Task<ProcessLaunchContinuationClaim?> ClaimContinuationAsync(ProcessLaunchAdmissionId admissionId, CancellationToken cancellationToken = default) {
            Assert.Equal(saved!.Preparation.AdmissionId, admissionId);
            ContinuationCalls++;
            return Task.FromResult<ProcessLaunchContinuationClaim?>(null);
        }
        public Task<ProcessPreparedLaunchSnapshot?> FindByRunAsync(ProcessRunId runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ProcessPreparedLaunchSnapshot> PrepareAsync(ProcessPreparedLaunch preparation, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> RenewContinuationAsync(ProcessLaunchContinuationClaim claim, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CompleteContinuationAsync(ProcessLaunchContinuationClaim claim, ProcessLaunchContinuationState state, string? publicFailure,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ProcessLaunchAdmissionId>> ListPendingContinuationsAsync(int take, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
