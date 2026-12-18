using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Persistence;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.FileSystem;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Tests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

[Trait("Category", "FileSystemPortability")]
[Trait("Category", "HostPlatform")]
public sealed class FileSandboxWorkspaceStoreLockIntegrationTests
{
    [Fact]
    public async Task LoadCatalogAsync_reads_initialized_catalog_when_workspace_lock_is_held()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var workspaceFactory = scope.ServiceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>();
        var workspaceService = workspaceFactory.GetOrganizationWorkspaceService();
        var workspaceScope = workspaceFactory.GetOrganizationScope();

        _ = await workspaceService.ListAgentsAsync(includeTemplates: false);

        var store = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var lockPath = BuildWorkspaceLockPath(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        await using var workspaceLock = OpenExclusiveWorkspaceLock(lockPath);
        using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var catalog = await store.LoadCatalogAsync(cancellationTokenSource.Token);

        Assert.NotEmpty(catalog.Agents);
    }

    [Fact]
    public async Task GetExecutionRunDetailAsync_waits_for_workspace_lock_then_reads_initialized_run_detail()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var workspaceFactory = scope.ServiceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>();
        var workspaceService = workspaceFactory.GetOrganizationWorkspaceService();
        var workspaceScope = workspaceFactory.GetOrganizationScope();
        var store = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var agents = await workspaceService.ListAgentsAsync(includeTemplates: false);
        Assert.NotEmpty(agents);
        var agent = agents[0];

        var executionRunId = Guid.NewGuid();
        var createdAtUtc = DateTimeOffset.UtcNow;
        await store.SaveExecutionRunDetailAsync(
            new ExecutionRunDetail(
                new ExecutionRunRecord(
                    executionRunId,
                    agent.Id,
                    null,
                    "Lock regression validation",
                    "manual",
                    "lock-regression",
                    Guid.NewGuid().ToString("N"),
                    string.Empty,
                    "integration-test",
                    "integration-test",
                    "{}",
                    "Verify execution reads observe the workspace commit boundary.",
                    "Completed",
                    "OpenAI default",
                    "gpt-4.1",
                    ExecutionState.Completed,
                    RunOutcome.Succeeded,
                    createdAtUtc,
                    createdAtUtc,
                    createdAtUtc,
                    createdAtUtc,
                    string.Empty,
                    null,
                    []),
                null,
                [
                    new ExecutionLogEntry(
                        Guid.NewGuid(),
                        agent.Id,
                        null,
                        createdAtUtc,
                        ExecutionState.Completed,
                        "validation",
                        "Workspace read should wait for the active commit boundary.")
                    {
                        ExecutionRunId = executionRunId
                    }
                ],
                []));

        var lockPath = BuildWorkspaceLockPath(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var readStore = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        Task<ExecutionRunDetail?> readTask;

        await using (var workspaceLock = OpenExclusiveWorkspaceLock(lockPath))
        {
            readTask = readStore.GetExecutionRunDetailAsync(executionRunId);
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            Assert.False(readTask.IsCompleted);
        }

        var detail = await readTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(detail);

        var resolvedDetail = detail!;
        Assert.Equal(executionRunId, resolvedDetail.Run.Id);
        Assert.Single(resolvedDetail.ExecutionLog);
    }

    [Fact]
    public async Task ListExecutionRunsAsync_waits_for_workspace_lock_then_reads_run_summaries()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var workspaceFactory = scope.ServiceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>();
        var workspaceService = workspaceFactory.GetOrganizationWorkspaceService();
        var workspaceScope = workspaceFactory.GetOrganizationScope();
        var store = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var agents = await workspaceService.ListAgentsAsync(includeTemplates: false);
        Assert.NotEmpty(agents);
        var agent = agents[0];
        var executionRunId = Guid.NewGuid();
        var createdAtUtc = DateTimeOffset.UtcNow;

        await store.SaveExecutionRunDetailAsync(
            new ExecutionRunDetail(
                new ExecutionRunRecord(
                    executionRunId,
                    agent.Id,
                    null,
                    "Run summary validation",
                    "manual",
                    "run-list-regression",
                    Guid.NewGuid().ToString("N"),
                    string.Empty,
                    "integration-test",
                    "integration-test",
                    "{}",
                    "Verify run summary listing observes the workspace commit boundary.",
                    "Completed",
                    "OpenAI default",
                    "gpt-4.1",
                    ExecutionState.Completed,
                    RunOutcome.Succeeded,
                    createdAtUtc,
                    createdAtUtc,
                    createdAtUtc,
                    createdAtUtc,
                    string.Empty,
                    null,
                    []),
                null,
                [
                    new ExecutionLogEntry(
                        Guid.NewGuid(),
                        agent.Id,
                        null,
                        createdAtUtc,
                        ExecutionState.Completed,
                        "validation",
                        "Run summary listing should not read the full execution state.")
                    {
                        ExecutionRunId = executionRunId
                    }
                ],
                []));

        var lockPath = BuildWorkspaceLockPath(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        ISandboxWorkspaceExecutionRunStore readStore = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        Task<IReadOnlyList<ExecutionRunRecord>> readTask;

        await using (var workspaceLock = OpenExclusiveWorkspaceLock(lockPath))
        {
            readTask = readStore.ListExecutionRunsAsync();
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            Assert.False(readTask.IsCompleted);
        }

        var runs = await readTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(runs, run => run.Id == executionRunId);
    }

    [Fact]
    public async Task ChatSessionStore_creates_and_updates_split_session_projection()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var workspaceFactory = scope.ServiceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>();
        var workspaceService = workspaceFactory.GetOrganizationWorkspaceService();
        var workspaceScope = workspaceFactory.GetOrganizationScope();
        var agent = (await workspaceService.ListAgentsAsync(includeTemplates: false)).First();
        var store = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var chatSessionStore = (ISandboxWorkspaceChatSessionStore)store;
        var chatQueryStore = (ISandboxWorkspaceChatQueryStore)store;
        var now = DateTimeOffset.UtcNow;
        var session = new ChatSessionRecord(
            Id: Guid.NewGuid(),
            AgentId: agent.Id,
            Title: "Projection test",
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            RuntimeSessionKey: string.Empty,
            SerializedSessionStateJson: null,
            Messages: [],
            PendingApprovals: []);

