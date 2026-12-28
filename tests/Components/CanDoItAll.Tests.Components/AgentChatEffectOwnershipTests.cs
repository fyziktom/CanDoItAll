using System.Reflection;
using Bunit;
using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.UI.Chat;
using CanDoItAll.AgentFramework.Voice;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static CanDoItAll.Tests.Components.AgentFramework.AgentChatPanelResponsivenessTests;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class AgentChatEffectOwnershipTests {
    [Theory]
    [InlineData("  uploads\\safe.png  ", "uploads/safe.png")]
    [InlineData("../PRIVATE_UPLOAD_482.png", null)]
    [InlineData(" C:\\PRIVATE_UPLOAD_482.png ", null)]
    public async Task Upload_staging_and_next_prompt_use_the_same_canonical_relative_path(string staged, string? expected) {
        var (service, _, agent, first, _) = Reads();
        using var context = Context(service, out var effects);
        var staging = DispatchProxy.Create<IAgentChatAttachmentStagingService, EffectsProxy>();
        ((EffectsProxy)(object)staging).Upload.SetResult(new(staged, "image/png", 3));
        context.Services.AddSingleton(staging);
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).AttachmentFilesSelected.InvokeAsync(new InputFileChangeEventArgs([new FixtureFile()])));
        if (expected is null) {
            Assert.Empty(Workspace(cut).DraftAttachmentPaths);
            Assert.Contains(context.Services.GetRequiredService<NotificationService>().Messages, message => message.Detail.Contains("could not be staged", StringComparison.Ordinal));
        } else {
            Assert.Equal(expected, Assert.Single(Workspace(cut).DraftAttachmentPaths));
        }
        var completion = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(completion);
        await Send(cut, "Use the attachment");
        var request = Assert.Single(effects.Requests);
        Assert.NotNull(request.AttachmentPaths);
        Assert.DoesNotContain("PRIVATE_", request.Prompt, StringComparison.Ordinal);
        if (expected is null) {
            Assert.Empty(request.AttachmentPaths);
        } else {
            Assert.Equal(expected, Assert.Single(request.AttachmentPaths));
            Assert.Contains("- " + expected, request.Prompt, StringComparison.Ordinal);
            Assert.DoesNotContain('\\', request.Prompt);
        }
        completion.SetResult(CreateRunResult(agent.Id, first.Id));
        cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
    }

    [Fact]
    public async Task Case_distinct_uploads_remain_distinct_in_presentation_and_the_next_prompt() {
        var (service, _, agent, first, _) = Reads();
        using var context = Context(service, out var effects);
        var staging = DispatchProxy.Create<IAgentChatAttachmentStagingService, EffectsProxy>();
        var proxy = (EffectsProxy)(object)staging;
        context.Services.AddSingleton(staging);
        var cut = Render(context, agent, first);
        foreach (var path in new[] { "uploads/a.png", "uploads/A.png" }) {
            proxy.Upload = new();
            proxy.Upload.SetResult(new(path, "image/png", 3));
            await cut.InvokeAsync(() => Workspace(cut).AttachmentFilesSelected.InvokeAsync(new InputFileChangeEventArgs([new FixtureFile()])));
        }
        Assert.Equal(["uploads/a.png", "uploads/A.png"], Workspace(cut).DraftAttachmentPaths);
        var completion = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(completion);
        await Send(cut, "Use both images");
        var request = Assert.Single(effects.Requests);
        Assert.Equal(["uploads/a.png", "uploads/A.png"], request.AttachmentPaths);
        Assert.Contains("- uploads/a.png", request.Prompt, StringComparison.Ordinal);
        Assert.Contains("- uploads/A.png", request.Prompt, StringComparison.Ordinal);
        completion.SetResult(CreateRunResult(agent.Id, first.Id));
        cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
    }

    [Fact]
    public async Task Run_artifact_staging_preserves_uploads_and_sends_only_distinct_canonical_paths() {
        var (service, reads, agent, first, _) = Reads();
        var run = CreateRunningRun(agent.Id, first.Id) with { State = ExecutionState.Completed };
        reads.Workspace = (_, _, _) => Task.FromResult(CreateWorkspace(agent.Id, first, run));
        reads.Detail = (_, _) => Task.FromResult(new ExecutionRunDetail(run, first, [], []) {
            Artifacts = [new(Guid.NewGuid(), run.Id, "text", "Safe", "  artifacts\\safe.txt  ", "text/plain", "fixture", "safe", DateTimeOffset.UtcNow),
                new(Guid.NewGuid(), run.Id, "text", "Distinct case", "artifacts/Safe.txt", "text/plain", "fixture", "safe", DateTimeOffset.UtcNow),
                new(Guid.NewGuid(), run.Id, "text", "Unsafe", "notes/../PRIVATE_ARTIFACT_482", "text/plain", "fixture", "unsafe", DateTimeOffset.UtcNow)]
        });
        using var context = Context(service, out var effects);
        var staging = DispatchProxy.Create<IAgentChatAttachmentStagingService, EffectsProxy>();
        ((EffectsProxy)(object)staging).Upload.SetResult(new("uploads/prior.png", "image/png", 3));
        context.Services.AddSingleton(staging);
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).AttachmentFilesSelected.InvokeAsync(new InputFileChangeEventArgs([new FixtureFile()])));
        await cut.InvokeAsync(() => Workspace(cut).AttachmentRequested.InvokeAsync());
        await cut.InvokeAsync(() => Workspace(cut).AttachmentRequested.InvokeAsync());
        Assert.Equal(["uploads/prior.png", "artifacts/safe.txt", "artifacts/Safe.txt"], Workspace(cut).DraftAttachmentPaths);
        Assert.Contains(context.Services.GetRequiredService<NotificationService>().Messages, message => message.Detail.Contains("references were omitted", StringComparison.Ordinal));
        Assert.DoesNotContain("PRIVATE_ARTIFACT_482", cut.Markup, StringComparison.Ordinal);
        var completion = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(completion);
        await Send(cut, "Read the artifact");
        var request = Assert.Single(effects.Requests);
        Assert.NotNull(request.AttachmentPaths);
        Assert.Equal(["uploads/prior.png", "artifacts/safe.txt", "artifacts/Safe.txt"], request.AttachmentPaths);
        Assert.DoesNotContain("PRIVATE_ARTIFACT_482", request.Prompt, StringComparison.Ordinal);
        completion.SetResult(CreateRunResult(agent.Id, first.Id));
        cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
    }

    [Theory]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Success, false)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Failure, false)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Cancellation, false)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Success, true)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Failure, true)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Cancellation, true)]
    public async Task Favorite_lookup_token_remains_usable_after_its_target_is_replaced(WorkflowOwnershipTests.DelayedReadOutcome outcome, bool dispose) {
        var (service, reads, agent, first, second) = Reads();
        var entered = new TaskCompletionSource<CancellationToken>();
        var release = new TaskCompletionSource();
        Exception? tokenFailure = null;
        var callbacks = 0;
        var signaled = false;
        var saves = 0;
        reads.EditorWithToken = async (_, token) => {
            entered.SetResult(token);
            await release.Task;
            tokenFailure = Record.Exception(() => {
                using var registration = token.Register(() => callbacks++);
                signaled = token.WaitHandle.WaitOne(0);
            });
            return outcome switch {
                WorkflowOwnershipTests.DelayedReadOutcome.Success => new() { Id = agent.Id },
                WorkflowOwnershipTests.DelayedReadOutcome.Failure => throw new InvalidOperationException("PRIVATE_FAVORITE_482"),
                _ => throw new OperationCanceledException(token)
            };
        };
        reads.SaveAgent = _ => {
            saves++;
            return Task.FromResult(agent.Id);
        };
        using var context = Context(service, out _);
        var host = context.Render<DialogHost>();
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).NavigationIntent.InvokeAsync(new(Workspace(cut).Navigation!.Generation,
            CanDoItAll.AgentFramework.UI.Chat.AgentChatNavigationAction.SwitchAgent)));
        var chooser = host.FindComponent<AgentSwitchDialog>().Instance;
        var old = cut.InvokeAsync(() => chooser.FavoriteToggled!(agent));
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (dispose) {
            await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        } else {
            await Select(cut, agent, second);
        }
        Assert.True(token.IsCancellationRequested);
        release.SetResult();
        var completionError = await Record.ExceptionAsync(async () => await old);
        Assert.DoesNotContain("PRIVATE_FAVORITE_482", completionError?.Message ?? "", StringComparison.Ordinal);
        Assert.Null(tokenFailure);
        Assert.Equal(1, callbacks);
        Assert.True(signaled);
        Assert.Equal(0, saves);
        Assert.Throws<ObjectDisposedException>(() => {
            _ = token.WaitHandle;
        });
    }

    [Theory]
    [InlineData(AgentChatPanelDisplayMode.FullPage)]
    [InlineData(AgentChatPanelDisplayMode.FocusedFloating)]
    public async Task Send_captures_one_pending_UTC_timestamp_for_unrelated_rerenders(AgentChatPanelDisplayMode mode) {
        var (service, _, agent, first, _) = Reads();
        using var context = Context(service, out var effects);
        var completion = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(completion);
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => cut.Render(p => p.Add(x => x.DisplayMode, mode)));
        var before = DateTimeOffset.UtcNow;
        await Send(cut, "Stable pending prompt");
        var captured = Workspace(cut).PendingUserCreatedAtUtc;
        Assert.NotNull(captured);
        Assert.InRange(captured.Value, before, DateTimeOffset.UtcNow);
        Assert.Equal(TimeSpan.Zero, captured.Value.Offset);
        await cut.InvokeAsync(() => Workspace(cut).DraftPromptChanged.InvokeAsync("Unrelated composer edit"));
        Assert.Equal(captured, Workspace(cut).PendingUserCreatedAtUtc);
        Assert.Contains(CanDoItAll.AgentFramework.UI.Chat.ChatPresentationTime.Format(captured.Value), cut.Markup, StringComparison.Ordinal);
        completion.SetResult(CreateRunResult(agent.Id, first.Id));
        cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
    }

    [Theory]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Success, false)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Failure, false)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Cancellation, false)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Success, true)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Failure, true)]
    [InlineData(WorkflowOwnershipTests.DelayedReadOutcome.Cancellation, true)]
    public async Task Browser_voice_token_remains_usable_until_delayed_transcription_completes(WorkflowOwnershipTests.DelayedReadOutcome outcome, bool dispose) {
        var (service, reads, original, first, second) = Reads();
        var agent = original with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = true }) };
        reads.Agents = [agent];
        using var context = Context(service, out var effects);
        context.Services.AddSingleton(DispatchProxy.Create<IAgentVoiceService, EffectsProxy>());
        var voice = (EffectsProxy)context.Services.GetRequiredService<IAgentVoiceService>();
        context.JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = Convert.ToBase64String([1, 2, 3]) });
        var entered = new TaskCompletionSource<CancellationToken>();
        var release = new TaskCompletionSource();
        Exception? tokenFailure = null;
        var callbacks = 0;
        var signaled = false;
        voice.ReadTranscription = async token => {
            entered.SetResult(token);
            await release.Task;
            tokenFailure = Record.Exception(() => {
                using var registration = token.Register(() => callbacks++);
                signaled = token.WaitHandle.WaitOne(0);
            });
            return outcome switch {
                WorkflowOwnershipTests.DelayedReadOutcome.Success => new("obsolete spoken prompt", "fixture"),
                WorkflowOwnershipTests.DelayedReadOutcome.Failure => throw new InvalidOperationException("PRIVATE_DELAYED_VOICE_FAILURE"),
                _ => throw new OperationCanceledException(token)
            };
        };
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        var old = cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (dispose) {
            await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        } else {
            await Select(cut, agent, second);
        }
        Assert.True(token.IsCancellationRequested);
        release.SetResult();
        await old;
        Assert.Null(tokenFailure);
        Assert.Equal(1, callbacks);
        Assert.True(signaled);
        Assert.Throws<ObjectDisposedException>(() => {
            _ = token.WaitHandle;
        });
        Assert.Equal(0, effects.SendCalls);
        Assert.DoesNotContain("PRIVATE_DELAYED_VOICE_FAILURE", cut.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Created_thread_advances_target_and_clears_old_composer_and_voice() {
        var (service, reads, original, first, second) = Reads();
        var agent = original with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = true }) };
        reads.Agents = [agent];
        var creates = 0;
        reads.CreateThread = id => {
            Assert.Equal(agent.Id, id);
            creates++;
            return Task.FromResult(second);
        };
        using var context = Context(service, out _);
        context.Services.AddSingleton(DispatchProxy.Create<IAgentVoiceService, EffectsProxy>());
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).DraftPromptChanged.InvokeAsync("Old composer"));
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        Assert.True(Workspace(cut).IsVoiceRecording);
        var generation = Workspace(cut).SelectionGeneration;
        Task OpenThreadAsync() => cut.InvokeAsync(() => Workspace(cut).NavigationIntent.InvokeAsync(new(generation,
            CanDoItAll.AgentFramework.UI.Chat.AgentChatNavigationAction.NewThread)));
        await OpenThreadAsync();
        Assert.Equal(first.Id, Workspace(cut).Session!.Id);
        Assert.Equal("Old composer", Workspace(cut).DraftPrompt);
        Assert.Equal(0, creates);
        await cut.InvokeAsync(() => Workspace(cut).DraftPromptChanged.InvokeAsync(string.Empty));
        await OpenThreadAsync();
        Assert.Equal(second.Id, Workspace(cut).Session!.Id);
        Assert.True(Workspace(cut).SelectionGeneration > generation);
        Assert.Empty(Workspace(cut).DraftPrompt);
        Assert.False(Workspace(cut).IsVoiceRecording);
        Assert.False(Workspace(cut).IsBusy);
        Assert.Equal(1, creates);
    }

    [Fact]
    public async Task Full_mode_accepts_session_changes_and_parent_echo_without_duplicate_agent_observation() {
        var (service, reads) = AgentChatSessionTests.CreateReads();
        var agent = CreateAgent();
        var first = CreateSession(agent.Id);
        var second = CreateSession(agent.Id) with { Title = "Second thread" };
        reads.Agents = [agent];
        reads.Workspace = (_, id, _) => Task.FromResult(CreateWorkspace(agent.Id, id == first.Id ? first : second));
        using var context = Context(service, out _);
        var accepted = new List<AgentDefinition?>();
        var cut = context.Render<AgentChatPanel>(p => p.Add(x => x.PreferredAgentId, agent.Id)
            .Add(x => x.PreferredSessionId, first.Id).Add(x => x.SelectedAgentChanged, value => accepted.Add(value)));
        await Select(cut, agent, second);
        Assert.Equal(second.Id, Workspace(cut).Session!.Id);
        await Select(cut, agent, second);
        Assert.Equal(2, reads.WorkspaceCalls);
        Assert.Single(accepted);
        reads.Agents = [agent with { Name = "Updated metadata" }];
        await cut.InvokeAsync(() => Workspace(cut).NavigationIntent.InvokeAsync(new(
            Workspace(cut).Navigation!.Generation, CanDoItAll.AgentFramework.UI.Chat.AgentChatNavigationAction.Refresh)));
        Assert.Equal("Updated metadata", accepted[^1]!.Name);
        Assert.Equal(2, accepted.Count);
    }

    [Fact]
    public async Task Late_rename_keeps_the_captured_target_and_cannot_refresh_the_new_thread() {
        var (service, reads, agent, first, second) = Reads();
        var pending = new TaskCompletionSource<ChatSessionRecord>();
        var mutations = new List<(Guid Agent, Guid Session, string Title)>();
        reads.Rename = (id, session, title) => {
            mutations.Add((id, session, title));
            return pending.Task;
        };
        using var context = Context(service, out _);
        var cut = Render(context, agent, first);
        var rename = cut.InvokeAsync(() => Workspace(cut).SessionTitleChanged.InvokeAsync("  Captured title  "));
        await Select(cut, agent, second);
        pending.SetResult(first with { Title = "Captured title" });
        await rename;
        Assert.Equal((agent.Id, first.Id, "Captured title"), Assert.Single(mutations));
        Assert.Equal(first.Title, reads.ExpectedRenameTitle);
        Assert.Equal(2, reads.WorkspaceCalls);
        Assert.Equal(second.Id, Workspace(cut).Session!.Id);
        Assert.False(Workspace(cut).IsBusy);
    }

    [Fact]
    public async Task Conflicting_rename_keeps_displayed_session_without_refresh_or_retry() {
        var (service, reads, agent, first, _) = Reads();
        var calls = 0;
        reads.Rename = (_, _, _) => {
            calls++;
            throw new ChatSessionTitleConflictException(first.Id);
        };
        using var context = Context(service, out _);
        var cut = Render(context, agent, first);

        var editor = cut.FindComponent<Editable<ChatThreadTitleDraft>>();
        var draft = editor.Instance.Item;
        Assert.NotNull(draft);
        draft.Title = "Proposed title";
        await cut.InvokeAsync(() => editor.Instance.ItemChanged.InvokeAsync(draft));

        Assert.Equal(1, calls);
        Assert.Equal(first.Title, reads.ExpectedRenameTitle);
        Assert.Equal(first.Title, Workspace(cut).Session!.Title);
        Assert.Equal("Proposed title", editor.Instance.Item?.Title);
        Assert.Equal(1, reads.WorkspaceCalls);
        Assert.False(Workspace(cut).IsBusy);
        Assert.Contains(context.Services.GetRequiredService<NotificationService>().Messages,
            message => message.Detail.Contains("Reload before trying again", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Old_execution_completion_cannot_clear_the_new_operation() {
        var (service, reads, agent, first, second) = Reads();
        using var context = Context(service, out var effects);
        var old = new TaskCompletionSource<AgentChatRunResult>();
        var current = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(old);
        effects.Sends.Enqueue(current);
        var detached = new DetachedLogger();
        context.Services.AddSingleton<ILogger<AgentChatPanel>>(detached);
        var cut = Render(context, agent, first);
        await Send(cut, "Old prompt");
        await Select(cut, agent, second);
        await Send(cut, "Current prompt");
        old.SetResult(CreateRunResult(agent.Id, first.Id));
        await detached.Observed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cut.InvokeAsync(() => { });
        Assert.True(Workspace(cut).IsBusy);
        Assert.Equal("Current prompt", Workspace(cut).PendingUserPrompt);
        Assert.Equal(second.Id, Workspace(cut).Session!.Id);
        Assert.Equal(2, effects.SendCalls);
        Assert.Equal(2, reads.WorkspaceCalls);
        current.SetResult(CreateRunResult(agent.Id, second.Id));
        cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Replacing_or_disposing_the_panel_closes_only_its_runtime_dialog(bool dispose) {
        var (service, reads, agent, first, second) = Reads();
        var run = CreateRunningRun(agent.Id, first.Id);
        reads.Workspace = (_, id, _) => Task.FromResult(CreateWorkspace(agent.Id, id == first.Id ? first : second, id == first.Id ? run : null));
        reads.Detail = (_, _) => Task.FromResult(new ExecutionRunDetail(run, first, [], []));
        using var context = Context(service, out _);
        var cut = Render(context, agent, first);
        var dialogs = context.Services.GetRequiredService<DialogService>();
        _ = dialogs.OpenAsync("Unrelated", _ => builder => builder.AddContent(0, "Keep this overlay"));
        const string runtimeButton = "[data-testid='agents-chat-open-runtime-details']";
        await cut.WaitForAssertionAsync(() => Assert.False(cut.Find(runtimeButton).HasAttribute("disabled")));
        await cut.Find(runtimeButton).ClickAsync();
        await cut.InvokeAsync(() => Assert.Equal(new[] { "Unrelated", "Runtime details" }, dialogs.Dialogs.Select(dialog => dialog.Title)));
        if (dispose) {
            await cut.InvokeAsync(() => cut.Instance.DisposeAsync().AsTask());
        } else {
            await Select(cut, agent, second);
        }
        await cut.InvokeAsync(() => Assert.Equal("Unrelated", Assert.Single(dialogs.Dialogs).Title));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Hiding_or_minimizing_stops_only_that_windows_recording_and_preserves_the_draft(bool minimize) {
        var (service, reads, original, first, second) = Reads();
        var agent = original with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = true }) };
        reads.Agents = [agent];
        using var context = Context(service, out var effects);
        context.Services.AddSingleton(DispatchProxy.Create<IAgentVoiceService, EffectsProxy>());
        var window = RenderFocusedChatWindow(context, agent, first);
        var cut = window.FindComponent<AgentChatPanel>();
        var other = RenderFocusedChatWindow(context, agent, second).FindComponent<AgentChatPanel>();
        await cut.InvokeAsync(() => Workspace(cut).DraftPromptChanged.InvokeAsync("Keep this draft"));
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        var owner = Assert.Single(context.JSInterop.Invocations["CanDoItAll.agentFramework.voice.startRecordingForOwner"]).Arguments[0];
        await other.InvokeAsync(() => Workspace(other).VoiceRecordingToggled.InvokeAsync());
        Assert.True(Workspace(cut).IsVoiceRecording);

        window.Render(p => p.Add(w => w.State, new() { IsVisible = minimize, IsMinimized = minimize }));

        Assert.Equal(owner, Assert.Single(context.JSInterop.Invocations["CanDoItAll.agentFramework.voice.disposeOwner"]).Arguments[0]);
        Assert.False(Workspace(cut).IsVoiceRecording);
        Assert.False(Workspace(cut).IsVoiceModeEnabled);
        Assert.True(Workspace(other).IsVoiceRecording);
        window.Render(p => p.Add(w => w.State, new() { IsVisible = true }));
        Assert.Equal("Keep this draft", Workspace(cut).DraftPrompt);
        Assert.False(Workspace(cut).IsVoiceRecording);
        Assert.Equal(0, effects.SendCalls);
    }

    [Theory]
    [InlineData(false, null, false)]
    [InlineData(true, null, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public async Task Voice_honors_workspace_and_agent_delivery_preferences(bool workspace, bool? agentChoice, bool send) {
        var (service, reads, original, first, _) = Reads();
        var agent = original with {
            ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() {
                CanUseVoiceMode = true,
                Routing = new() { AutoSendRecording = agentChoice, Speech = new() }
            })
        };
        reads.Agents = [agent];
        using var context = Context(service, out var effects);
        var voice = DispatchProxy.Create<IAgentVoiceService, EffectsProxy>();
        ((EffectsProxy)voice).Microphone.Settings.AutoSendRecording = workspace;
        ((EffectsProxy)voice).Transcription.SetResult(new("spoken", "fixture"));
        context.Services.AddSingleton(voice);
        context.JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = "AA==" });
        var completion = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(completion);
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        Assert.Contains(send ? "Stop to send" : "Stop to add to draft", Workspace(cut).VoiceStatusText);
        Assert.Empty(effects.Requests);
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        Assert.Equal(send ? 1 : 0, effects.SendCalls);
        if (send) {
            Assert.Equal("spoken", Assert.Single(effects.Requests).Prompt);
            Assert.Empty(Workspace(cut).DraftPrompt);
            completion.SetResult(CreateRunResult(agent.Id, first.Id));
            cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
        } else {
            Assert.Equal("spoken", Workspace(cut).DraftPrompt);
        }
    }

    [Theory]
    [InlineData("Typed", "spoken", "Typed spoken", false)]
    [InlineData("", " ", "", false)]
    [InlineData("Typed", "", "Typed", false)]
    [InlineData("", "spoken", "spoken", true)]
    public async Task Voice_preserves_existing_text_and_attachments_for_review(string text, string speech, string expected, bool attach) {
        var (service, reads, original, first, _) = Reads();
        var agent = original with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = true }) };
        reads.Agents = [agent];
        using var context = Context(service, out var effects);
        var voice = DispatchProxy.Create<IAgentVoiceService, EffectsProxy>();
        ((EffectsProxy)voice).Microphone.Settings.AutoSendRecording = true;
        ((EffectsProxy)voice).Transcription.SetResult(new(speech, "fixture"));
        context.Services.AddSingleton(voice);
        var staging = DispatchProxy.Create<IAgentChatAttachmentStagingService, EffectsProxy>();
        ((EffectsProxy)staging).Upload.SetResult(new("uploads/prepared.png", "image/png", 3));
        context.Services.AddSingleton(staging);
        context.JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = Convert.ToBase64String([1, 2, 3]) });
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).DraftPromptChanged.InvokeAsync(text));
        if (attach) {
            await cut.InvokeAsync(() => Workspace(cut).AttachmentFilesSelected.InvokeAsync(new InputFileChangeEventArgs([new FixtureFile()])));
        }
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        Assert.Equal(expected, Workspace(cut).DraftPrompt);
        if (attach) {
            Assert.Equal("uploads/prepared.png", Assert.Single(Workspace(cut).DraftAttachmentPaths));
        }
        Assert.Equal(0, effects.SendCalls);
        Assert.False(Workspace(cut).IsVoiceTranscribing);
    }

    [Fact]
    public async Task Voice_revocation_in_another_editor_cannot_submit_a_late_transcript_from_the_current_window() {
        var (service, reads, original, first, _) = Reads();
        var agent = original with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = true }) };
        reads.Agents = [agent];
        using var context = Context(service, out var effects);
        var voiceService = DispatchProxy.Create<IAgentVoiceService, EffectsProxy>();
        context.Services.AddSingleton(voiceService);
        var voice = (EffectsProxy)voiceService;
        context.JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = Convert.ToBase64String([1, 2, 3]) });
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        var transcription = cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        await cut.WaitForAssertionAsync(() => Assert.NotNull(voice.CheckAccess));
        reads.Agents = [agent with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = false }) }];
        var failure = await Assert.ThrowsAsync<AgentVoiceException>(() => voice.CheckAccess!(CancellationToken.None).AsTask());
        Assert.Equal(AgentVoiceFailureKind.AccessDenied, failure.Kind);
        voice.Transcription.SetResult(new("STALE_UNAUTHORIZED_TRANSCRIPT", "fixture"));
        await transcription;
        Assert.Equal(0, effects.SendCalls);
        Assert.Empty(Workspace(cut).DraftPrompt);
        Assert.DoesNotContain("STALE_UNAUTHORIZED_TRANSCRIPT", cut.Markup, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Obsolete_transcription_does_not_send_or_clear_new_recording_and_cleans_the_browser_owner(bool changeAgent) {
        var (service, reads, original, first, second) = Reads();
        var agent = original with { ConfigurationJson = AgentVoiceAccessMetadata.Write("{}", new() { CanUseVoiceMode = true }) };
        var targetAgent = changeAgent ? agent with { Id = Guid.NewGuid() } : agent;
        var targetThread = second with { AgentId = targetAgent.Id };
        reads.Agents = changeAgent ? [agent, targetAgent] : [agent];
        reads.Workspace = (id, session, _) => Task.FromResult(CreateWorkspace(id, session == first.Id ? first : targetThread));
        using var context = Context(service, out var effects);
        context.Services.AddSingleton(DispatchProxy.Create<IAgentVoiceService, EffectsProxy>());
        var voice = (EffectsProxy)context.Services.GetRequiredService<IAgentVoiceService>();
        voice.Microphone.Settings.AutoSendRecording = true;
        context.JSInterop.Setup<BrowserVoiceRecording>("CanDoItAll.agentFramework.voice.stopRecordingForOwner", _ => true)
            .SetResult(new() { Base64 = Convert.ToBase64String([1, 2, 3]) });
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        voice.ReadTranscription = _ => {
            started.SetResult();
            return voice.Transcription.Task;
        };
        var transcription = cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await cut.WaitForAssertionAsync(() => Assert.True(Workspace(cut).IsVoiceTranscribing));
        await Select(cut, targetAgent, targetThread);
        await cut.InvokeAsync(() => Workspace(cut).VoiceRecordingToggled.InvokeAsync());
        await cut.WaitForAssertionAsync(() => Assert.True(Workspace(cut).IsVoiceRecording));
        voice.Transcription.SetResult(new("Obsolete spoken prompt", "fixture"));
        await transcription;
        Assert.True(Workspace(cut).IsVoiceRecording);
        Assert.False(Workspace(cut).IsVoiceTranscribing);
        Assert.Equal("Recording · Speak now · Stop to send", Workspace(cut).VoiceStatusText);
        Assert.Equal(0, effects.SendCalls);
        Assert.Contains(context.JSInterop.Invocations, call => call.Identifier == "CanDoItAll.agentFramework.voice.disposeOwner");
    }

    [Fact]
    public async Task Old_artifact_read_cannot_stage_paths_after_thread_replacement() {
        var (service, reads, agent, first, second) = Reads();
        var run = CreateRunningRun(agent.Id, first.Id) with { State = ExecutionState.Completed };
        var detail = new ExecutionRunDetail(run, first, [], []) {
            Artifacts = [new(Guid.NewGuid(), run.Id, "text", "Old", "artifacts/old.txt", "text/plain", "fixture", "old", DateTimeOffset.UtcNow)]
        };
        var pending = new TaskCompletionSource<ExecutionRunDetail>();
        var calls = 0;
        reads.Workspace = (_, id, _) => Task.FromResult(CreateWorkspace(agent.Id, id == first.Id ? first : second, id == first.Id ? run : null));
        reads.Detail = (_, _) => ++calls == 1 ? Task.FromResult(detail) : pending.Task;
        using var context = Context(service, out _);
        var cut = Render(context, agent, first);
        var staging = cut.InvokeAsync(() => Workspace(cut).AttachmentRequested.InvokeAsync());
        await Select(cut, agent, second);
        pending.SetResult(detail);
        await staging;
        Assert.Equal(second.Id, Workspace(cut).Session!.Id);
        Assert.Empty(Workspace(cut).DraftAttachmentPaths);
    }

    [Fact]
    public async Task Favorite_and_switch_results_from_an_owned_closed_dialog_cannot_replace_the_new_target() {
        var (service, reads, agent, first, second) = Reads();
        reads.Editor = id => Task.FromResult(new AgentEditorModel { Id = id, Tags = [] });
        var save = new TaskCompletionSource<Guid>();
        var mutations = 0;
        reads.SaveAgent = editor => {
            Assert.Equal(agent.Id, editor.Id);
            Assert.Contains(editor.Tags, AgentSpecialTags.IsFavorite);
            mutations++;
            return save.Task;
        };
        using var context = Context(service, out _);
        var cut = Render(context, agent, first);
        await cut.InvokeAsync(() => Workspace(cut).NavigationIntent.InvokeAsync(new(Workspace(cut).SelectionGeneration,
            CanDoItAll.AgentFramework.UI.Chat.AgentChatNavigationAction.SwitchAgent)));
        var dialogs = context.Services.GetRequiredService<DialogService>();
        var dialog = Assert.Single(dialogs.Dialogs);
        var toggle = Assert.IsType<Func<AgentDefinition, Task<AgentDefinition>>>(dialog.Parameters[nameof(AgentSwitchDialog.FavoriteToggled)]);
        var favorite = cut.InvokeAsync(() => toggle(agent));
        await Select(cut, agent, second);
        Assert.Empty(dialogs.Dialogs);
        var catalogReads = reads.CatalogCalls;
        save.SetResult(agent.Id);
        await favorite;
        await cut.InvokeAsync(() => dialogs.CloseAsync(dialog, Guid.NewGuid()));
        Assert.Equal(catalogReads, reads.CatalogCalls);
        Assert.Equal(second.Id, Workspace(cut).Session!.Id);
        Assert.Equal(1, mutations);
        Assert.False(Workspace(cut).IsBusy);
    }

    [Fact]
    public async Task Late_uploaded_image_cannot_stage_into_a_new_target_or_clear_its_busy_state() {
        var (service, _, agent, first, second) = Reads();
        using var context = Context(service, out var effects);
        var staging = DispatchProxy.Create<IAgentChatAttachmentStagingService, EffectsProxy>();
        var files = (EffectsProxy)staging;
        context.Services.AddSingleton(staging);
        var cut = Render(context, agent, first);
        var upload = cut.InvokeAsync(() => Workspace(cut).AttachmentFilesSelected.InvokeAsync(new InputFileChangeEventArgs([new FixtureFile()])));
        await Select(cut, agent, second);
        var current = new TaskCompletionSource<AgentChatRunResult>();
        effects.Sends.Enqueue(current);
        await Send(cut, "New target prompt");
        files.Upload.SetResult(new("uploads/old.png", "image/png", 3));
        await upload;
        Assert.Empty(Workspace(cut).DraftAttachmentPaths);
        Assert.True(Workspace(cut).IsBusy);
        Assert.Equal("New target prompt", Workspace(cut).PendingUserPrompt);
        current.SetResult(CreateRunResult(agent.Id, second.Id));
        cut.WaitForAssertion(() => Assert.False(Workspace(cut).IsBusy));
    }

    private static (IAgentFrameworkWorkspaceService, AgentChatSessionTests.ReadProxy, AgentDefinition, ChatSessionRecord, ChatSessionRecord) Reads() {
        var (service, reads) = AgentChatSessionTests.CreateReads();
        var agent = CreateAgent();
        var first = CreateSession(agent.Id);
        var second = CreateSession(agent.Id) with { Title = "New target" };
        reads.Agents = [agent];
        reads.Workspace = (_, id, _) => Task.FromResult(CreateWorkspace(agent.Id, id == first.Id ? first : second));
        return (service, reads, agent, first, second);
    }

    private static BunitContext Context(IAgentFrameworkWorkspaceService service, out EffectsProxy effects) {
        var orchestrator = DispatchProxy.Create<IAgentChatExecutionOrchestrator, EffectsProxy>();
        effects = (EffectsProxy)orchestrator;
        return CreateContext(service, orchestrator);
    }

    private static IRenderedComponent<AgentChatPanel> Render(BunitContext context, AgentDefinition agent, ChatSessionRecord session)
        => context.Render<AgentChatPanel>(p => p.Add(x => x.PreferredAgentId, agent.Id).Add(x => x.PreferredSessionId, session.Id));

    private static Task Select(IRenderedComponent<AgentChatPanel> cut, AgentDefinition agent, ChatSessionRecord session)
        => cut.InvokeAsync(() => cut.Render(p => p.Add(x => x.PreferredAgentId, agent.Id).Add(x => x.PreferredSessionId, session.Id)));

    private static ChatWorkspacePanel Workspace(IRenderedComponent<AgentChatPanel> cut) => cut.FindComponent<ChatWorkspacePanel>().Instance;

    private static async Task Send(IRenderedComponent<AgentChatPanel> cut, string prompt) {
        await cut.InvokeAsync(() => Workspace(cut).DraftPromptChanged.InvokeAsync(prompt));
        await cut.InvokeAsync(() => Workspace(cut).SendRequested.InvokeAsync());
    }

    public class EffectsProxy : DispatchProxy {
        internal BrowserMicrophoneFixture Microphone { get; } = new();
        private readonly AgentExecutionActivityStreamId activityPartition = CreateActivityStreamId();
        public Queue<TaskCompletionSource<AgentChatRunResult>> Sends { get; } = [];
        public TaskCompletionSource<AgentChatRunResult> Approval { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Func<Guid, Guid, Guid, CancellationToken, (AgentExecutionActivityStreamId StreamId, Task<ExecutionRunDetail> Completion)>? CancelPending { get; set; }
        public TaskCompletionSource<AgentVoiceTranscriptionResult> Transcription { get; } = new();
        public Func<CancellationToken, Task<AgentVoiceTranscriptionResult>>? ReadTranscription { get; set; }
        public Func<CancellationToken, ValueTask>? CheckAccess { get; private set; }
        public TaskCompletionSource<AgentChatAttachmentStagingResult> Upload { get; set; } = new();
        public int SendCalls { get; private set; }
        public List<AgentChatSendRequest> Requests { get; } = [];
        public AgentExecutionActivityStreamId CreateOperationStream()
            => new(activityPartition.DatabaseProfileId, activityPartition.WorkspaceScope,
                activityPartition.DatabaseProfileGeneration, AgentExecutionOperationId.New());

        protected override object? Invoke(MethodInfo? method, object?[]? args) {
            switch (method?.Name) {
                case nameof(IAgentChatExecutionOrchestrator.StartApprovalContinuation):
                    return new AgentChatOperationHandle(CreateOperationStream(), Approval.Task);
                case nameof(IAgentChatExecutionOrchestrator.StartPendingApprovalCancellation):
                    return (CancelPending ?? throw new NotSupportedException(method.Name))(
                        (Guid)args![0]!, (Guid)args[1]!, (Guid)args[2]!, (CancellationToken)args[3]!);
                case nameof(IAgentChatExecutionOrchestrator.StartSendMessage):
                    SendCalls++;
                    Requests.Add((AgentChatSendRequest)args![0]!);
                    return new AgentChatOperationHandle(CreateOperationStream(), Sends.Dequeue().Task);
                case nameof(IAgentVoiceService.GetSettingsAsync):
                    return Task.FromResult(Microphone.Settings);
                case nameof(IAgentVoiceService.PrepareMicrophoneAsync):
                    return Microphone.PrepareAsync((AgentVoiceAccessSettings?)args![0], (CancellationToken)args[2]!);
                case nameof(IAgentVoiceService.TranscribeAsync):
                    CheckAccess = ((AgentVoiceTranscriptionRequest)args![0]!).RevalidateAsync;
                    return ReadTranscription?.Invoke(args!.OfType<CancellationToken>().Single()) ?? Transcription.Task;
                case nameof(IAgentChatAttachmentStagingService.StageImageAsync):
                    return Upload.Task;
                default:
                    throw new NotSupportedException(method?.Name);
            }
        }
    }

    private sealed class FixtureFile : IBrowserFile {
        public string Name => "fixture.png";
        public DateTimeOffset LastModified => DateTimeOffset.UnixEpoch;
        public long Size => 3;
        public string ContentType => "image/png";
        public Stream OpenReadStream(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new MemoryStream([1, 2, 3]);
    }

    private sealed class DetachedLogger : ILogger<AgentChatPanel> {
        public TaskCompletionSource Observed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
            if (formatter(state, exception).Contains("outside its original target", StringComparison.Ordinal)) {
                Observed.TrySetResult();
            }
        }
    }
}
