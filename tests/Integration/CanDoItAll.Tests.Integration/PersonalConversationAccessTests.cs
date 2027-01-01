using System.Net;
using System.Security.Claims;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web;
using CanDoItAll.Web.Api;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Composition;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class PersonalConversationAccessTests {
    [Fact]
    [Trait("Category", "HostPlatform")]
    public async Task Local_conversation_reopens_with_the_same_agent_and_only_authorized_project_writeback() {
        var circuit = new Circuit();
        var scanner = new TaskScanner();
        await using var host = await AgentUiAdapterTestHost.CreateAsync(services => {
            services.AddCanDoItAllLlmChatsUi();
            services.AddScoped<IInteractiveAccessPrincipalProvider>(_ => circuit.Auth);
            services.AddScoped<AuthenticationStateProvider>(_ => circuit.Auth);
            services.AddPrivateConversations();
            services.AddPersonalConversationServices();
            services.AddSingleton<ISharedTransferScanner>(scanner);
            services.AddScoped<IConversationAgentDirectory, ConversationAgentDirectory>();
        });
        await using var scope = host.App.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Assert.Null(services.GetService<ISharedProjectSession>());
        var workspace = services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        const string model = "local-test-model";
        var provider = await workspace.SaveProviderAsync(new ProviderProfileEditorModel {
            Name = "Conversation test provider", Kind = ProviderKind.Ollama, BaseUrl = "http://127.0.0.1:11434",
            Transport = ProviderTransportKind.ChatCompletions, DefaultModel = model, SuggestedModels = [model], IsEnabled = true
        });
        var avatar = AgentAvatarImageCatalog.BundledAvatarUrls[0];
        var agent = await workspace.SaveAgentAsync(new AgentEditorModel {
            Name = "Local reviewer", Instructions = "Review", Status = AgentLifecycleStatus.Active,
            ProviderProfileId = provider, Model = model, AvatarImageUrl = avatar
        });
        var available = await services.GetRequiredService<IConversationAgentRuntime>().AvailableAsync(default);
        Assert.Equal(avatar, Assert.Single(available, item => item.Id == agent).AvatarUrl);
        var voice = services.GetRequiredService<IPrivateConversationVoicePolicy>();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => voice.SelectAsync(agent, default));
        var conversations = services.GetRequiredService<IPrivateConversations>();
        var id = await conversations.StartAsync(new(Guid.NewGuid(), ConversationKind.Group, "Review", [], [agent]));
        var message = await conversations.SendAsync(new(id, Guid.NewGuid(), "Author's context"));
        var chat = Assert.IsType<ConversationDetail>(await conversations.OpenAsync(id));
        Assert.Equal(agent, Assert.Single(chat.Agents).Id);
        var source = ConversationReviewSource.Capture(chat, message, message);
        var project = await services.GetRequiredService<ProjectsService>().SaveAsync(new ProjectEditorModel { Name = "Operator project" });
        Assert.True(project.IsSuccess);
        var links = services.GetRequiredService<IConversationLinks>();
        var destination = Assert.Single(await links.SearchAsync("Operator project"));
        Assert.Equal(project.Value, destination.Reference.Id);
        Assert.Contains("projectId=", destination.Route, StringComparison.Ordinal);
        Assert.Null(await links.ResolveAsync(destination.Reference with { LifetimeId = Guid.NewGuid() }));
        var reviews = services.GetRequiredService<ConversationSummaryService>();
        var operation = Guid.NewGuid();
        var block = await reviews.PublishAsync(operation, source, destination.Reference, null, "Decision", "Approved.", default);
        Assert.Equal(block, await reviews.PublishAsync(operation, source, destination.Reference, null, "Decision", "Approved.", default));
        Assert.Equal(block, Assert.Single(await links.SearchAsync("Operator project / Decision")));
        var tasks = services.GetRequiredService<IConversationTaskActions>();
        var request = new ConversationTaskRequest(Guid.NewGuid(), id, chat.Summary.MembershipId, project.Value,
            destination.Reference.LifetimeId!.Value, "Verify delivery", DateTimeOffset.UtcNow, TimeSpan.FromHours(1));
        var details = await ReviewTaskFilesAsync(services, request, chat.Summary.MembershipKey);
        scanner.BlockChecklist = true;
        var pending = await Assert.ThrowsAsync<ConversationRejectedException>(() => tasks.CreateAsync(request, details: details));
        Assert.Contains("Task saved", pending.Message);
        Assert.DoesNotContain((await conversations.OpenAsync(id))!.Messages, row => row.Reference?.Kind == ConversationTargetKind.Task);
        scanner.BlockChecklist = false;
        var receipt = await tasks.CreateAsync(request, details: details);
        Assert.True(receipt.Linked);
        Assert.Equal(receipt, await tasks.CreateAsync(request, details: details));
        var reports = await links.SearchAsync("Operator project / Gate report.csv");
        Assert.Equal(2, reports.Count(item => item.Reference.Kind == ConversationTargetKind.File));
        Assert.Single(await links.SearchAsync("Operator project / Checklist.txt"));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => tasks.CreateAsync(request,
            details: details with { Notes = "Changed after approval" }));
        await using var next = host.App.Services.CreateAsyncScope();
        var reopened = next.ServiceProvider.GetRequiredService<IPrivateConversations>();
        var saved = Assert.IsType<ConversationDetail>(await reopened.OpenAsync(id));
        Assert.Equal(agent, Assert.Single(saved.Agents).Id);
        Assert.Single(saved.Messages, item => item.Reference?.Id == receipt.TaskId);
        var storage = Assert.IsAssignableFrom<ISandboxWorkspaceChatSessionStore>(services.GetRequiredService<ISandboxWorkspaceStore>());
        var now = DateTimeOffset.UtcNow;
        var original = await storage.CreateChatSessionAsync(new(Guid.NewGuid(), agent, "Plan handover", now, now, [
            new(Guid.NewGuid(), ChatMessageRole.Assistant, new string('a', ConversationLimits.Body - 1) + "🚚", now, 4000),
            new(Guid.NewGuid(), ChatMessageRole.User, "Which step?", now, 3),
            new(Guid.NewGuid(), ChatMessageRole.Assistant, "Final inspection", now, 3)
        ]));
        var history = services.GetRequiredService<PersonalFloatingChatHistory>();
        var row = Assert.Single((await history.SearchAsync(original.Title, null, default)).Threads);
        Assert.Equal(original.Id, row.Id);
        var byAgent = await history.SearchAsync("LOCAL reviewer", null, default);
        Assert.Equal(row, Assert.Single(byAgent.Threads));
        Assert.False(byAgent.HasOlder);
        Assert.Empty((await history.SearchAsync("reviewer", row, default)).Threads);
        var visible = (await history.ReadAsync(row, null, default)).Messages;
        Assert.True(visible[0].Clipped);
        Assert.Equal(ConversationLimits.Body - 1, visible[0].Text.Length);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => history.ReadAnswerAsync(row, visible[0], default));
        var answer = visible.Last();
        Assert.Equal("Final inspection", await history.ReadAnswerAsync(row, answer, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => history.ReadAsync(row with { AgentId = Guid.NewGuid() }, null, default));
        await Assert.ThrowsAsync<ConversationRejectedException>(() => history.ReadAnswerAsync(row, answer with { Text = "Altered" }, default));
        circuit.Authenticate(new(new ClaimsIdentity([], "Bearer")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => history.ReadAnswerAsync(row, answer, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => history.SearchAsync("", null, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => history.ResumeAsync(row, default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => reopened.OpenAsync(id));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => tasks.CreateAsync(request));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => links.SearchAsync("Operator project"));
    }

    private static async Task<ConversationTaskDetails> ReviewTaskFilesAsync(IServiceProvider services,
        ConversationTaskRequest request, ConversationMembershipKey member) {
        var conversations = services.GetRequiredService<PrivateConversationService>();
        var files = services.GetRequiredService<ConversationProjectFiles>();
        var reference = await files.AttachAsync(member, request.ProjectId, request.LifetimeId,
            "Gate report.csv", "Dock,Count\nN7,383"u8.ToArray(), default);
        var report = await conversations.SendAsync(new(member.ConversationId, Guid.NewGuid(), "Check this count.", reference, member.MembershipId));
        var checklist = await conversations.SendFileAsync(member, Guid.NewGuid(), new("Checklist.txt", "N7: 481"u8.ToArray()), default);
        var selected = await files.ReviewAsync(member, report, default);
        var direct = await files.ReviewAsync(member, checklist, default);
        Assert.Contains("383", selected.Text);
        Assert.Contains("481", direct.Text);
        await Assert.ThrowsAsync<ConversationRejectedException>(() => files.ForAgentAsync(member,
            [selected.Asset with { Revision = "Changed" }], default));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => files.ForAgentAsync(member with { MembershipId = Guid.NewGuid() },
            [direct.Asset], default));
        return new("Reconcile the gate records.", null, null) { Assets = [selected.Asset, direct.Asset] };
    }

    private sealed class TaskScanner : ISharedTransferScanner {
        public bool BlockChecklist { get; set; }

        public Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> archive, CancellationToken token) =>
            Task.FromResult(BlockChecklist && archive.Span.SequenceEqual("N7: 481"u8)
                ? TransferScanVerdict.Unavailable : TransferScanVerdict.Clean);
    }

    [Fact]
    public async Task Trusted_personal_circuits_share_one_durable_operator_without_workspace_accounts() {
        var accounts = new Circuit().Accounts;
        var operatorAccount = await accounts.RequireCurrentAsync();
        Assert.True(accounts.IsPersonal);
        Assert.NotEqual(Guid.Empty, operatorAccount.UserId);
        Assert.NotEqual(Guid.AllBitsSet, operatorAccount.UserId);
        Assert.Equal(operatorAccount, await new Circuit().Accounts.RequireCurrentAsync());
        Assert.Equal(operatorAccount, await accounts.FindAsync(operatorAccount.UserId));
        Assert.Null(await accounts.FindAsync(Guid.NewGuid()));
        Assert.Empty(await accounts.SearchAsync(""));
        Assert.IsType<SharedProjectActor.Administrator>(await ((ISharedProjectSession)accounts).RequireCurrentAsync(default));
        await ConversationTaskService.RequireAuthorAsync(accounts, operatorAccount.UserId, default);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            ConversationTaskService.RequireAuthorAsync(accounts, Guid.NewGuid(), default).AsTask());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            ConversationTaskService.RequireAuthorAsync(new SharedAdministrator(), operatorAccount.UserId, default).AsTask());
        Assert.Equal(ProjectWorkspaceFeatures.None, await accounts.GetAccountFeaturesAsync(Guid.NewGuid(), default));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Forwarded_or_direct_untrusted_addresses_cannot_assume_local_identity(bool direct, bool original) {
        var circuit = new Circuit(direct, original);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => circuit.Accounts.RequireCurrentAsync());
    }

    [Fact]
    public async Task Shared_hosts_http_api_and_authenticated_principals_never_receive_the_local_identity() {
        var shared = new Circuit(host: new() {
            Mode = WorkspaceHostingMode.Shared, InstanceId = Guid.NewGuid(), ProfileId = Guid.NewGuid()
        });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => shared.Accounts.RequireCurrentAsync());
        var circuit = new Circuit();
        circuit.Context.Request.Path = "/api/conversations";
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => circuit.Accounts.SearchAsync(""));
        circuit.Context.Request.Path = "/conversations";
        circuit.Context.SetEndpoint(new Endpoint(null,
            new EndpointMetadataCollection(new ApiPermissionMetadata(ApiAccessScopeNames.ReadAgents)), "Protected"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => circuit.Accounts.RequireCurrentAsync());
        circuit.Context.SetEndpoint(null);
        var actor = await circuit.Accounts.RequireCurrentAsync();
        circuit.Authenticate(new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "test")], "Bearer")));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => circuit.Accounts.FindAsync(actor.UserId));
    }

    [Fact]
    public async Task Project_access_rechecks_the_pinned_profile_and_runtime_generation() {
        var circuit = new Circuit();
        var session = (ISharedProjectSession)circuit.Accounts;
        var actor = await circuit.Accounts.RequireCurrentAsync();
        var activation = circuit.Database.GetSnapshot();
        circuit.Database.Observed = activation with { ActiveFingerprint = "different" };
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => circuit.Accounts.RequireCurrentAsync());
        circuit.Database.Observed = activation;
        circuit.Database.Generation++;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.IsActiveAccountAsync(actor.UserId, default));
        circuit.Database.Generation--;
        circuit.Database.Profile.Profile.Id = Guid.NewGuid();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => session.RequireCurrentAsync(default));
    }

    [Fact]
    public void Personal_registrations_do_not_opt_the_dashboard_or_api_into_shared_authority() {
        var services = new ServiceCollection().AddPersonalConversationServices();
        Assert.Contains(services, registration => registration.ServiceType == typeof(IConversationAccounts));
        Assert.DoesNotContain(services, registration => registration.ServiceType == typeof(ISharedProjectSession) ||
            registration.ServiceType == typeof(SharedProjectPortfolio) || registration.ServiceType == typeof(SharedProjectWebSession));
    }

    [Fact]
    public void Available_agents_require_a_live_chat_model_and_do_not_require_public_api_exposure() {
        const string model = "local-test-model";
        var provider = new ProviderProfile(Guid.NewGuid(), "Local", ProviderKind.Ollama, "http://127.0.0.1:11434",
            "", model, ProviderTransportKind.ChatCompletions, true, false, false, false, false, "{}", "", "", null, [model]);
        var agent = new AgentDefinition(Guid.NewGuid(), "Reviewer", "", "", "Review", AgentLifecycleStatus.Active,
            provider.Id, model, AgentWorkloadKind.General, AgentChatHistoryMode.ProviderDefault, 0, false, false, "{}",
            false, "", AgentPermissionsPolicy.Default, [], [], DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch) { ApiAvailable = false };
        Assert.True(PersonalConversationAgents.CanAsk(agent, provider));
        Assert.False(PersonalConversationAgents.CanAsk(agent with { IsTemplate = true }, provider));
        Assert.False(PersonalConversationAgents.CanAsk(agent with { Status = AgentLifecycleStatus.Draft }, provider));
        Assert.False(PersonalConversationAgents.CanAsk(agent with { Model = "" }, provider));
        Assert.False(PersonalConversationAgents.CanAsk(agent, provider with { IsEnabled = false }));
        Assert.False(PersonalConversationAgents.CanAsk(agent, provider with { Id = Guid.NewGuid() }));
        Assert.False(PersonalConversationAgents.CanAsk(agent, provider with { Purpose = ProviderProfilePurpose.Voice }));
    }

    [Fact]
    public void Excerpts_include_only_visible_question_and_answer_pairs_in_bounded_reverse_order() {
        static ChatMessageRecord Message(ChatMessageRole role, string text) => new(Guid.NewGuid(), role, text, DateTimeOffset.UnixEpoch, 1);
        var messages = new List<ChatMessageRecord> {
            Message(ChatMessageRole.System, "internal"), Message(ChatMessageRole.Assistant, "no question")
        };
        for (var i = 0; i < 55; i++) {
            messages.Add(Message(ChatMessageRole.User, $"Q{i}"));
            messages.Add(Message(ChatMessageRole.Assistant, $"A{i}"));
        }
        var chat = new ChatSessionRecord { Id = Guid.NewGuid(), AgentId = Guid.NewGuid(), Messages = messages };
        var newest = PersonalConversationAgents.Excerpts(chat, null);
        Assert.Equal(CollaborationListWindow.Size, newest.Count);
        Assert.Equal("A54", newest[0].Answer);
        Assert.Equal("Q5", newest[^1].Question);
        var older = PersonalConversationAgents.Excerpts(chat, newest[^1].Index);
        Assert.Equal(5, older.Count);
        Assert.Equal("Q0", older[^1].Question);
        Assert.DoesNotContain(older, excerpt => excerpt.AgentId != chat.AgentId || excerpt.SessionId != chat.Id);
    }

    private sealed class SharedAdministrator : ISharedProjectSession {
        public Task<SharedProjectActor> RequireCurrentAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SharedProjectActor>(new SharedProjectActor.Administrator());

        public Task<ProjectWorkspaceFeatures> GetAccountFeaturesAsync(Guid accountId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsActiveAccountAsync(Guid accountId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Runtime : ICanonicalRuntimeDatabase, IDatabaseRuntimeState {
        public ResolvedDatabaseProfile Profile { get; } = new(new(), DatabaseProfileResolutionSource.ExplicitOverride, "");
        public long Generation { get; set; }
        public DatabaseRuntimeSnapshot? Observed { get; set; }
        public DatabaseRuntimeSnapshot GetSnapshot() => Observed ?? new(Profile.Profile.Id, Profile.Profile.Runtime.Fingerprint, Generation);
        public void MarkCurrentProfile(ResolvedDatabaseProfile profile) => throw new NotSupportedException();
    }

    private sealed class Circuit : IHttpContextAccessor {
        public LocalOperatorAuthenticationStateProvider Auth { get; }
        public Runtime Database { get; } = new();
        public DefaultHttpContext Context { get; } = new();
        public PersonalConversationAccounts Accounts { get; }
        public HttpContext? HttpContext { get; set; }

        public Circuit(bool direct = true, bool original = true, WorkspaceHostingOptions? host = null) {
            HttpContext = Context;
            var external = IPAddress.Parse("192.0.2.10");
            Context.Connection.RemoteIpAddress = direct ? IPAddress.Loopback : external;
            Context.Items[DevelopmentEndpointAccess.OriginalRemoteIpItemKey] = original ? IPAddress.Loopback : external;
            Auth = new(this, Options.Create(new ApiAccessOptions()), Options.Create(new LocalOperatorUiOptions()));
            Authenticate(new());
            Accounts = new(Auth, this, Options.Create(host ?? new()), Database, Database);
        }

        public void Authenticate(ClaimsPrincipal principal) =>
            Auth.SetAuthenticationState(Task.FromResult(new AuthenticationState(principal)));
    }
}