        var createdSession = await chatSessionStore.CreateChatSessionAsync(session);
        var createdSummaries = await chatQueryStore.ListChatSessionSummariesAsync(agent.Id);

        Assert.Equal(session.Id, createdSession.Id);
        Assert.Contains(createdSummaries, summary => summary.Id == session.Id && summary.Title == "Projection test");

        var renamedSession = await chatSessionStore.RenameChatSessionAsync(new(agent.Id, createdSession.Id,
            createdSession.Title, "Projection test renamed", now.AddMinutes(1)));
        var loadedSession = await chatQueryStore.GetChatSessionAsync(session.Id);
        var renamedSummaries = await chatQueryStore.ListChatSessionSummariesAsync(agent.Id);

        Assert.Equal("Projection test renamed", renamedSession.Title);
        Assert.Equal("Projection test renamed", loadedSession?.Title);
        Assert.Contains(renamedSummaries, summary => summary.Id == session.Id && summary.Title == "Projection test renamed");
    }

    [Fact]
    public async Task CreateChatSessionAsync_does_not_read_unrelated_run_file_when_chat_index_exists()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var workspaceFactory = scope.ServiceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>();
        var workspaceService = workspaceFactory.GetOrganizationWorkspaceService();
        var workspaceScope = workspaceFactory.GetOrganizationScope();
        var store = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var layout = new FileSandboxWorkspaceStorageLayout(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var agent = (await workspaceService.ListAgentsAsync(includeTemplates: false)).First();
        var unrelatedRunId = Guid.NewGuid();
        await store.SaveExecutionRunDetailAsync(CreateRunDetail(unrelatedRunId, agent.Id, "Unrelated run"));
        Assert.True(File.Exists(layout.ExecutionChatIndexPath));

        await File.WriteAllTextAsync(
            layout.RunPath(unrelatedRunId),
            "{ this is not valid json",
            CancellationToken.None);

        var now = DateTimeOffset.UtcNow;
        var session = new ChatSessionRecord(
            Id: Guid.NewGuid(),
            AgentId: agent.Id,
            Title: "New session without a run",
            CreatedAtUtc: now,
            UpdatedAtUtc: now,
            RuntimeSessionKey: string.Empty,
            SerializedSessionStateJson: null,
            Messages: [],
            PendingApprovals: []);

        var createdSession = await ((ISandboxWorkspaceChatSessionStore)store).CreateChatSessionAsync(session);

        Assert.Equal(session.Id, createdSession.Id);
    }

    [Fact]
    public async Task SaveExecutionRunDetailAsync_does_not_load_unrelated_run_slices_in_split_storage()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var workspaceFactory = scope.ServiceProvider.GetRequiredService<ICanDoItAllAgentWorkspaceFactory>();
        var workspaceService = workspaceFactory.GetOrganizationWorkspaceService();
        var workspaceScope = workspaceFactory.GetOrganizationScope();
        var store = new FileSandboxWorkspaceStore(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var layout = new FileSandboxWorkspaceStorageLayout(application.ActiveProfile.WorkspaceRootPath, workspaceScope);
        var agents = await workspaceService.ListAgentsAsync(includeTemplates: false);
        Assert.NotEmpty(agents);
        var agent = agents[0];

        var unrelatedRunId = Guid.NewGuid();
        await store.SaveExecutionRunDetailAsync(CreateRunDetail(unrelatedRunId, agent.Id, "Unrelated run"));

        var unrelatedReceiptsRoot = layout.RunReceiptsRoot(unrelatedRunId);
        Directory.CreateDirectory(unrelatedReceiptsRoot);
        await File.WriteAllTextAsync(
            Path.Combine(unrelatedReceiptsRoot, "corrupt-receipt.json"),
            "{ this is not valid json",
            CancellationToken.None);

        var targetRunId = Guid.NewGuid();
        await store.SaveExecutionRunDetailAsync(CreateRunDetail(targetRunId, agent.Id, "Target run"));

        var savedDetail = await store.GetExecutionRunDetailAsync(targetRunId);

        Assert.NotNull(savedDetail);
        Assert.Equal(targetRunId, savedDetail!.Run.Id);
    }

    [Theory]
    [InlineData(RunMutationForm.RunOnly)]
    [InlineData(RunMutationForm.CatalogAndRun)]
    public async Task UpdateExecutionRunDetailAsync_prepares_competing_mutations_once_and_refuses_the_changed_original(RunMutationForm form) {
        await using var environment = CanDoItAllTestEnvironment.Create("workspace-prepared-contention");
        var profile = environment.CreateInMemoryProfile("primary");
        var workspaceScope = WorkspaceScopeDescriptor.Sandbox;
        var firstStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, workspaceScope);
        var secondStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, workspaceScope);
        var agent = (await firstStore.LoadCatalogAsync()).Agents.First();
        var original = await firstStore.SaveExecutionRunDetailAsync(CreateRunDetail(Guid.NewGuid(), agent.Id, "Atomic run mutation"));
        var layout = new FileSandboxWorkspaceStorageLayout(profile.WorkspaceRootPath, workspaceScope);
        var writer = new DurableFileWriter(new PhysicalFileSystemPathPolicyFactory());
        var runKey = Assert.Single(FileSandboxWorkspaceWriteSet.Run(original.Run, original.Run, readsAgent: false).LockPaths(layout));
        IAsyncDisposable? held = await writer.AcquireCoordinationAsync(layout.RootPath, runKey, TimeSpan.FromSeconds(5),
            requirePrivateUnixMode: false, CancellationToken.None);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbackCount = 0;
        var accepted = new ExecutionRunDetail?[2];
        Task<Exception?>[] attempts = [];
        Exception? primary = null;
        var outcomesObserved = false;
        try {
            attempts = [AttemptAsync(firstStore, 0), AttemptAsync(secondStore, 1)];
            await prepared.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(2, callbackCount);
            Assert.All(accepted, Assert.Null);
            var release = held;
            held = null;
            await release.DisposeAsync();
            var outcomes = await Task.WhenAll(attempts).WaitAsync(TimeSpan.FromSeconds(5));
            outcomesObserved = true;
            Assert.Single(outcomes, outcome => outcome is null);
            var failure = Assert.Single(outcomes, outcome => outcome is not null);
            if (form == RunMutationForm.CatalogAndRun) {
                var conflict = Assert.IsType<SandboxWorkspaceConcurrencyException>(failure);
                Assert.Equal(conflict.ExpectedRevision + 1, conflict.ActualRevision);
            } else {
                Assert.Equal(SandboxWorkspacePublicationConflictKind.OriginalBytesChanged,
                    Assert.IsType<SandboxWorkspacePublicationConflictException>(failure).Kind);
            }
            var committed = Assert.Single(accepted.OfType<ExecutionRunDetail>());
            var saved = Assert.IsType<ExecutionRunDetail>(await firstStore.GetExecutionRunDetailAsync(original.Run.Id));
            Assert.Equal(original.Run.Revision + 1, saved.Run.Revision);
            Assert.Equal(committed.Run.ResultSummary, saved.Run.ResultSummary);
            Assert.Equal(2, callbackCount);
            await using var reacquired = await writer.AcquireCoordinationAsync(layout.RootPath, runKey, TimeSpan.FromSeconds(5),
                requirePrivateUnixMode: false, cancellation.Token);
        } catch (Exception failure) {
            primary = failure;
        } finally {
            var failures = new List<Exception>();
            if (primary is not null) {
                failures.Add(primary);
            }
            try {
                cancellation.Cancel();
            } catch (Exception failure) {
                failures.Add(failure);
            }
            try {
                if (held is not null) {
                    var release = held;
                    held = null;
                    await release.DisposeAsync();
                }
            } catch (Exception failure) {
                failures.Add(failure);
            }
            try {
                var outcomes = await Task.WhenAll(attempts);
                if (!outcomesObserved) {
                    failures.AddRange(outcomes.OfType<Exception>().Where(failure =>
                        !(failure is OperationCanceledException && cancellation.IsCancellationRequested) &&
                        !ReferenceEquals(failure, primary)));
                }
            } catch (Exception failure) {
                failures.Add(failure);
            }
            if (failures.Count == 1) {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
            }
            if (failures.Count > 1) {
                throw new AggregateException("Competing mutation proof and owned cleanup failed.", failures);
            }
        }

        Task<Exception?> AttemptAsync(ISandboxWorkspaceExecutionRunMutationStore store, int index) => Record.ExceptionAsync(async () => {
            accepted[index] = form == RunMutationForm.CatalogAndRun
                ? await store.UpdateExecutionRunDetailAsync(original.Run.Id, (_, detail) => Prepare(detail), cancellation.Token)
                : await store.UpdateExecutionRunDetailAsync(original.Run.Id, Prepare, cancellation.Token);

            ExecutionRunDetail Prepare(ExecutionRunDetail detail) {
                Assert.Equal(original.Run.Revision, detail.Run.Revision);
                if (Interlocked.Increment(ref callbackCount) == 2) {
                    prepared.TrySetResult();
                }
                return detail with { Run = detail.Run with { ResultSummary = $"Accepted {index}", Revision = detail.Run.Revision + 1 } };
            }
        });
    }

    public enum RunMutationForm {
        RunOnly,
        CatalogAndRun
    }

    [Fact]
    public async Task Catalog_revision_changes_once_for_a_change_and_retains_for_a_noop()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-catalog-revision-change");
        var profile = environment.CreateInMemoryProfile("primary");
        var store = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var initial = await store.LoadCatalogSnapshotAsync();
        var changedNotes = $"revision-change-{Guid.NewGuid():N}";

        var changed = await store.UpdateCatalogAsync(
            catalog => WithFirstProviderNotes(catalog, changedNotes));
        var noOp = await store.UpdateCatalogAsync(
            catalog => catalog with
            {
                CatalogDataRevision = new CatalogDataRevision(long.MaxValue)
            });
        var saved = await store.LoadCatalogSnapshotAsync();

        Assert.Equal(initial.Revision.Next(), changed.CatalogDataRevision);
        Assert.Equal(changed.CatalogDataRevision, noOp.CatalogDataRevision);
        Assert.Equal(noOp.CatalogDataRevision, saved.Revision);
        Assert.Equal(saved.Revision, saved.Catalog.CatalogDataRevision);
        Assert.Equal(changedNotes, saved.Catalog.Providers[0].Notes);
    }

    [Fact]
    public async Task SaveCatalogAsync_returns_store_assigned_revision_and_ignores_caller_revision()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-catalog-revision-save");
        var profile = environment.CreateInMemoryProfile("primary");
        var store = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var initial = await store.LoadCatalogSnapshotAsync();
        var supplied = WithFirstProviderNotes(
            initial.Catalog,
            $"caller-revision-{Guid.NewGuid():N}") with
        {
            CatalogDataRevision = new CatalogDataRevision(50_000)
        };

        var saved = await store.SaveCatalogAsync(supplied);

        Assert.Equal(initial.Revision.Next(), saved.CatalogDataRevision);
        Assert.NotEqual(supplied.CatalogDataRevision, saved.CatalogDataRevision);
        Assert.Equal(saved.CatalogDataRevision, (await store.LoadCatalogSnapshotAsync()).Revision);
    }

    [Fact]
    public async Task Execution_session_and_run_writes_retain_catalog_revision()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-catalog-revision-execution");
        var profile = environment.CreateInMemoryProfile("primary");
        var store = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var initialCatalog = await store.LoadCatalogSnapshotAsync();
        var initialWorkspace = await store.LoadSnapshotAsync();
        var agent = initialCatalog.Catalog.Agents[0];
        var now = DateTimeOffset.UtcNow;

        await store.UpdateExecutionAsync(
            execution => execution with
            {
                ExecutionLog =
                [
                    .. execution.ExecutionLog,
                    new ExecutionLogEntry(
                        Guid.NewGuid(),
                        agent.Id,
                        null,
                        now,
                        ExecutionState.Completed,
                        "catalog-revision",
                        "Execution-only writes must not invalidate catalog data.")
                ]
            });
        Assert.Equal(
            initialCatalog.Revision,
            (await store.LoadCatalogSnapshotAsync()).Revision);

        await ((ISandboxWorkspaceChatSessionStore)store).CreateChatSessionAsync(
            new ChatSessionRecord(
                Id: Guid.NewGuid(),
                AgentId: agent.Id,
                Title: "Catalog revision isolation",
                CreatedAtUtc: now,
                UpdatedAtUtc: now,
                RuntimeSessionKey: string.Empty,
                SerializedSessionStateJson: null,
                Messages: [],
                PendingApprovals: []));
        Assert.Equal(
            initialCatalog.Revision,
            (await store.LoadCatalogSnapshotAsync()).Revision);

        await store.SaveExecutionRunDetailAsync(
            CreateRunDetail(
                Guid.NewGuid(),
                agent.Id,
                "Catalog revision isolation"));
        var finalCatalog = await store.LoadCatalogSnapshotAsync();
        var finalWorkspace = await store.LoadSnapshotAsync();

        Assert.Equal(initialCatalog.Revision, finalCatalog.Revision);
        Assert.True(finalWorkspace.Revision > initialWorkspace.Revision);
    }

    [Fact]
    public async Task Catalog_normalization_and_legacy_missing_revision_migrate_monotonically()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-catalog-revision-migration");
        var profile = environment.CreateInMemoryProfile("primary");
        var normalizedStore = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var normalizedInitial = await normalizedStore.LoadCatalogSnapshotAsync();
        var normalizedLayout = new FileSandboxWorkspaceStorageLayout(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        await ReplaceCatalogJsonAsync(
            normalizedLayout.CatalogPath,
            root => root[JsonName(nameof(SandboxWorkspaceCatalog.Version))] = string.Empty);

        var normalized = await normalizedStore.LoadCatalogSnapshotAsync();

        Assert.Equal(normalizedInitial.Revision.Next(), normalized.Revision);
        Assert.False(string.IsNullOrWhiteSpace(normalized.Catalog.Version));

        var legacyScope = WorkspaceScopeDescriptor.Project($"legacy-{Guid.NewGuid():N}");
        var legacyStore = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            legacyScope);
        _ = await legacyStore.LoadCatalogSnapshotAsync();
        var legacyLayout = new FileSandboxWorkspaceStorageLayout(
            profile.WorkspaceRootPath,
            legacyScope);
        await ReplaceCatalogJsonAsync(
            legacyLayout.CatalogPath,
            root => root.Remove(
                JsonName(nameof(SandboxWorkspaceCatalog.CatalogDataRevision))));

        var migrated = await legacyStore.LoadCatalogSnapshotAsync();
        var changed = await legacyStore.UpdateCatalogAsync(
            catalog => WithFirstProviderNotes(
                catalog,
                $"legacy-migrated-{Guid.NewGuid():N}"));

        Assert.Equal(CatalogDataRevision.Initial, migrated.Revision);
        Assert.Equal(migrated.Revision.Next(), changed.CatalogDataRevision);
        Assert.Equal(
            changed.CatalogDataRevision,
            (await legacyStore.LoadCatalogSnapshotAsync()).Revision);
    }

    [Fact]
    public async Task Competing_catalog_changes_publish_coherent_monotonic_snapshots() {
        await using var environment = CanDoItAllTestEnvironment.Create("agent-catalog-revision-concurrency");
        var profile = environment.CreateInMemoryProfile("primary");
        var scope = WorkspaceScopeDescriptor.Sandbox;
        var firstStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var secondStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var initial = await firstStore.LoadCatalogSnapshotAsync();
        var layout = new FileSandboxWorkspaceStorageLayout(profile.WorkspaceRootPath, scope);
        var key = FileSandboxWorkspaceWriteSet.Catalog(initial.Catalog,
            WithFirstProviderNotes(initial.Catalog, "first change")).LockPaths(layout)[0];
        var calls = new int[2];
        var accepted = new SandboxWorkspaceCatalog?[2];
        var notes = new[] { "first change", "second change" };
        var outcomes = await PreparedPublicationCompetition.RunAsync(layout, key,
            token => ChangeAsync(firstStore, 0, token), token => ChangeAsync(secondStore, 1, token));

        Assert.All(calls, count => Assert.Equal(1, count));
        var winner = Array.FindIndex(outcomes, outcome => outcome is null);
        Assert.Single(outcomes, outcome => outcome is null);
        var loser = 1 - winner;
        var conflict = Assert.IsType<SandboxWorkspacePublicationConflictException>(outcomes[loser]);
        Assert.Equal(SandboxWorkspacePublicationConflictKind.OriginalBytesChanged, conflict.Kind);
        Assert.Null(accepted[loser]);
        var committed = Assert.IsType<SandboxWorkspaceCatalog>(accepted[winner]);
        var observed = await new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope).LoadCatalogSnapshotAsync();
        Assert.Equal(initial.Revision.Next(), observed.Revision);
        Assert.Equal(committed.CatalogDataRevision, observed.Revision);
        Assert.Equal(notes[winner], observed.Catalog.Providers[0].Notes);
        Assert.DoesNotContain(observed.Catalog.Providers, provider => provider.Notes == notes[loser]);

        var laterCalls = 0;
        var later = await secondStore.UpdateCatalogAsync(catalog => {
            laterCalls++;
            Assert.Equal(observed.Revision, catalog.CatalogDataRevision);
            Assert.Equal(notes[winner], catalog.Providers[0].Notes);
            return WithFirstProviderNotes(catalog, notes[loser]);
        });
        var saved = await firstStore.LoadCatalogSnapshotAsync();
        Assert.Equal(1, laterCalls);
        Assert.All(calls, count => Assert.Equal(1, count));
        Assert.Equal(observed.Revision.Next(), later.CatalogDataRevision);
        Assert.Equal(later.CatalogDataRevision, saved.Revision);
        Assert.Equal(notes[loser], saved.Catalog.Providers[0].Notes);

        async Task ChangeAsync(FileSandboxWorkspaceStore store, int index, CancellationToken token) {
            accepted[index] = await store.UpdateCatalogAsync(catalog => {
                Interlocked.Increment(ref calls[index]);
                Assert.Equal(initial.Revision, catalog.CatalogDataRevision);
                return WithFirstProviderNotes(catalog, notes[index]);
            }, token);
        }
    }

    [Fact]
    public async Task Concurrent_starts_in_distinct_threads_commit_both_prompts_without_replaying_either_factory() {
        await using var environment = CanDoItAllTestEnvironment.Create("agent-chat-independent-starts");
        var profile = environment.CreateInMemoryProfile("primary");
        var scope = WorkspaceScopeDescriptor.Sandbox;
        var first = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var second = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var catalog = await first.LoadCatalogSnapshotAsync();
        var agent = catalog.Catalog.Agents.First(item => item.ProviderProfileId.HasValue);
        var now = DateTimeOffset.UtcNow;
        var left = await first.CreateChatSessionAsync(new(Guid.NewGuid(), agent.Id, "Plan", now, now, []));
        var right = await second.CreateChatSessionAsync(new(Guid.NewGuid(), agent.Id, "Budget", now, now, []));
        var layout = new FileSandboxWorkspaceStorageLayout(profile.WorkspaceRootPath, scope);
        var key = FileSandboxWorkspaceWriteSet.Session(left.Id, agent.Id).LockPaths(layout)[0];
        var calls = new int[2];
        var outcomes = await PreparedPublicationCompetition.RunAsync(layout, key,
            token => StartAsync(first, left, 0, token), token => StartAsync(second, right, 1, token));

        Assert.All(outcomes, Assert.Null);
        Assert.All(calls, count => Assert.Equal(1, count));
        var reopened = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        foreach (var session in new[] { left, right }) {
            var persisted = Assert.IsType<ChatSessionRecord>(await reopened.GetChatSessionAsync(session.Id));
            Assert.Equal(session.Title, Assert.Single(persisted.Messages).Content);
            var run = Assert.Single(await reopened.ListChatRunSummariesAsync(agent.Id, session.Id));
            Assert.Equal(persisted.LatestExecutionRunId, run.ExecutionRunId);
            Assert.Equal(session.Id, run.ChatSessionId);
        }

        async Task StartAsync(FileSandboxWorkspaceStore store, ChatSessionRecord session, int index, CancellationToken token) {
            var request = new ChatBackedRunStartRequest(agent.Id, agent.ProviderProfileId!.Value, catalog.Revision, session.Id);
            var result = await store.BeginChatBackedRunWithAdmissionKnowledgeAsync(request, context => {
                Interlocked.Increment(ref calls[index]);
                return CreateChatRunStartMutation(context, session.Title, ExecutionState.Preparing);
            }, token);
            Assert.IsType<ChatBackedRunStarted>(result);
        }
    }

    [Fact]
    public async Task Independent_chat_continuations_keep_both_updates_without_replaying_decisions() {
        await using var environment = CanDoItAllTestEnvironment.Create("independent-chat-continuations");
        var profile = environment.CreateInMemoryProfile("primary");
        var scope = WorkspaceScopeDescriptor.Sandbox;
        var first = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var second = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var catalog = await first.LoadCatalogSnapshotAsync();
        var agent = catalog.Catalog.Agents.First(item => item.ProviderProfileId.HasValue);
        var left = await StartAsync("Inventory");
        var right = await StartAsync("Inspection");
        var layout = new FileSandboxWorkspaceStorageLayout(profile.WorkspaceRootPath, scope);
        var key = FileSandboxWorkspaceWriteSet.Session(left.ChatSessionId!.Value, agent.Id).LockPaths(layout)[0];
        var calls = new int[2];
        var outcomes = await PreparedPublicationCompetition.RunAsync(layout, key,
            token => ContinueAsync(first, left, 0, token), token => ContinueAsync(second, right, 1, token));

        Assert.All(outcomes, Assert.Null);
        Assert.All(calls, count => Assert.Equal(1, count));
        var reopened = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        foreach (var run in new[] { left, right }) {
            var detail = Assert.IsType<ExecutionRunDetail>(await reopened.GetExecutionRunDetailAsync(run.Id));
            Assert.Equal(run.Revision + 1, detail.Run.Revision);
            Assert.Equal($"Reviewed {run.Id}", detail.Run.ResultSummary);
            Assert.Equal(run.Id, Assert.Single(await reopened.ListChatRunSummariesAsync(agent.Id, run.ChatSessionId!.Value)).ExecutionRunId);
        }

        async Task<ExecutionRunRecord> StartAsync(string title) {
            var now = DateTimeOffset.UtcNow;
            var session = await first.CreateChatSessionAsync(new(Guid.NewGuid(), agent.Id, title, now, now, []));
            var request = new ChatBackedRunStartRequest(agent.Id, agent.ProviderProfileId!.Value, catalog.Revision, session.Id);
            var result = await first.BeginChatBackedRunWithAdmissionKnowledgeAsync(request, context =>
                CreateChatRunStartMutation(context, title, ExecutionState.Preparing), CancellationToken.None);
            return Assert.IsType<ChatBackedRunStarted>(result).Detail.Run;
        }

        Task ContinueAsync(FileSandboxWorkspaceStore store, ExecutionRunRecord run, int index, CancellationToken token) =>
            store.UpdateExecutionRunDetailAsync(run.Id, (_, detail) => {
                Interlocked.Increment(ref calls[index]);
                return detail with { Run = detail.Run with { ResultSummary = $"Reviewed {run.Id}", Revision = run.Revision + 1 } };
            }, token);
    }

    [Fact]
    public async Task Atomic_chat_run_starts_preserve_every_concurrent_user_message() {
        await using var environment = CanDoItAllTestEnvironment.Create("agent-chat-run-start-concurrency");
        var profile = environment.CreateInMemoryProfile("primary");
        var scope = WorkspaceScopeDescriptor.Sandbox;
        var firstStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var secondStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var catalog = await firstStore.LoadCatalogSnapshotAsync();
        var agent = catalog.Catalog.Agents.First(item => item.ProviderProfileId.HasValue);
        var initialMessage = new ChatMessageRecord(Guid.NewGuid(), ChatMessageRole.Assistant,
            "Existing history", DateTimeOffset.UtcNow, 2);
        var session = await firstStore.CreateChatSessionAsync(new ChatSessionRecord(Guid.NewGuid(), agent.Id,
            "Atomic chat start", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, [initialMessage]));
        var request = new ChatBackedRunStartRequest(agent.Id, agent.ProviderProfileId!.Value, catalog.Revision, session.Id);
        var layout = new FileSandboxWorkspaceStorageLayout(profile.WorkspaceRootPath, scope);
        var key = FileSandboxWorkspaceWriteSet.Session(session.Id, session.AgentId).LockPaths(layout)[0];
        var calls = new int[2];
        var prepared = new ChatBackedRunStartMutation?[2];
        var accepted = new ChatBackedRunStartResult?[2];
        var prompts = new[] { "first concurrent prompt", "second concurrent prompt" };
        var outcomes = await PreparedPublicationCompetition.RunAsync(layout, key,
            token => StartAsync(firstStore, 0, token), token => StartAsync(secondStore, 1, token));

        Assert.All(calls, count => Assert.Equal(1, count));
        Assert.Single(outcomes, outcome => outcome is null);
        var winner = Array.FindIndex(outcomes, outcome => outcome is null);
        var loser = 1 - winner;
        var conflict = Assert.IsType<SandboxWorkspaceConcurrencyException>(outcomes[loser]);
        Assert.Equal(conflict.ExpectedRevision + 1, conflict.ActualRevision);
        Assert.Null(accepted[loser]);
        var committed = Assert.IsType<ChatBackedRunStarted>(accepted[winner]);
        var refused = Assert.IsType<ChatBackedRunStartMutation>(prepared[loser]);
        Assert.False(Directory.Exists(layout.RunRoot(refused.Detail.Run.Id)));
        var freshStore = new FileSandboxWorkspaceStore(profile.WorkspaceRootPath, scope);
        var observedSession = Assert.IsType<ChatSessionRecord>(await freshStore.GetChatSessionAsync(session.Id));
        Assert.Equal(new[] { initialMessage, committed.UserMessage }, observedSession.Messages);
        Assert.DoesNotContain(observedSession.Messages, message => message.Id == refused.UserMessage.Id);
        Assert.Equal(committed.Detail.Run.Id, observedSession.LatestExecutionRunId);
        var observedCatalog = await freshStore.LoadCatalogSnapshotAsync();
        Assert.Equal(catalog.Revision, observedCatalog.Revision);

        var laterCalls = 0;
        var later = Assert.IsType<ChatBackedRunStarted>(await freshStore.BeginChatBackedRunAsync(
            new(agent.Id, agent.ProviderProfileId.Value, observedCatalog.Revision, observedSession.Id), context => {
                laterCalls++;
                Assert.Equal(observedSession.Messages, context.Session!.Messages);
                return CreateChatRunStartMutation(context, prompts[loser]);
            }));
        var savedSession = Assert.IsType<ChatSessionRecord>(await firstStore.GetChatSessionAsync(session.Id));
        Assert.Equal(1, laterCalls);
        Assert.All(calls, count => Assert.Equal(1, count));
        Assert.NotEqual(refused.Detail.Run.Id, later.Detail.Run.Id);
        Assert.NotEqual(refused.UserMessage.Id, later.UserMessage.Id);
        Assert.False(Directory.Exists(layout.RunRoot(refused.Detail.Run.Id)));
        Assert.Equal(new[] { initialMessage, committed.UserMessage, later.UserMessage }, savedSession.Messages);
        Assert.Equal(prompts.Order(StringComparer.Ordinal), savedSession.Messages.Skip(1).Select(message => message.Content).Order(StringComparer.Ordinal));
        Assert.Equal(catalog.Revision, (await firstStore.LoadCatalogSnapshotAsync()).Revision);

        async Task StartAsync(FileSandboxWorkspaceStore store, int index, CancellationToken token) {
            accepted[index] = await store.BeginChatBackedRunAsync(request, context => {
                Interlocked.Increment(ref calls[index]);
                Assert.Equal(new[] { initialMessage }, context.Session!.Messages);
                var mutation = CreateChatRunStartMutation(context, prompts[index]);
                prepared[index] = mutation;
                return mutation;
            }, token);
        }
    }

    [Fact]
    public async Task Atomic_chat_run_start_rejects_stale_catalog_revision_without_persisting()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-chat-run-start-stale-catalog");
        var profile = environment.CreateInMemoryProfile("primary");
        var store = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var initialCatalog = await store.LoadCatalogSnapshotAsync();
        var agent = initialCatalog.Catalog.Agents.First(item => item.ProviderProfileId.HasValue);
        var initialMessage = new ChatMessageRecord(
            Guid.NewGuid(),
            ChatMessageRole.Assistant,
            "Existing history",
            DateTimeOffset.UtcNow,
            2);
        var session = await ((ISandboxWorkspaceChatSessionStore)store)
            .CreateChatSessionAsync(
                new ChatSessionRecord(
                    Guid.NewGuid(),
                    agent.Id,
                    "Stale catalog",
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    [initialMessage]));
        var changedCatalog = await store.UpdateCatalogAsync(
            catalog => WithFirstProviderNotes(
                catalog,
                $"stale-catalog-{Guid.NewGuid():N}"));
        var factoryInvoked = false;

        var exception = await Assert.ThrowsAsync<SandboxWorkspaceCatalogConcurrencyException>(
            () => ((ISandboxWorkspaceChatRunStartStore)store).BeginChatBackedRunAsync(
                new ChatBackedRunStartRequest(
                    agent.Id,
                    agent.ProviderProfileId!.Value,
                    initialCatalog.Revision,
                    session.Id),
                context =>
                {
                    factoryInvoked = true;
                    return CreateChatRunStartMutation(context, "must not persist");
                }));
        var savedSession = await ((ISandboxWorkspaceChatQueryStore)store)
            .GetChatSessionAsync(session.Id);

        Assert.Equal(initialCatalog.Revision, exception.ExpectedRevision);
        Assert.Equal(changedCatalog.CatalogDataRevision, exception.ActualRevision);
        Assert.False(factoryInvoked);
        Assert.NotNull(savedSession);
        Assert.Equal([initialMessage], savedSession.Messages);
    }

    [Fact]
    public async Task Atomic_chat_run_start_returns_blocked_without_invoking_the_factory()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-chat-run-start-blocked");
        var profile = environment.CreateInMemoryProfile("primary");
        var store = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var catalog = await store.LoadCatalogSnapshotAsync();
        var agent = catalog.Catalog.Agents.First(item => item.ProviderProfileId.HasValue);
        var initialMessage = new ChatMessageRecord(
            Guid.NewGuid(),
            ChatMessageRole.Assistant,
            "Existing history",
            DateTimeOffset.UtcNow,
            2);
        var session = await ((ISandboxWorkspaceChatSessionStore)store)
            .CreateChatSessionAsync(
                new ChatSessionRecord(
                    Guid.NewGuid(),
                    agent.Id,
                    "Blocked start",
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    [initialMessage]));
        var request = new ChatBackedRunStartRequest(
            agent.Id,
            agent.ProviderProfileId!.Value,
            catalog.Revision,
            session.Id);
        var started = Assert.IsType<ChatBackedRunStarted>(
            await ((ISandboxWorkspaceChatRunStartStore)store).BeginChatBackedRunAsync(
                request,
                context => CreateChatRunStartMutation(
                    context,
                    "active prompt",
                    ExecutionState.Preparing)));
        var factoryInvoked = false;

        var result = await ((ISandboxWorkspaceChatRunStartStore)store)
            .BeginChatBackedRunAsync(
                request,
                context =>
                {
                    factoryInvoked = true;
                    return CreateChatRunStartMutation(context, "must be blocked");
                });
        var blocked = Assert.IsType<ChatBackedRunBlocked>(result);
        var savedSession = await ((ISandboxWorkspaceChatQueryStore)store)
            .GetChatSessionAsync(session.Id);

        Assert.False(factoryInvoked);
        Assert.Equal(started.Detail.Run.Id, blocked.BlockingRun.Id);
        Assert.NotNull(savedSession);
        Assert.Equal(
            [initialMessage, started.UserMessage],
            savedSession.Messages);
    }

    [Fact]
    public async Task Atomic_chat_run_start_rejects_a_mutation_that_drops_session_history()
    {
        await using var environment = CanDoItAllTestEnvironment.Create(
            "agent-chat-run-start-history");
        var profile = environment.CreateInMemoryProfile("primary");
        var store = new FileSandboxWorkspaceStore(
            profile.WorkspaceRootPath,
            WorkspaceScopeDescriptor.Sandbox);
        var catalog = await store.LoadCatalogSnapshotAsync();
        var agent = catalog.Catalog.Agents.First(item => item.ProviderProfileId.HasValue);
        var initialMessage = new ChatMessageRecord(
            Guid.NewGuid(),
            ChatMessageRole.Assistant,
            "History must survive",
            DateTimeOffset.UtcNow,
            3);
        var session = await ((ISandboxWorkspaceChatSessionStore)store)
            .CreateChatSessionAsync(
                new ChatSessionRecord(
                    Guid.NewGuid(),
                    agent.Id,
                    "History validation",
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    [initialMessage]));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => ((ISandboxWorkspaceChatRunStartStore)store).BeginChatBackedRunAsync(
                new ChatBackedRunStartRequest(
                    agent.Id,
                    agent.ProviderProfileId!.Value,
                    catalog.Revision,
                    session.Id),
                context =>
                {
                    var mutation = CreateChatRunStartMutation(context, "invalid overwrite");
                    return mutation with
                    {
                        Detail = mutation.Detail with
                        {
                            ChatSession = mutation.Detail.ChatSession! with
                            {
                                Messages = [mutation.UserMessage]
                            }
                        }
                    };
                }));
        var savedSession = await ((ISandboxWorkspaceChatQueryStore)store)
            .GetChatSessionAsync(session.Id);

        Assert.NotNull(savedSession);
        Assert.Equal([initialMessage], savedSession.Messages);
    }

    private static FileStream OpenExclusiveWorkspaceLock(string lockPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        return new FileStream(
            lockPath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None,
            bufferSize: 1,
            options: FileOptions.Asynchronous);
    }

    private static string BuildWorkspaceLockPath(string workspaceRoot, WorkspaceScopeDescriptor scope)
    {
        return Path.Combine(
            workspaceRoot,
            scope.DataRootRelativePath.Replace('/', Path.DirectorySeparatorChar),
            "workspace.lock");
    }

    private static ExecutionRunDetail CreateRunDetail(Guid executionRunId, Guid agentId, string title)
    {
        var createdAtUtc = DateTimeOffset.UtcNow;
        return new ExecutionRunDetail(
            new ExecutionRunRecord(
                executionRunId,
                agentId,
                null,
                title,
                "manual",
                "run-slice-regression",
                Guid.NewGuid().ToString("N"),
                string.Empty,
                "integration-test",
                "integration-test",
                "{}",
                "Verify run-detail saves do not load unrelated run slices.",
                "Completed",
                "OpenAI default",
                "gpt-4.1",
                ExecutionState.Completed,
                RunOutcome.Succeeded,
                createdAtUtc,
                createdAtUtc,
                createdAtUtc,
                createdAtUtc,
                string.Empty,
                null,
                []),
            null,
            [
                new ExecutionLogEntry(
                    Guid.NewGuid(),
                    agentId,
                    null,
                    createdAtUtc,
                    ExecutionState.Completed,
                    "validation",
                    "Run detail should save without inspecting unrelated runs.")
                {
                    ExecutionRunId = executionRunId
                }
            ],
            []);
    }

    private static ChatBackedRunStartMutation CreateChatRunStartMutation(
        ChatBackedRunStartContext context,
        string prompt,
        ExecutionState state = ExecutionState.Completed)
    {
        var now = DateTimeOffset.UtcNow;
        var userMessage = new ChatMessageRecord(
            Guid.NewGuid(),
            ChatMessageRole.User,
            prompt,
            now,
            4);
        var session = context.Session
            ?? new ChatSessionRecord(
                Guid.NewGuid(),
                context.Agent.Id,
                prompt,
                now,
                now,
                []);
        var runId = Guid.NewGuid();
        var updatedSession = session with
        {
            UpdatedAtUtc = now,
            LatestExecutionRunId = runId,
            Messages = [.. session.Messages, userMessage]
        };
        var run = new ExecutionRunRecord(
            runId,
            context.Agent.Id,
            updatedSession.Id,
            updatedSession.Title,
            "integration-test",
            updatedSession.Id.ToString("N"),
            Guid.NewGuid().ToString("N"),
            string.Empty,
            "integration-test",
            "integration-test",
            "{}",
            prompt,
            "Completed atomically.",
            "Integration test",
            "gpt-5.4-mini",
            state,
            state == ExecutionState.Completed ? RunOutcome.Succeeded : null,
            now,
            now,
            now,
            state == ExecutionState.Completed ? now : null,
            string.Empty,
            null,
            [])
        {
            ProviderProfileId = context.Agent.ProviderProfileId
        };

        return new ChatBackedRunStartMutation(
            new ExecutionRunDetail(
                run,
                updatedSession,
                [],
                []),
            userMessage);
    }

    private static SandboxWorkspaceCatalog WithFirstProviderNotes(
        SandboxWorkspaceCatalog catalog,
        string notes)
    {
        Assert.NotEmpty(catalog.Providers);
        return catalog with
        {
            Providers =
            [
                catalog.Providers[0] with
                {
                    Notes = notes
                },
                .. catalog.Providers.Skip(1)
            ]
        };
    }

    private static async Task ReplaceCatalogJsonAsync(
        string catalogPath,
        Action<JsonObject> update)
    {
        var root = JsonNode.Parse(await File.ReadAllTextAsync(catalogPath))
            ?.AsObject()
            ?? throw new InvalidDataException(
                $"Catalog JSON '{catalogPath}' did not contain an object.");
        update(root);
        await File.WriteAllTextAsync(
            catalogPath,
            root.ToJsonString(new JsonSerializerOptions
            {
                WriteIndented = true
            }));
    }

    private static string JsonName(string propertyName)
        => JsonNamingPolicy.CamelCase.ConvertName(propertyName);
}

