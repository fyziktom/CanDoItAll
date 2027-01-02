using CanDoItAll.AppComponents;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Collaboration.Pages;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.CrmHr.Pages;
using CanDoItAll.Modules.Processes.Pages;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.Web.Collaboration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class PrivateConversationWorkLinkTests {
    [Fact]
    public void Sign_in_preserves_a_private_search_with_or_without_the_selected_message() {
        var filter = new string('A', 64);
        var search = $"tagFilter={filter}&tagMatch=any&tagTab=chats&messagePage=3&chatPage=4";
        var anchor = $"conversationId={Guid.NewGuid():D}&messageId={Guid.NewGuid():D}";
        foreach (var query in new[] { $"?{search}", $"?{anchor}&{search}", $"?{anchor}" }) {
            var target = SharedThreadRoute.FromRequest(Request(PrivateConversationsPage.RoutePath, query));
            Assert.NotNull(target);
            foreach (var path in new[] { SharedWebAuthentication.LoginPath, SharedWebAuthentication.ExternalLoginPath }) {
                var signIn = SharedThreadRoute.SignIn(path, target);
                Assert.StartsWith(path + "?", signIn, StringComparison.Ordinal);
                var destination = SharedThreadRoute.AfterSignIn(Request(path, signIn[path.Length..]));
                Assert.Equal(PrivateConversationsPage.RoutePath + signIn[path.Length..], destination);
                var restored = QueryHelpers.ParseQuery(signIn[path.Length..]);
                var expected = QueryHelpers.ParseQuery(query);
                Assert.Equal(expected.Count, restored.Count);
                foreach (var (key, value) in expected) {
                    Assert.Equal(value.ToString(), restored[key].ToString());
                }
            }
        }
    }

    [Fact]
    public void An_expired_circuit_returns_to_its_local_search_or_grant_without_forwarding_untrusted_parameters() {
        var anchor = $"conversationId={Guid.NewGuid():D}&messageId={Guid.NewGuid():D}";
        var search = $"tagFilter={new string('x', 64)}&tagMatch=all&tagTab=messages&messagePage=4";
        var grant = Guid.NewGuid();
        var login = SharedWebAuthentication.LoginPath;
        var route = PrivateConversationsPage.RoutePath.TrimStart('/');
        Assert.Equal($"{login}?{anchor}&{search}", SharedThreadRoute.SignInAgain($"{route}?{anchor}&{search}#row"));
        Assert.Equal($"{login}?{search}", SharedThreadRoute.SignInAgain($"{route}?{search}"));
        Assert.Equal($"{login}?threadShare={grant:D}", SharedThreadRoute.SignInAgain(SharedThreadRoute.Path(grant).TrimStart('/')));
        Assert.Equal(login, SharedThreadRoute.SignInAgain($"{route}?{anchor}&{search}&returnUrl=https://other.invalid"));
        Assert.Equal(login, SharedThreadRoute.SignInAgain($"https://other.invalid/{route}?{anchor}&{search}"));
        Assert.Equal(login, SharedThreadRoute.SignInAgain($"//other.invalid/{route}?{anchor}"));
        Assert.Equal(login, SharedThreadRoute.SignInAgain($"projects?{search}"));
    }

    [Fact]
    public void Sign_in_rejects_unknown_destinations_and_keeps_search_separate_from_read_only_grants() {
        var filter = new string('A', 64);
        var search = $"tagFilter={filter}&tagMatch=any&tagTab=messages&messagePage=2&chatPage=3";
        var grant = Guid.NewGuid();
        var shared = SharedThreadRoute.Path(grant);
        var login = SharedWebAuthentication.LoginPath;
        var grantQuery = $"?threadShare={grant:D}";
        Assert.Equal(login + grantQuery, SharedThreadRoute.SignIn(login, SharedThreadRoute.FromRequest(Request(shared))));
        Assert.Equal(shared, SharedThreadRoute.AfterSignIn(Request(login, grantQuery)));
        Assert.Null(SharedThreadRoute.FromRequest(Request(shared, $"?{search}")));
        Assert.Null(SharedThreadRoute.FromRequest(Request("//other.invalid/conversations", $"?{search}")));
        Assert.Throws<ArgumentOutOfRangeException>(() => SharedThreadRoute.SignIn("//other.invalid", null));
        foreach (var query in new[] {
            $"{grantQuery}&{search}", $"?{search}&returnUrl=//other.invalid", $"?{search}&TAGFILTER={filter}",
            $"?{search}&messageId={Guid.NewGuid():D}", $"?{search}&conversationId=bad",
            $"?conversationId={Guid.NewGuid():D}&chatPage=2", "?tagFilter=//other.invalid",
            $"?tagFilter={filter}%26returnUrl%3D%2F%2Fother.invalid&tagMatch=any&tagTab=messages",
            $"?tagFilter={filter}&tagMatch=any&tagTab=chats&messagePage=100001"
        }) {
            Assert.Null(SharedThreadRoute.FromRequest(Request(PrivateConversationsPage.RoutePath, query)));
            Assert.Equal(SharedWorkspaceNavigation.HomePath, SharedThreadRoute.AfterSignIn(Request(login, query)));
        }
    }

    private static HttpRequest Request(string path, string query = "") {
        var request = new DefaultHttpContext().Request;
        request.Path = path;
        request.QueryString = new(query);
        return request;
    }

    [Fact]
    public void Work_sources_use_explicit_typed_search_and_opaque_owner_routes() {
        Assert.Null(SharedWorkLinks.Parse("Release / workflow: draft"));
        Assert.Null(SharedWorkLinks.Parse("https://example.invalid"));
        Assert.Equal(new WorkSearch(ConversationTargetKind.Contact, "Ada"), SharedWorkLinks.Parse("Contact: Ada"));
        Assert.Equal(ConversationTargetKind.WorkflowDefinition, SharedWorkLinks.Parse("workflow:")!.Kind);
        Assert.Equal(ConversationTargetKind.ProcessDefinition, SharedWorkLinks.Parse("process:")!.Kind);
        Assert.Equal(ConversationTargetKind.WorkflowExecution, SharedWorkLinks.Parse("workflow-run: name")!.Kind);
        Assert.Equal(ConversationTargetKind.ProcessExecution, SharedWorkLinks.Parse("process-run: name")!.Kind);
        var contact = new PartyRecordQueryItem(Guid.NewGuid(), "Ada", PartyType.Person, PartyLifecycleStatus.Active, "", "", [], false);
        Assert.True(SharedWorkLinks.Visible(contact));
        Assert.False(SharedWorkLinks.Visible(contact with { IsSensitive = true }));
        Assert.False(SharedWorkLinks.Visible(contact with { LifecycleStatus = PartyLifecycleStatus.Archived }));
        Assert.False(SharedWorkLinks.Visible(contact with { PartyType = PartyType.AiAgent }));
        Assert.Equal($"/conversations/contact/{contact.Id:D}", SharedWorkLinks.Contact(contact).Route);
        var definition = Guid.NewGuid();
        var pin = Guid.NewGuid();
        var workflow = SharedWorkLinks.Workflow(definition, pin, "Workflow");
        Assert.Equal(new ConversationReference(ConversationTargetKind.WorkflowDefinition, definition, LifetimeId: pin), workflow.Reference);
        Assert.Contains($"version={pin:D}", workflow.Route, StringComparison.Ordinal);
        var key = new ProcessDefinitionCatalogItemKey("delivery&runId=other");
        var process = SharedWorkLinks.Process(key, "Delivery");
        Assert.Equal(ProcessDefinitionCatalogProjectionService.CreateDefinitionId(key).Value, process.Reference.Id);
        var query = QueryHelpers.ParseQuery(new Uri(new Uri("https://example.invalid"), process.Route).Query);
        Assert.Equal(ProcessWorkspaceUrlCodec.DefinitionKey, Assert.Single(query).Key);
        Assert.Equal(key.Value, query[ProcessWorkspaceUrlCodec.DefinitionKey].ToString());
        var viewer = new ApiSessionIdentity(Guid.NewGuid(), "person", "Person", false, []);
        var item = new RunActivityItem(Guid.NewGuid(), definition, "Review", "Completed", DateTimeOffset.UnixEpoch, 50, 1);
        foreach (var kind in new[] { ConversationTargetKind.WorkflowExecution, ConversationTargetKind.ProcessExecution }) {
            var route = SharedWorkLinks.Run(kind, item).Route;
            Assert.EndsWith(item.RunId.ToString("D"), route, StringComparison.Ordinal);
            Assert.Equal(SharedWorkspacePage.Native, SharedWorkspaceNavigation.Resolve(route, viewer, false));
            Assert.Equal(SharedWorkspacePage.Unavailable, SharedWorkspaceNavigation.Resolve(route + "/unexpected", viewer, false));
        }
    }

    [Fact]
    public async Task Native_CRM_targets_require_full_access_and_one_unambiguous_non_sensitive_account() {
        await using var app = await TestApplication.CreateAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<CrmService>();
        await using var db = await scope.ServiceProvider.GetRequiredService<IDbContextFactory<CrmHrDbContext>>().CreateDbContextAsync();
        var account = new Party { DisplayName = "Meridian Account", PartyType = PartyType.Organization };
        var second = new Party { DisplayName = "Other Account", PartyType = PartyType.Organization };
        var owner = new Party { DisplayName = "Operator", PartyType = PartyType.Person };
        var opportunity = new Opportunity { Title = "Meridian Opportunity", AccountPartyId = account.Id, OwnerPartyId = owner.Id };
        var interaction = new InteractionRecord { Subject = "Meridian Interaction", OccurredAtUtc = DateTimeOffset.UtcNow };
        db.AddRange(account, second, owner, opportunity, interaction,
            new InteractionPartyLink { InteractionId = interaction.Id, PartyId = account.Id, Role = InteractionPartyRole.Account });
        await db.SaveChangesAsync();
        var reader = new ApiSessionIdentity(Guid.NewGuid(), "reader", "Reader", false, [ApiAccessScopeNames.ReadCrmHr]);
        var manager = reader with {
            Scopes = [ApiAccessScopeNames.ReadCrmHr, ApiAccessScopeNames.WriteCrmHr, ApiAccessScopeNames.OperateSharedWorkspace]
        };
        Assert.True(SharedWorkLinks.Allowed(reader, ConversationTargetKind.Contact));
        foreach (var (source, kind, key, expected) in new[] {
            ("account", CrmLinkKind.Account, CrmUrlCodec.AccountKey, account.Id),
            ("opportunity", CrmLinkKind.Opportunity, CrmUrlCodec.OpportunityKey, opportunity.Id),
            ("interaction", CrmLinkKind.Interaction, CrmUrlCodec.InteractionKey, interaction.Id)
        }) {
            var search = SharedWorkLinks.Parse($"{source}: Meridian")!;
            Assert.False(SharedWorkLinks.Allowed(reader, search.Kind));
            Assert.True(SharedWorkLinks.Allowed(manager, search.Kind));
            var record = Assert.Single(await service.FindLinkTargetsAsync(kind, search.Term, null, default));
            var link = SharedWorkLinks.Crm(search.Kind, record);
            Assert.Equal(expected, link.Reference.Id);
            var route = QueryHelpers.ParseQuery(new Uri(new Uri("https://example.invalid"), link.Route).Query);
            Assert.Equal(account.Id.ToString("D"), route[CrmUrlCodec.AccountKey].ToString());
            Assert.Equal(expected.ToString("D"), route[key].ToString());
        }
        db.Add(new InteractionPartyLink { InteractionId = interaction.Id, PartyId = second.Id, Role = InteractionPartyRole.Account });
        await db.SaveChangesAsync();
        Assert.Empty(await service.FindLinkTargetsAsync(CrmLinkKind.Interaction, "", interaction.Id, default));
        account.IsSensitive = true;
        await db.SaveChangesAsync();
        Assert.Empty(await service.FindLinkTargetsAsync(CrmLinkKind.Account, "", account.Id, default));
        Assert.Empty(await service.FindLinkTargetsAsync(CrmLinkKind.Opportunity, "", opportunity.Id, default));
    }

    [Fact]
    public async Task Work_targets_require_the_expected_identity_shape_and_a_fresh_authorized_projection() {
        await using var app = await TestApplication.CreateAsync();
        var authority = new Account();
        var conversations = new PrivateConversationService(
            app.Services.GetRequiredService<IDbContextFactory<PrivateConversationDbContext>>(), authority, authority, TimeProvider.System);
        var chat = await conversations.StartAsync(new(Guid.NewGuid(), ConversationKind.Direct, "", [authority.Peer.UserId]));
        foreach (var kind in new[] { ConversationTargetKind.Contact, ConversationTargetKind.CrmAccount,
            ConversationTargetKind.CrmOpportunity, ConversationTargetKind.CrmInteraction, ConversationTargetKind.ProcessDefinition,
            ConversationTargetKind.ProcessExecution, ConversationTargetKind.WorkflowExecution, ConversationTargetKind.WorkflowDefinition }) {
            var item = new ConversationReference(kind, Guid.NewGuid(),
                LifetimeId: kind == ConversationTargetKind.WorkflowDefinition ? Guid.NewGuid() : null);
            var post = new SendConversationMessage(chat, Guid.NewGuid(), "See item", item);
            await Assert.ThrowsAsync<ConversationRejectedException>(() => conversations.SendAsync(post with {
                Reference = item with { ProjectId = Guid.NewGuid() }
            }));
            await Assert.ThrowsAsync<ConversationRejectedException>(() => conversations.SendAsync(post with {
                Reference = item with { LifetimeId = item.LifetimeId.HasValue ? null : Guid.NewGuid() }
            }));
            var id = await conversations.SendAsync(post);
            Assert.Equal(item, (await conversations.OpenAsync(chat))!.Messages.Single(row => row.MessageId == id).Reference);
        }
        authority.Denied = true;
        Assert.All((await conversations.OpenAsync(chat))!.Messages, row => Assert.Null(row.Reference));
    }

    private sealed class Account : IConversationAccounts, IConversationLinks {
        private readonly ConversationPerson user = new(Guid.NewGuid(), "Author");
        public ConversationPerson Peer { get; } = new(Guid.NewGuid(), "Peer");
        public bool Denied { get; set; }

        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => Task.FromResult(user);
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) =>
            Task.FromResult(userId == Peer.UserId ? Peer : null);
        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) =>
            throw new NotSupportedException();
        Task<IReadOnlyList<ConversationLink>> IConversationLinks.SearchAsync(string query, CancellationToken token) =>
            throw new NotSupportedException();
        public Task<ConversationLink?> ResolveAsync(ConversationReference reference, CancellationToken token = default) =>
            Task.FromResult(Denied ? null : new ConversationLink(reference, "Restricted", "/internal"));
    }
}
