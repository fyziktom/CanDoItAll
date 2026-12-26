using Bunit;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Rendering;
using CanDoItAll.Modules.AgentFramework;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class AgentEditorCommandLifetimeTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Reset_ignores_late_save_completion(bool fail) {
        var probe = AgentEditorLoadCharacterizationTests.CreateProbe(out var workspace);
        await using var harness = await AgentEditorLoadCharacterizationTests.CreateHarnessAsync(workspace, probe);
        workspace = harness.Context.Services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(false)).First();
        var pending = new TaskCompletionSource<AgentDefinition>();
        var saveStarted = ObserveSave(probe, _ => pending.Task);
        var completions = new List<AgentDetailsDialogResult>();
        var cut = harness.Context.Render<AgentDetailsDialog>(parameters => parameters
            .Add(component => component.AgentId, agent.Id)
            .Add(component => component.InitialProviders, Array.Empty<ProviderProfile>())
            .Add(component => component.Saved, EventCallback.Factory.Create<AgentDetailsDialogResult>(this, completions.Add)));
        cut.WaitForElement("[data-testid='agents-catalog-name']");
        var submitted = cut.Find("form").SubmitAsync();
        await saveStarted.WaitAsync(TimeSpan.FromSeconds(10));
        cut.FindComponent<StickyActionFooter>().FindAll("button").Single(button => button.TextContent.Trim() == "Clear").Click();
        cut.WaitForAssertion(() => Assert.Null(((AgentEditorModel)cut.FindComponent<EditForm>().Instance.EditContext!.Model).Id));
        var resetContext = cut.FindComponent<EditForm>().Instance.EditContext;
        await cut.InvokeAsync(() => Complete(pending, agent, fail));
        await submitted;
        Assert.Same(resetContext, cut.FindComponent<EditForm>().Instance.EditContext);
        Assert.True(cut.Instance.CurrentTarget.IsNew);
        Assert.Empty(completions);
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<NotificationService>().Messages,
            message => message.Detail?.Contains("Delayed save failure", StringComparison.Ordinal) == true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Dispose_ignores_late_save_completion(bool fail) {
        var probe = AgentEditorLoadCharacterizationTests.CreateProbe(out var workspace);
        await using var harness = await AgentEditorLoadCharacterizationTests.CreateHarnessAsync(workspace, probe);
        workspace = harness.Context.Services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(false)).First();
        var pending = new TaskCompletionSource<AgentDefinition>();
        var saveStarted = ObserveSave(probe, _ => pending.Task);
        var completions = new List<AgentDetailsDialogResult>();
        var cut = harness.Context.Render<AgentDetailsDialog>(parameters => parameters
            .Add(component => component.AgentId, agent.Id)
            .Add(component => component.InitialProviders, Array.Empty<ProviderProfile>())
            .Add(component => component.Saved, EventCallback.Factory.Create<AgentDetailsDialogResult>(this, completions.Add)));
        cut.WaitForElement("[data-testid='agents-catalog-name']");
        var submitted = cut.Find("form").SubmitAsync();
        await saveStarted.WaitAsync(TimeSpan.FromSeconds(10));
        await cut.InvokeAsync(async () => {
            await cut.Instance.DisposeAsync();
            Complete(pending, agent, fail);
        });
        await submitted;
        Assert.Empty(completions);
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<NotificationService>().Messages,
            message => message.Summary is "Agent saved" or "Agent save failed" or "Agent save could not be confirmed");
    }

    [Fact]
    public async Task Save_snapshots_draft_and_preserves_later_edits() {
        var probe = AgentEditorLoadCharacterizationTests.CreateProbe(out var workspace);
        await using var harness = await AgentEditorLoadCharacterizationTests.CreateHarnessAsync(workspace, probe);
        workspace = harness.Context.Services.GetRequiredService<IAgentFrameworkWorkspaceService>();
        var agent = (await workspace.ListAgentsAsync(false)).First();
        var pending = new TaskCompletionSource<AgentDefinition>();
        var saveStarted = ObserveSave(probe, _ => pending.Task);
        var cut = harness.Context.Render<AgentDetailsDialog>(parameters => parameters
            .Add(component => component.AgentId, agent.Id)
            .Add(component => component.InitialProviders, Array.Empty<ProviderProfile>()));
        cut.WaitForElement("[data-testid='agents-catalog-name']").Input("Submitted name");
        var context = cut.FindComponent<EditForm>().Instance.EditContext;
        var submitted = cut.Find("form").SubmitAsync();
        var request = await saveStarted.WaitAsync(TimeSpan.FromSeconds(10));
        cut.Find("[data-testid='agents-catalog-name']").Input("Later edit");
        var submittedNameAfterEdit = request.Name;
        await cut.InvokeAsync(() => pending.SetResult(agent));
        await submitted;
        Assert.Equal("Submitted name", submittedNameAfterEdit);
        Assert.Same(context, cut.FindComponent<EditForm>().Instance.EditContext);
        Assert.Equal("Later edit", ((AgentEditorModel)context!.Model).Name);
        Assert.Equal(agent.UpdatedAtUtc, ((AgentEditorModel)context.Model).ExpectedUpdatedAtUtc);
    }

    [Fact]
    public async Task Target_echo_after_first_save_retains_session_and_later_edits() {
        var probe = AgentEditorLoadCharacterizationTests.CreateProbe(out var workspace);
        await using var harness = await AgentEditorLoadCharacterizationTests.CreateHarnessAsync(workspace, probe);
        var host = harness.Context.Render<AgentEditorTargetEchoHost>();
        var cut = host.FindComponent<AgentDetailsDialog>();
        const string nameSelector = "[data-testid='agents-catalog-name']";
        cut.WaitForElement(nameSelector);
        await cut.InvokeAsync(() => cut.Find(nameSelector).InputAsync(new ChangeEventArgs { Value = "Echo submitted" }));
        var pending = new TaskCompletionSource();
        var saveStarted = ObserveSave(probe, async request => {
            await pending.Task;
            return await probe.Target.SaveAgentDefinitionAsync(request);
        });
        var context = cut.FindComponent<EditForm>().Instance.EditContext;
        Assert.Equal("Echo submitted", Assert.IsType<AgentEditorModel>(context!.Model).Name);
        var submitted = cut.InvokeAsync(() => cut.Find("form").SubmitAsync());
        try {
            if (await Task.WhenAny(saveStarted, submitted).WaitAsync(TimeSpan.FromSeconds(10)) == submitted) {
                await submitted;
                Assert.Fail("The form completed before the workspace received the save request.");
            }
            Assert.Equal("Echo submitted", (await saveStarted).Name);
            await cut.InvokeAsync(() => cut.Find(nameSelector).InputAsync(new ChangeEventArgs { Value = "Echo later edit" }));
        } finally {
            await cut.InvokeAsync(() => pending.TrySetResult());
        }
        await submitted;
        cut.WaitForAssertion(() => Assert.NotNull(host.Instance.AgentId));
        cut.WaitForElement(nameSelector);
        Assert.Equal(host.Instance.AgentId, cut.Instance.CurrentTarget.AgentId);
        Assert.Same(context, cut.FindComponent<EditForm>().Instance.EditContext);
        Assert.Equal("Echo later edit", ((AgentEditorModel)context.Model).Name);
        Assert.NotNull(((AgentEditorModel)context.Model).ExpectedUpdatedAtUtc);
        Assert.Equal(1, host.Instance.Completions);
    }

    [Fact]
    public async Task Reset_cancels_an_inflight_save_without_an_unconfirmed_write_warning() {
        var probe = AgentEditorLoadCharacterizationTests.CreateProbe(out var workspace);
        await using var harness = await AgentEditorLoadCharacterizationTests.CreateHarnessAsync(workspace, probe);
        var pending = new TaskCompletionSource<AgentDefinition>();
        var saveStarted = ObserveSave(probe, _ => pending.Task);
        var cut = harness.Context.Render<AgentDetailsDialog>(parameters => parameters
            .Add(component => component.InitialProviders, Array.Empty<ProviderProfile>()));
        cut.WaitForElement("[data-testid='agents-catalog-name']").Input("Cancelled editor");
        var submitted = cut.Find("form").SubmitAsync();
        await saveStarted.WaitAsync(TimeSpan.FromSeconds(10));
        await cut.FindComponent<StickyActionFooter>().FindAll("button")
            .Single(button => button.TextContent.Trim() == "Clear").ClickAsync();
        Assert.True(probe.SaveToken.IsCancellationRequested);
        await cut.InvokeAsync(() => pending.SetCanceled(probe.SaveToken));
        await submitted;
        Assert.Empty(cut.FindAll("[data-testid='agents-editor-write-unconfirmed']"));
        Assert.False(cut.Find("[data-testid='agents-catalog-save']").HasAttribute("disabled"));
        Assert.DoesNotContain(harness.Context.Services.GetRequiredService<NotificationService>().Messages,
            message => message.Summary is "Agent save failed" or "Agent save could not be confirmed");
    }

    private static Task<AgentEditorModel> ObserveSave(AgentEditorWorkspaceProbe probe,
        Func<AgentEditorModel, Task<AgentDefinition>> save) {
        var started = new TaskCompletionSource<AgentEditorModel>(TaskCreationOptions.RunContinuationsAsynchronously);
        probe.Save = request => {
            started.SetResult(request);
            return save(request);
        };
        return started.Task;
    }

    private static void Complete(TaskCompletionSource<AgentDefinition> pending, AgentDefinition accepted, bool fail) {
        if (fail) {
            pending.SetException(new InvalidOperationException("Delayed save failure."));
        } else {
            pending.SetResult(accepted);
        }
    }
}