internal static class PreparedPublicationCompetition {
    internal static async Task<Exception?[]> RunAsync(FileSandboxWorkspaceStorageLayout layout, string key,
        Func<CancellationToken, Task> first, Func<CancellationToken, Task> second) {
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var trace = new Activity("prepared-publication-competition").SetIdFormat(ActivityIdFormat.W3C).Start();
        var prepared = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waitCount = 0;
        using var listener = new ActivityListener {
            ShouldListenTo = source => source.Name == AgentFrameworkTelemetry.SourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = activity => {
                if (activity.TraceId == trace.TraceId && activity.OperationName == "workspace.publication.keys.wait" &&
                        Interlocked.Increment(ref waitCount) == 2) {
                    prepared.TrySetResult();
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        var writer = new DurableFileWriter(new PhysicalFileSystemPathPolicyFactory());
        IAsyncDisposable? held = await writer.AcquireCoordinationAsync(layout.RootPath, key,
            TimeSpan.FromSeconds(5), false, cancellation.Token);
        Task<Exception?>[] attempts = [];
        Exception? primary = null;
        var observed = false;
        try {
            attempts = [Record.ExceptionAsync(() => first(cancellation.Token)), Record.ExceptionAsync(() => second(cancellation.Token))];
            await prepared.Task.WaitAsync(cancellation.Token);
            Assert.All(attempts, task => Assert.False(task.IsCompleted));
            var release = held;
            held = null;
            await release.DisposeAsync();
            var outcomes = await Task.WhenAll(attempts).WaitAsync(cancellation.Token);
            observed = true;
            await using var reacquired = await writer.AcquireCoordinationAsync(layout.RootPath, key,
                TimeSpan.FromSeconds(5), false, cancellation.Token);
            return outcomes;
        } catch (Exception failure) {
            primary = failure;
            throw;
        } finally {
            var failures = new List<Exception>();
            try {
                cancellation.Cancel();
            } catch (Exception failure) {
                failures.Add(failure);
            }
            if (held is not null) {
                var release = held;
                held = null;
                try {
                    await release.DisposeAsync();
                } catch (Exception failure) {
                    failures.Add(failure);
                }
            }
            try {
                var outcomes = await Task.WhenAll(attempts);
                if (!observed) {
                    failures.AddRange(outcomes.OfType<Exception>().Where(failure =>
                        !(failure is OperationCanceledException && cancellation.IsCancellationRequested) &&
                        !ReferenceEquals(failure, primary)));
                }
            } catch (Exception failure) {
                failures.Add(failure);
            }
            if (failures.Count > 0) {
                if (primary is not null) {
                    failures.Insert(0, primary);
                }
                throw new AggregateException("Prepared publication competition cleanup failed.", failures);
            }
        }
    }
}
