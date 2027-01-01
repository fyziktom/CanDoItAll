using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CanDoItAll.Tests.Integration.Runtime;

public sealed class CollaborationIntegrationTests
{
    [Fact]
    public async Task Create_replays_compare_the_opening_message_even_after_a_later_escalation() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var start = CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Initial review", MessageBody = "Opening", ContextLabel = " Review ", ContextRoute = " /scheduler "
        }) with { SubmissionId = Guid.NewGuid() };
        var thread = await owner.CreateThreadAsync(start);
        Assert.True(thread.IsSuccess);
        var reply = CollaborationService.CreateLocalReplyRequest(thread.Value, new() {
            MessageBody = "Requires attention", MessageKind = CollaborationMessageKind.Escalation
        }) with { SubmissionId = Guid.NewGuid() };
        Assert.True((await owner.AppendMessageAsync(reply)).IsSuccess);
        var selected = (await owner.GetWorkspaceAsync(thread.Value)).SelectedThread!;
        Assert.True((await owner.MarkThreadAsReadAsync(CollaborationReadObservation.From(selected))).IsSuccess);

        var replay = await owner.CreateThreadAsync(start with { ContextLabel = "Review", ContextRoute = "/scheduler" });
        Assert.True(replay.IsSuccess);
        Assert.Equal(thread.Value, replay.Value);
        Assert.True((await owner.CreateThreadAsync(start with { ContextLabel = "Other" })).IsFailure);
        Assert.True((await owner.CreateThreadAsync(start with { ContextRoute = "/projects" })).IsFailure);
        Assert.True((await owner.CreateThreadAsync(start with { ParticipantKind = CollaborationParticipantKind.Agent })).IsFailure);
        Assert.True((await owner.CreateThreadAsync(start with { ItemKind = CollaborationInboxItemKind.Escalation })).IsFailure);
        var saved = (await owner.GetWorkspaceAsync(thread.Value)).SelectedThread!;
        Assert.Equal(CollaborationInboxItemKind.Escalation, saved.ItemKind);
        Assert.False(saved.IsUnread);
        Assert.Equal(2, saved.Messages.Count);
    }

    [Fact]
    public async Task One_submission_cannot_be_shared_by_create_and_reply_or_by_concurrent_replies_on_different_threads() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var start = CollaborationService.CreateManualThreadRequest(new() { Subject = "First", MessageBody = "Opening" })
            with { SubmissionId = Guid.NewGuid() };
        var first = await owner.CreateThreadAsync(start);
        var second = await owner.CreateThreadAsync(start with { SubmissionId = Guid.NewGuid(), Subject = "Second" });
        Assert.True(first.IsSuccess && second.IsSuccess);
        var reply = CollaborationService.CreateLocalReplyRequest(first.Value, new() { MessageBody = start.MessageBody })
            with { SubmissionId = Guid.NewGuid(), MarkAsUnread = true };
        Assert.True((await owner.AppendMessageAsync(reply with { SubmissionId = first.Value })).IsFailure);

        var results = await Task.WhenAll(owner.AppendMessageAsync(reply), owner.AppendMessageAsync(reply with { ThreadId = second.Value }));
        Assert.Single(results, result => result.IsSuccess);
        Assert.Single(results, result => result.IsFailure);
        Assert.True((await owner.CreateThreadAsync(start with { SubmissionId = reply.SubmissionId })).IsFailure);
        var workspace = await owner.GetWorkspaceAsync();
        Assert.Equal(2, workspace.Threads.Count);
        Assert.Equal(3, workspace.Threads.Sum(thread => thread.MessageCount));
        Assert.Equal(3, workspace.ShellState.UnreadCount);
    }

    [Fact]
    public async Task An_opening_escalation_reaches_the_inbox_and_shell_without_splitting_an_emoji_in_the_preview() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var prefix = new string('x', 156);
        var body = prefix + "\U0001F642 more text";
        var created = await owner.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Escalation", MessageBody = body
        }) with { MessageKind = CollaborationMessageKind.Escalation });
        Assert.True(created.IsSuccess);
        var workspace = await owner.GetWorkspaceAsync(created.Value);
        Assert.Equal(prefix + "...", Assert.Single(workspace.InboxItems).PreviewText);
        Assert.Equal(created.Value, Assert.Single(workspace.Escalations).ThreadId);
        Assert.Equal(CollaborationInboxItemKind.Escalation, Assert.Single(workspace.Threads).ItemKind);
        var opening = Assert.Single(workspace.SelectedThread!.Messages);
        Assert.Equal(body, opening.Body);
        Assert.True(opening.RaisesEscalation);
        Assert.Equal(1, (await owner.GetShellStateAsync()).EscalationCount);
    }

    [Fact]
    public async Task Invalid_submissions_and_automation_identities_are_rejected_before_persistence() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var start = CollaborationService.CreateManualThreadRequest(new() { Subject = "Valid", MessageBody = "Opening" });
        foreach (var invalid in new[] {
            start with { SubmissionId = Guid.Empty },
            start with { Subject = new string('s', 241) },
            start with { ContextLabel = new string('l', 201) },
            start with { ContextRoute = new string('r', 501) },
            start with { ParticipantName = new string('n', 161) },
            start with { ParticipantKey = new string('k', 201) },
            start with { ContextKind = (CollaborationContextKind)100 },
            start with { ItemKind = (CollaborationInboxItemKind)100 },
            start with { ParticipantKind = (CollaborationParticipantKind)100 },
            start with { MessageKind = (CollaborationMessageKind)100 },
            start with { MessageBody = "Invalid\0body" }
        }) {
            Assert.True((await owner.CreateThreadAsync(invalid)).IsFailure);
        }
        var signal = new CollaborationAutomationSignalRequest("  ", "System", "Notice", "Body", CollaborationInboxItemKind.Notification);
        Assert.True((await owner.RecordAutomationSignalAsync(signal)).IsFailure);
        Assert.True((await owner.RecordAutomationSignalAsync(signal with { SourceKey = new string('a', 190) })).IsFailure);
        Assert.Empty((await owner.GetWorkspaceAsync()).Threads);
    }

    [Fact]
    public async Task Replies_reject_invalid_authors_and_closed_threads_but_honor_already_committed_submissions() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var created = await owner.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Review", MessageBody = "Opening"
        }));
        Assert.True(created.IsSuccess);
        var reply = CollaborationService.CreateLocalReplyRequest(created.Value, new() { MessageBody = "Reply" })
            with { SubmissionId = Guid.NewGuid() };
        foreach (var invalid in new[] {
            reply with { SubmissionId = Guid.Empty },
            reply with { AuthorKind = CollaborationMessageAuthorKind.Agent },
            reply with { AuthorKind = (CollaborationMessageAuthorKind)100 },
            reply with { MessageKind = (CollaborationMessageKind)100 },
            reply with { AuthorKey = new string('k', 201) },
            reply with { AuthorName = new string('n', 161) }
        }) {
            Assert.True((await owner.AppendMessageAsync(invalid)).IsFailure);
        }
        Assert.True((await owner.AppendMessageAsync(reply)).IsSuccess);
        var factory = application.Services.GetRequiredService<IDbContextFactory<CollaborationDbContext>>();
        await using (var db = await factory.CreateDbContextAsync()) {
            var thread = await db.Set<CollaborationThreadRecord>().SingleAsync();
            thread.State = CollaborationThreadState.Closed;
            await db.SaveChangesAsync();
        }
        Assert.True((await owner.AppendMessageAsync(reply)).IsSuccess);
        Assert.True((await owner.AppendMessageAsync(reply with { SubmissionId = Guid.NewGuid() })).IsFailure);
        var saved = (await owner.GetWorkspaceAsync(created.Value)).SelectedThread!;
        Assert.Single(saved.Participants);
        Assert.Equal(2, saved.Messages.Count);
    }

    [Fact]
    public async Task Concurrent_appends_preserve_each_message_and_a_replay_keeps_the_same_identity() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var start = CollaborationService.CreateManualThreadRequest(new() { Subject = "Concurrent thread", MessageBody = "First message" })
            with { SubmissionId = Guid.NewGuid() };
        var thread = await owner.CreateThreadAsync(start);
        Assert.True(thread.IsSuccess);
        Assert.Equal(thread.Value, (await owner.CreateThreadAsync(start)).Value);
        var original = CollaborationReadObservation.From((await owner.GetWorkspaceAsync(thread.Value)).SelectedThread!);
        var first = CollaborationService.CreateLocalReplyRequest(thread.Value, new() { MessageBody = "Reply one" })
            with { SubmissionId = Guid.NewGuid(), MarkAsUnread = true };
        var second = first with { SubmissionId = Guid.NewGuid(), MessageBody = "Reply two" };

        Assert.All(await Task.WhenAll(owner.AppendMessageAsync(first), owner.AppendMessageAsync(second)), result => Assert.True(result.IsSuccess));
        Assert.True((await owner.AppendMessageAsync(first)).IsSuccess);
        Assert.True((await owner.AppendMessageAsync(first with { MessageBody = "Different intent" })).IsFailure);
        var state = await owner.GetWorkspaceAsync(thread.Value);
        Assert.Equal(3, state.SelectedThread!.LastSequence);
        Assert.Equal(new long[] { 1, 2, 3 }, state.SelectedThread.Messages.Select(message => message.Sequence));
        Assert.Equal(3, Assert.Single(state.InboxItems).UnreadCount);

        var staleRead = await owner.MarkThreadAsReadAsync(original);
        Assert.Equal(CollaborationWriteConflict.ReadObservationChanged, Assert.Single(staleRead.Errors).Code);
        var reply = CollaborationService.CreateLocalReplyRequest(thread.Value, new() { MessageBody = "Reply from the old view" }) with {
            ReadObservation = original
        };
        Assert.True((await owner.AppendMessageAsync(reply)).IsSuccess);
        var updated = (await owner.GetWorkspaceAsync(thread.Value)).SelectedThread!;
        Assert.Equal(4, updated.LastSequence);
        Assert.Equal(4, updated.Messages[^1].Sequence);
        Assert.Equal(3, updated.UnreadCount);
        Assert.True((await owner.MarkThreadAsReadAsync(CollaborationReadObservation.From(updated))).IsSuccess);
        Assert.Equal(0, (await owner.GetShellStateAsync()).UnreadCount);
    }

    [Fact]
    public async Task List_pages_filter_in_the_owner_and_exact_detail_survives_outside_the_page() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var windowSize = CollaborationListWindow.Size;
        var ids = new List<Guid>();
        for (var index = 0; index < windowSize + 4; index++) {
            var request = CollaborationService.CreateManualThreadRequest(new() {
                Subject = $"Thread {index}", MessageBody = "First message",
                ItemKind = index == 0 ? CollaborationInboxItemKind.Escalation : CollaborationInboxItemKind.Notification
            }) with { MarkAsUnread = index < 4 };
            var result = await owner.CreateThreadAsync(request);
            Assert.True(result.IsSuccess);
            ids.Add(result.Value);
        }

        var first = await owner.GetWorkspaceAsync(ids[0]);
        Assert.Equal(windowSize, first.InboxItems.Count);
        Assert.Equal(windowSize, first.Threads.Count);
        Assert.DoesNotContain(first.InboxItems, item => item.ThreadId == ids[0]);
        Assert.Equal(ids[0], first.SelectedThread!.ThreadId);
        Assert.Single(first.Escalations);
        Assert.Equal(windowSize + 4, first.Totals.Inbox);
        Assert.Equal(4, first.ShellState.UnreadCount);

        var next = await owner.GetWorkspaceAsync(window: new(CollaborationSection.Inbox, false, windowSize));
        Assert.Equal(4, next.InboxItems.Count);
        Assert.Empty(next.InboxItems.Select(item => item.ThreadId).Intersect(first.InboxItems.Select(item => item.ThreadId)));

        var unread = await owner.GetWorkspaceAsync(window: new(CollaborationSection.Inbox, true, 0));
        Assert.True(ids.Take(4).ToHashSet().SetEquals(unread.InboxItems.Select(item => item.ThreadId)));
        Assert.All(unread.InboxItems, item => Assert.True(item.IsUnread));
        Assert.Equal(first.Totals, unread.Totals);
    }

    [Fact]
    public async Task Throwing_observer_cannot_hide_committed_writes_or_skip_remaining_observers() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var observed = 0;
        owner.Changed += (_, _) => throw new InvalidOperationException("Observer failed after persistence");
        owner.Changed += (_, _) => observed++;

        var created = await owner.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Committed despite observer", MessageBody = "First durable message"
        }));
        Assert.True(created.IsSuccess);
        Assert.Equal(1, observed);
        var opening = (await owner.GetWorkspaceAsync(created.Value)).SelectedThread!;
        Assert.True((await owner.MarkThreadAsReadAsync(CollaborationReadObservation.From(opening))).IsSuccess);
        Assert.Equal(2, observed);
        Assert.True((await owner.AppendMessageAsync(CollaborationService.CreateLocalReplyRequest(created.Value, new() {
            MessageBody = "Second durable message", MessageKind = CollaborationMessageKind.System
        }))).IsSuccess);
        Assert.Equal(3, observed);
        var saved = (await owner.GetWorkspaceAsync(created.Value)).SelectedThread!;
        Assert.Equal(2, saved.Messages.Count);
        Assert.False(saved.IsUnread);
    }

    [Fact]
    public async Task Actual_validation_and_missing_targets_are_known_rejections_without_writes() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var invalid = await owner.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new()));
        Assert.True(invalid.IsFailure);
        var missing = await owner.AppendMessageAsync(CollaborationService.CreateLocalReplyRequest(Guid.NewGuid(), new() { MessageBody = "Missing target" }));
        Assert.True(missing.IsFailure);
        Assert.True((await owner.MarkThreadAsReadAsync(new(Guid.NewGuid(), 0))).IsFailure);
        Assert.Empty((await owner.GetWorkspaceAsync()).Threads);
    }

    [Fact]
    public async Task Local_reply_clears_unread_while_automation_and_manual_create_raise_it() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var owner = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var created = await owner.CreateThreadAsync(CollaborationService.CreateManualThreadRequest(new() {
            Subject = "Local reply semantics", MessageBody = "Manual first message"
        }));
        Assert.True(created.IsSuccess);
        Assert.Equal(1, (await owner.GetShellStateAsync()).UnreadCount);
        var opening = (await owner.GetWorkspaceAsync(created.Value)).SelectedThread!;
        var reply = CollaborationService.CreateLocalReplyRequest(created.Value, new() { MessageBody = "Local reply" }) with {
            ReadObservation = CollaborationReadObservation.From(opening)
        };
        Assert.True((await owner.AppendMessageAsync(reply)).IsSuccess);
        Assert.Equal(0, (await owner.GetShellStateAsync()).UnreadCount);
        Assert.True((await owner.RecordAutomationSignalAsync(new("ui-proof", "System", "Automation", "Unread automation", CollaborationInboxItemKind.Escalation))).IsSuccess);
        Assert.Equal(1, (await owner.GetShellStateAsync()).UnreadCount);
    }

    [Fact]
    public async Task Runtime_model_retains_complete_schema_mappings_without_foreign_entities() {
        await using var application = await TestApplication.CreateAsync();
        var ownerFactory = application.Services.GetRequiredService<IDbContextFactory<CollaborationDbContext>>();
        var schemaFactory = application.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var owner = await ownerFactory.CreateDbContextAsync();
        await using var schema = await schemaFactory.CreateDbContextAsync();
        var ownerModel = owner.GetService<IDesignTimeModel>().Model;
        var schemaModel = schema.GetService<IDesignTimeModel>().Model;
        Type[] ownedTypes = [typeof(CollaborationThreadRecord), typeof(CollaborationParticipantRecord),
            typeof(CollaborationMessageRecord), typeof(CollaborationInboxItemRecord)];

        Assert.Equal(ownedTypes.OrderBy(type => type.Name), ownerModel.GetEntityTypes()
            .Select(entity => entity.ClrType).OrderBy(type => type.Name));
        foreach (var entity in ownerModel.GetEntityTypes()) {
            var completeEntity = Assert.IsAssignableFrom<IEntityType>(schemaModel.FindEntityType(entity.ClrType));
            Assert.Equal(completeEntity.ToDebugString(MetadataDebugStringOptions.LongDefault),
                entity.ToDebugString(MetadataDebugStringOptions.LongDefault));
        }
    }

    [Fact]
    public async Task History_upgrade_orders_equal_timestamps_by_id_and_continues_each_thread_independently() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var owner = services.GetRequiredService<CollaborationService>();
        var opening = CollaborationService.CreateManualThreadRequest(new() { Subject = "Existing", MessageBody = "First" });
        var thread = await owner.CreateThreadAsync(opening);
        var other = await owner.CreateThreadAsync(opening with { Subject = "Unrelated" });
        Assert.True(thread.IsSuccess);
        Assert.True(other.IsSuccess);
        await using var db = await services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();
        await db.GetService<IMigrator>().MigrateAsync("20261228015458_AddSimpleChatVoiceSettings");
        var older = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var newer = Guid.Parse("10000000-0000-0000-0000-000000000002");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Collaboration_Messages"
                ("Id", "ThreadId", "Kind", "AuthorKind", "AuthorKey", "AuthorName", "Body", "RaisesEscalation", "CreatedAtUtc")
            SELECT m.id, "ThreadId", "Kind", "AuthorKind", "AuthorKey", "AuthorName", m.body, false, "CreatedAtUtc" + interval '1 second'
            FROM "Collaboration_Messages" CROSS JOIN (VALUES ({newer}, 'Third'), ({older}, 'Second')) AS m(id, body)
            WHERE "ThreadId" = {thread.Value}
            """);

        await db.Database.MigrateAsync();
        await db.Database.MigrateAsync();
        var workspace = await owner.GetWorkspaceAsync(thread.Value);
        var restored = Assert.IsType<CollaborationThreadDetailModel>(workspace.SelectedThread);
        Assert.Equal(3, restored.LastSequence);
        Assert.Equal(1, restored.UnreadCount);
        Assert.Equal(new[] { thread.Value, older, newer }, restored.Messages.Select(message => message.MessageId));
        Assert.Equal(new long[] { 1, 2, 3 }, restored.Messages.Select(message => message.Sequence));
        Assert.Equal(1, Assert.Single(workspace.Threads, item => item.ThreadId == other.Value).MessageCount);
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
            UPDATE "Collaboration_Messages" SET "Sequence" = 1 WHERE "Id" = {newer}
            """));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        var nonPositive = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
            UPDATE "Collaboration_Messages" SET "Sequence" = 0 WHERE "Id" = {newer}
            """));
        Assert.Equal(PostgresErrorCodes.CheckViolation, nonPositive.SqlState);
        Assert.True((await owner.AppendMessageAsync(CollaborationService.CreateLocalReplyRequest(thread.Value,
            new() { MessageBody = "Fourth" }))).IsSuccess);
        var next = await owner.ReadMessagesAsync(thread.Value, CollaborationMessageWindow.After(restored.LastSequence));
        Assert.Equal(4, Assert.Single(next!.Messages).Sequence);
    }

    [Fact]
    public async Task Canonical_records_survive_restart_and_owner_writes_remain_profile_isolated() {
        await using var environment = CanDoItAllTestEnvironment.Create("collaboration-owner-restart");
        var profile = environment.CreatePostgreSqlProfile("original");
        var otherProfile = environment.CreatePostgreSqlProfile("other");
        var threadId = Guid.NewGuid();
        var originalToken = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var options = new TestHarnessOptions { TestEnvironment = environment, ActiveProfile = profile };
        await using (var beforeRestart = await TestApplication.CreateAsync(options)) {
            var factory = beforeRestart.Services.GetRequiredService<IDbContextFactory<AppDbContext>>();
            await using var schema = await factory.CreateDbContextAsync();
            schema.AddRange(
                new CollaborationThreadRecord {
                    Id = threadId, Subject = "Saved before owner cutover", ConcurrencyToken = originalToken,
                    CreatedAtUtc = now, LastActivityAtUtc = now, LastSequence = 1
                },
                new CollaborationParticipantRecord {
                    ThreadId = threadId, ParticipantKey = "user:owner-test", DisplayName = "Owner test", AddedAtUtc = now
                },
                new CollaborationMessageRecord {
                    ThreadId = threadId, AuthorKey = "user:owner-test", AuthorName = "Owner test",
                    Body = "Historical message", CreatedAtUtc = now, Sequence = 1
                },
                new CollaborationInboxItemRecord {
                    ThreadId = threadId, Title = "Saved before owner cutover", PreviewText = "Historical message",
                    Route = $"/collaboration?threadId={threadId}", CreatedAtUtc = now, UpdatedAtUtc = now
                });
            await schema.SaveChangesAsync();
        }

        await using var afterRestart = await TestApplication.CreateAsync(options);
        await using var scope = afterRestart.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var workspace = await service.GetWorkspaceAsync(threadId);
        Assert.Equal("Historical message", Assert.Single(workspace.SelectedThread!.Messages).Body);
        var result = await service.AppendMessageAsync(new CollaborationMessageWriteRequest(
            threadId, "user:owner-test", "Owner test", CollaborationMessageAuthorKind.User,
            "Written through owner", CollaborationMessageKind.Standard));
        Assert.True(result.IsSuccess);

        var factoryAfterRestart = afterRestart.Services.GetRequiredService<IDbContextFactory<CollaborationDbContext>>();
        await using var readback = await factoryAfterRestart.CreateDbContextAsync();
        Assert.NotEqual(originalToken, (await readback.Set<CollaborationThreadRecord>().SingleAsync()).ConcurrencyToken);
        Assert.Equal(2, await readback.Set<CollaborationMessageRecord>().CountAsync());
        Assert.Equal(1, await readback.Set<CollaborationParticipantRecord>().CountAsync());

        await using var other = await TestApplication.CreateAsync(new TestHarnessOptions {
            TestEnvironment = environment, ActiveProfile = otherProfile
        });
        await using var otherScope = other.Services.CreateAsyncScope();
        var otherWorkspace = await otherScope.ServiceProvider.GetRequiredService<CollaborationService>().GetWorkspaceAsync(threadId);
        Assert.Null(otherWorkspace.SelectedThread);
        Assert.Empty(otherWorkspace.Threads);
        var restored = (await service.GetWorkspaceAsync(threadId)).SelectedThread!;
        Assert.Equal(2, restored.LastSequence);
        Assert.Equal(new long[] { 1, 2 }, restored.Messages.Select(message => message.Sequence));
    }

    [Fact]
    public async Task CreateThreadAsync_persists_inbox_thread_messages_and_unread_state()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var collaborationService = scope.ServiceProvider.GetRequiredService<CollaborationService>();
        var processRunId = Guid.NewGuid();

        var createResult = await collaborationService.CreateThreadAsync(
            new CollaborationThreadCreateRequest(
                "Launch readiness review",
                CollaborationContextKind.ProcessRun,
                processRunId,
                ProjectId: null,
                "Process run / release candidate",
                "/processes",
                CollaborationInboxItemKind.Escalation,
                "user:release-manager",
                "Release manager",
                CollaborationParticipantKind.User,
                "A human approval is required before the release run can continue.",
                CollaborationMessageKind.Escalation));

        Assert.True(createResult.IsSuccess, string.Join(" | ", createResult.Errors.Select(error => error.Message)));

        var workspace = await collaborationService.GetWorkspaceAsync(createResult.Value);

        Assert.Equal(1, workspace.ShellState.UnreadCount);
        Assert.Single(workspace.InboxItems);
        Assert.Single(workspace.Escalations);
        Assert.Single(workspace.Threads);

        Assert.NotNull(workspace.SelectedThread);
        var selectedThread = workspace.SelectedThread!;
        Assert.Equal(CollaborationContextKind.ProcessRun, selectedThread.ContextKind);
        Assert.Equal(processRunId, selectedThread.ContextId);
        Assert.Equal("Process run / release candidate", selectedThread.ContextLabel);
        Assert.Equal("/processes", selectedThread.ContextRoute);
        Assert.True(selectedThread.IsUnread);
        Assert.Equal(1, selectedThread.UnreadCount);
        Assert.Single(selectedThread.Participants);
        Assert.Single(selectedThread.Messages);
        Assert.Equal("Release manager", selectedThread.Participants[0].DisplayName);
        Assert.Equal("A human approval is required before the release run can continue.", selectedThread.Messages[0].Body);

        var markReadResult = await collaborationService.MarkThreadAsReadAsync(CollaborationReadObservation.From(selectedThread));

        Assert.True(markReadResult.IsSuccess, string.Join(" | ", markReadResult.Errors.Select(error => error.Message)));

        workspace = await collaborationService.GetWorkspaceAsync(selectedThread.ThreadId);
        Assert.NotNull(workspace.SelectedThread);
        selectedThread = workspace.SelectedThread!;
        Assert.Equal(0, workspace.ShellState.UnreadCount);
        Assert.False(selectedThread.IsUnread);
        Assert.Equal(0, selectedThread.UnreadCount);
    }

    [Fact]
    public async Task RecordAutomationSignalAsync_projects_automation_signal_into_collaboration_store()
    {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var collaborationService = scope.ServiceProvider.GetRequiredService<CollaborationService>();

        var createResult = await collaborationService.RecordAutomationSignalAsync(
            new CollaborationAutomationSignalRequest(
                "automation-reminder-001",
                "Automation reminder worker",
                "Follow-up required on overdue account check-in",
                "The overdue account interaction needs a manual owner before the reminder can be dismissed.",
                CollaborationInboxItemKind.Notification,
                ContextLabel: "Scheduler follow-up",
                ContextRoute: "/scheduler"));

        Assert.True(createResult.IsSuccess, string.Join(" | ", createResult.Errors.Select(error => error.Message)));

        var workspace = await collaborationService.GetWorkspaceAsync(createResult.Value);
        Assert.NotNull(workspace.SelectedThread);
        var selectedThread = workspace.SelectedThread!;

        Assert.Equal(CollaborationContextKind.AutomationSignal, selectedThread.ContextKind);
        Assert.Equal("Scheduler follow-up", selectedThread.ContextLabel);
        Assert.Equal("/scheduler", selectedThread.ContextRoute);
        Assert.Equal(CollaborationInboxItemKind.Notification, selectedThread.ItemKind);
        Assert.Contains(selectedThread.Participants, item => item.ParticipantKind == CollaborationParticipantKind.System);
        Assert.Contains(selectedThread.Messages, item => item.MessageKind == CollaborationMessageKind.System);
    }
}
