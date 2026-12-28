using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Projects.Pages.Components;
using CanDoItAll.Projects.UiSandbox;
using CanDoItAll.SharedKernel;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.ProjectsUi;

public sealed class ProjectEditorSurfaceTests {
    [Fact]
    public async Task A_navigation_denied_by_another_guard_clears_the_prompt_without_approving_a_future_close() {
        using var context = Context();
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        var draft = NewDraft();
        var cut = Render(context, draft);
        cut.Render(parameters => parameters.Add(component => component.ObserveNavigation, true)
            .Add(component => component.IsSameEditorRoute, _ => false));
        var deny = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var blocker = navigation.RegisterLocationChangingHandler(async change => {
            await deny.Task;
            change.PreventNavigation();
        });

        await cut.InvokeAsync(() => navigation.NavigateTo("/agents"));
        cut.WaitForElement("[data-testid='project-dirty-close']");
        deny.SetResult();
        cut.WaitForAssertion(() => Assert.Empty(cut.FindAll("[data-testid='project-dirty-close']")));
        var closing = cut.InvokeAsync(() => cut.Instance.RequestLeaveAsync());
        await cut.WaitForElement("[data-testid='project-dirty-continue']").ClickAsync(new());
        Assert.False(await closing);
        Assert.Same(draft, cut.Instance.Draft);
    }

    [Fact]
    public async Task A_late_comparison_result_invalidates_an_older_leave_decision_without_changing_the_native_form() {
        using var context = Context();
        var original = ProjectDefinitionReviewTests.Original();
        var draft = new ProjectEditorDraft(ProjectEditorDraft.CreateModel(original), original: original);
        draft.InspectCurrent(ProjectDefinitionReviewTests.Current(original, original.Scalars with { Name = "Peer project name" }));
        draft.BeginMerge();
        var cut = Render(context, draft);
        long nativeRevision = draft.EditRevision;
        var leaving = cut.InvokeAsync(() => cut.Instance.RequestLeaveAsync());
        cut.WaitForElement("[data-testid='project-dirty-close']");

        await cut.InvokeAsync(() => cut.Find("[data-testid='project-merge-name-result']").InputAsync(new() { Value = "Later comparison result" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-dirty-discard']").ClickAsync(new()));

        Assert.False(await leaving);
        Assert.Equal(original.Scalars.Name, draft.Model.Name);
        Assert.Equal(nativeRevision, draft.EditRevision);
        Assert.Equal("Later comparison result", draft.Definition.Review!.Name.Result);
    }

    [Theory]
    [InlineData(ProjectEditorMutationState.Ready)]
    [InlineData(ProjectEditorMutationState.Saving)]
    [InlineData(ProjectEditorMutationState.SaveOutcomeUnknown)]
    public async Task Dirty_close_requires_a_current_explicit_discard_without_resolving_the_native_operation(ProjectEditorMutationState mutation) {
        using var context = Context();
        var draft = NewDraft();
        draft.Mutation = mutation;
        var cut = Render(context, draft);
        int closes = 0;
        cut.Render(p => p.Add(x => x.Close, () => closes++));
        var originalContext = draft.EditContext;

        var close = cut.InvokeAsync(() => cut.Find("[data-testid='project-modal-close-button']").ClickAsync(new()));
        cut.WaitForElement("[data-testid='project-dirty-close']", TimeSpan.FromSeconds(2));
        Assert.Equal(0, closes);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-dirty-continue']").ClickAsync(new()));
        await close;
        Assert.Equal(0, closes);
        Assert.Same(originalContext, draft.EditContext);

        close = cut.InvokeAsync(() => cut.Find("[data-testid='project-modal-close-button']").ClickAsync(new()));
        cut.WaitForElement("[data-testid='project-dirty-close']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Later input during leave decision" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-dirty-discard']").ClickAsync(new()));
        await close;
        Assert.Equal(0, closes);
        Assert.Equal("Later input during leave decision", draft.Model.Name);

        close = cut.InvokeAsync(() => cut.Find("[data-testid='project-modal-close-button']").ClickAsync(new()));
        cut.WaitForElement("[data-testid='project-dirty-close']");
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-dirty-discard']").ClickAsync(new()));
        await close;
        Assert.Equal(1, closes);
        Assert.Equal(mutation, draft.Mutation);
        Assert.Null(draft.Acknowledgement);
    }

    [Fact]
    public async Task Submit_snapshots_before_held_browser_validation_and_retired_forms_cannot_dispatch() {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var inspection = context.JSInterop.SetupModule("./_content/CanDoItAll.Projects.UI/project-editor.js")
            .Setup<ProjectFormValidity>("inspect", _ => true);
        context.Services.AddCanDoItAllBaseLib();
        var draft = NewDraft();
        ProjectEditorSubmission? received = null;
        var cut = Render(context, draft);
        cut.Render(p => p.Add(x => x.Save, submitted => received = submitted));
        var pending = cut.InvokeAsync(() => cut.Find("form").SubmitAsync());
        cut.WaitForAssertion(() => Assert.Single(inspection.Invocations));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Later edit" }));
        inspection.SetResult(new(true, null, null));
        await pending;
        Assert.NotNull(received);
        Assert.Equal("Project", received.Model.Name);
        Assert.Equal("Later edit", draft.Model.Name);
        Assert.True(draft.EditRevision > received.EditRevision);

        var retired = Render(context, NewDraft());
        int retiredCalls = 0;
        retired.Render(p => p.Add(x => x.Save, _ => retiredCalls++));
        await retired.Instance.DisposeAsync();
        await retired.InvokeAsync(() => retired.Find("form").SubmitAsync());
        Assert.Equal(0, retiredCalls);
    }

    [Fact]
    public async Task Raw_invalid_date_and_context_survive_every_step_and_overview() {
        using var context = Context();
        var draft = NewDraft();
        var cut = Render(context, draft);
        var date = cut.FindComponents<NativeValueInput<DateTime?>>().First();
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-target-date']").ChangeAsync(new() { Value = "not-a-date" }));
        foreach (int step in Enumerable.Range(0, 5)) {
            await cut.InvokeAsync(() => cut.Render(p => p.Add(x => x.WizardStep, step)));
            Assert.Same(date.Instance, cut.FindComponents<NativeValueInput<DateTime?>>().First().Instance);
            Assert.Same(draft.EditContext, cut.FindComponent<EditForm>().Instance.EditContext);
            Assert.NotEmpty(draft.EditContext.GetValidationMessages(new FieldIdentifier(draft.Model, nameof(draft.Model.TargetDateUtc))));
            Assert.Equal("not-a-date", cut.Find("[data-testid='project-target-date']").GetAttribute("value"));
        }
        await cut.InvokeAsync(() => cut.Render(p => p.Add(x => x.IsEditorMode, false)));
        await cut.InvokeAsync(() => cut.Render(p => p.Add(x => x.IsEditorMode, true)));
        Assert.Same(date.Instance, cut.FindComponents<NativeValueInput<DateTime?>>().First().Instance);
        Assert.False(await cut.InvokeAsync(draft.ValidateAsync));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-target-date']").ChangeAsync(new() { Value = "2026-12-07" }));
        Assert.True(await cut.InvokeAsync(draft.ValidateAsync));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Both_save_actions_validate_the_same_context(bool alternate) {
        using var context = Context();
        var draft = NewDraft();
        draft.Model.Name = string.Empty;
        int calls = 0;
        var cut = Render(context, draft, () => calls++);
        string button = alternate ? "project-save-open-button" : "project-save-button";
        await cut.InvokeAsync(() => cut.Find($"[data-testid='{button}']").ClickAsync(new()));
        Assert.Equal(0, calls);
        Assert.Contains("Project name is required.", cut.Markup);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Žluťoučký 東京" }));
        await cut.InvokeAsync(() => cut.Find($"[data-testid='{button}']").ClickAsync(new()));
        Assert.Equal(1, calls);
        Assert.Equal("Žluťoučký 東京", draft.Model.Name);
    }

    [Fact]
    public async Task Accepted_date_normalization_cannot_replace_later_unfinished_input_or_its_typed_value() {
        using var context = Context();
        var draft = NewDraft();
        var submittedDate = new DateTime(2026, 12, 7, 12, 30, 0, DateTimeKind.Utc);
        draft.Model.TargetDateUtc = submittedDate;
        var cut = Render(context, draft);
        var submitted = draft.Capture();
        var accepted = (await new ProjectsScenarioStore(ProjectsScenario.Empty).SaveAsync(submitted.Model)).Value!;
        accepted = accepted with { TargetDateUtc = submittedDate.Date };
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-target-date']").ChangeAsync(new() { Value = "unfinished-date" }));

        await cut.InvokeAsync(() => draft.Acknowledge(submitted, accepted));

        Assert.Equal(submittedDate, draft.Model.TargetDateUtc);
        Assert.Equal("unfinished-date", cut.Find("[data-testid='project-target-date']").GetAttribute("value"));
        Assert.True(draft.HasPendingInput);
        Assert.False(draft.CanMutate);
        Assert.Equal(accepted.TargetDateUtc, draft.Original!.Scalars.TargetDateUtc);
        Assert.NotEmpty(draft.EditContext.GetValidationMessages(new FieldIdentifier(draft.Model, nameof(draft.Model.TargetDateUtc))));
    }

    [Fact]
    public async Task Owner_ack_keeps_later_edits_and_maps_ids_to_original_rows_after_reorder_and_replacement() {
        using var context = Context();
        var draft = NewDraft();
        draft.Model.Phases = [new() { Name = "first " }, new() { Name = "second " }];
        var first = draft.Model.Phases[0];
        var second = draft.Model.Phases[1];
        var option = draft.Model.Options[0];
        option.OptionName = "C# ";
        var cut = Render(context, draft);
        var submitted = draft.Capture();
        var store = new ProjectsScenarioStore(ProjectsScenario.Empty);
        var result = await store.SaveAsync(submitted.Model);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Later name" }));
        draft.Model.Phases.Remove(first);
        var replacement = new ProjectPhaseEditorModel { Name = "replacement" };
        draft.Model.Phases.Insert(0, replacement);
        second.Goal = "Later goal";
        draft.EditContext.NotifyFieldChanged(new(second, nameof(second.Goal)));
        option.Notes = "Later option notes";
        draft.EditContext.NotifyFieldChanged(new(option, nameof(option.Notes)));
        draft.Acknowledge(submitted, result.Value!);
        Assert.Equal("Later name", draft.Model.Name);
        Assert.Equal("Later goal", second.Goal);
        Assert.Equal("Later option notes", option.Notes);
        Assert.Null(replacement.Id);
        Assert.Null(first.Id);
        Assert.Equal(result.Value!.Phases[1].Id, second.Id);
        Assert.Equal(result.Value.Options[0].Id, option.Id);
        Assert.Equal("second", second.Name);
        Assert.Equal("C#", option.OptionName);
        Assert.Equal(result.Value.Definition, draft.Model.ExpectedDefinition);
        Assert.Same(draft.EditContext, cut.FindComponent<EditForm>().Instance.EditContext);
        var repeated = draft.Capture();
        Assert.Equal(result.Value.Definition, repeated.Model.ExpectedDefinition);
        var secondResult = await store.SaveAsync(repeated.Model);
        Assert.Equal(second.Id, secondResult.Value!.Phases[1].Id);
        Assert.Equal(option.Id, secondResult.Value.Options[0].Id);
        Assert.NotEqual(result.Value.Definition.Revision, secondResult.Value.Definition.Revision);
    }

    [Fact]
    public async Task Typing_back_to_the_submitted_value_is_still_a_newer_field_revision() {
        using var context = Context();
        var draft = NewDraft();
        draft.Model.Name = "  Original  ";
        draft.Model.ExternalNamespace = " Origin ";
        draft.Model.ExternalKey = " Key ";
        var cut = Render(context, draft);
        var submission = draft.Capture();
        var acknowledgement = await new ProjectsScenarioStore(ProjectsScenario.Empty).SaveAsync(submission.Model);
        foreach (string name in new[] { "Changed", "  Original  " }) {
            await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = name }));
        }
        draft.Model.ExternalNamespace = "Later namespace";
        draft.EditContext.NotifyFieldChanged(new(draft.Model, nameof(draft.Model.ExternalNamespace)));
        draft.Acknowledge(submission, acknowledgement.Value!);
        Assert.Equal("  Original  ", draft.Model.Name);
        Assert.Equal("Later namespace", draft.Model.ExternalNamespace);
        Assert.Equal(" Key ", draft.Model.ExternalKey);
    }

    [Fact]
    public void Acknowledged_seed_batch_does_not_clear_new_plans_or_replay_edited_original_plans() {
        var draft = NewDraft();
        var original = new StarterObjectDraft { Title = "Submitted" };
        draft.StarterObjects.Add(original);
        var submission = draft.Capture();
        original.Title = "Later planning edit";
        var later = new StarterObjectDraft { Title = "New plan" };
        draft.StarterObjects.Add(later);
        draft.AcknowledgeSeeds(submission);
        Assert.True(original.IsSeeded);
        Assert.Equal([original, later], draft.StarterObjects);
        Assert.Same(later, Assert.Single(draft.Capture().Seeds).Row);
    }

    [Fact]
    public async Task Foreign_lifetime_ack_is_rejected_before_any_identity_is_adopted() {
        var store = new ProjectsScenarioStore(ProjectsScenario.Portfolio);
        var draft = store.Acquire(ProjectsScenarioStore.RootId);
        var submission = draft.Capture();
        var acknowledgement = (await store.SaveAsync(submission.Model)).Value!;
        var wrong = acknowledgement with {
            Definition = new(new(ProjectsScenarioStore.ProfileId, ProjectsScenarioStore.RootId, Guid.NewGuid()), acknowledgement.Definition.Revision)
        };
        Assert.Throws<InvalidOperationException>(() => draft.Acknowledge(submission, wrong));
        Assert.Null(draft.Acknowledgement);
        Assert.Equal(ProjectsScenarioStore.RootId, draft.Model.ExpectedLifetimeId);
    }

    [Fact]
    public async Task Foreign_profile_ack_is_rejected_before_the_original_expectation_changes() {
        var store = new ProjectsScenarioStore(ProjectsScenario.Portfolio);
        var draft = store.Acquire(ProjectsScenarioStore.RootId);
        var submission = draft.Capture();
        var acknowledgement = (await store.SaveAsync(submission.Model)).Value!;
        var wrong = acknowledgement with {
            Definition = new(new(Guid.NewGuid(), acknowledgement.Project.ProjectId, acknowledgement.Project.LifetimeId), acknowledgement.Definition.Revision)
        };

        Assert.Throws<InvalidOperationException>(() => draft.Acknowledge(submission, wrong));

        Assert.Null(draft.Acknowledgement);
        Assert.Equal(submission.Model.ExpectedDefinition, draft.Model.ExpectedDefinition);
        Assert.Equal(submission.Model.ExpectedProjectAdmission, draft.Model.ExpectedProjectAdmission);
    }

    [Fact]
    public async Task Conflict_surface_shows_current_values_without_replacing_input_and_routes_explicit_recovery_actions() {
        using var context = Context();
        var draft = new ProjectsScenarioStore(ProjectsScenario.Portfolio).Acquire(ProjectsScenarioStore.RootId);
        draft.Model.Name = "My local draft";
        draft.StarterObjects.Add(new() { Title = "Preserved plan", Subtitle = "Unsubmitted planning detail" });
        draft.RecordConflict(draft.Capture());
        var cut = Render(context, draft);
        var date = cut.FindComponents<NativeValueInput<DateTime?>>().First().Instance;
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-target-date']").ChangeAsync(new() { Value = "not-a-date" }));
        ProjectEditorDraft? read = null;
        ProjectEditorDraft? discard = null;
        ProjectEditorDraft? reconcile = null;
        cut.Render(p => p.Add(x => x.ReadCurrentDefinition, value => read = value)
            .Add(x => x.DiscardAndReloadDefinition, value => discard = value)
            .Add(x => x.BeginDefinitionReconciliation, value => reconcile = value));
        Assert.True(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='project-conflict-reload']").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-conflict-read']").ClickAsync(new()));
        Assert.Same(draft, read);

        draft.CompleteConflictRead(ProjectEditorDraftTests.CurrentDefinition(draft));
        cut.Render();
        Assert.Same(date, cut.FindComponents<NativeValueInput<DateTime?>>().First().Instance);
        Assert.Equal("not-a-date", cut.Find("[data-testid='project-target-date']").GetAttribute("value"));
        Assert.Equal("My local draft", cut.Find("[data-testid='project-name-input']").GetAttribute("value"));
        string comparison = cut.Find("[data-testid='project-definition-comparison']").TextContent;
        foreach (string value in new[] { "Saved name", "Saved description", "Saved objective", "Saved phase", "Saved goal", "Saved language", "Saved notes", "saved-namespace/saved-key" }) {
            Assert.Contains(value, comparison);
        }
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-conflict-reload']").ClickAsync(new()));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-conflict-reconcile']").ClickAsync(new()));
        Assert.Same(draft, discard);
        Assert.Null(reconcile);
        Assert.Equal("not-a-date", cut.Find("[data-testid='project-target-date']").GetAttribute("value"));
        Assert.Contains("Complete or clear invalid dates", draft.Message);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-target-date']").ChangeAsync(new() { Value = string.Empty }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-conflict-reconcile']").ClickAsync(new()));
        Assert.Same(draft, reconcile);
        var replacement = Render(context, draft.StartFromCurrent(true));
        Assert.Equal("Saved name", replacement.Find("[data-testid='project-name-input']").GetAttribute("value"));
        Assert.Contains("My local draft", replacement.Find("[data-testid='project-definition-comparison']").TextContent);
        Assert.Contains("Preserved plan", replacement.Find("[data-testid='project-definition-comparison']").TextContent);
        Assert.Contains("Unsubmitted planning detail", replacement.Find("[data-testid='project-definition-comparison']").TextContent);
        Assert.Empty(replacement.Instance.Draft.StarterObjects);
        var retry = replacement.Instance.Draft;
        retry.Model.Name = "Intermediate reconciliation";
        retry.RecordConflict(retry.Capture());
        retry.CompleteConflictRead(ProjectEditorDraftTests.CurrentDefinition(retry));
        var repeated = Render(context, retry.StartFromCurrent(true));
        Assert.Single(repeated.FindComponents<ProjectDefinitionComparison>());
        Assert.Contains("Intermediate reconciliation", repeated.Markup);
        await repeated.InvokeAsync(() => repeated.Find("[data-testid='project-previous-draft-older']").ClickAsync(new()));
        Assert.Single(repeated.FindComponents<ProjectDefinitionComparison>());
        Assert.Contains("My local draft", repeated.Markup);
        Assert.Contains("Preserved plan", repeated.Markup);
        await repeated.InvokeAsync(() => repeated.Find("[data-testid='project-previous-draft-newer']").ClickAsync(new()));
        Assert.Contains("Intermediate reconciliation", repeated.Find("[data-testid='project-definition-comparison']").TextContent);
    }

    [Fact]
    public async Task Synthetic_conflict_scenario_uses_the_real_recovery_renderer_and_only_an_explicit_save_mutates() {
        using var context = Context();
        var cut = context.Render<CanDoItAll.Projects.UiSandbox.Components.Projects>();
        await cut.InvokeAsync(() => cut.Find("select[aria-label='Scenario']").ChangeAsync(new() { Value = nameof(ProjectsScenario.DefinitionConflict) }));
        await cut.InvokeAsync(() => cut.FindAll("button").Single(button => button.TextContent == "Reset scenario").ClickAsync(new()));
        await cut.InvokeAsync(() => cut.FindComponent<ProjectsBoard>().Instance.OpenProjectPreview.InvokeAsync(ProjectsScenarioStore.RootId));
        await cut.InvokeAsync(() => cut.FindComponent<ProjectModalHost>().Instance.SwitchToEditor.InvokeAsync());
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-name-input']").InputAsync(new() { Value = "Local scenario edit" }));
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-save-button']").ClickAsync(new()));
        Assert.Equal(ProjectEditorMutationState.Conflict, cut.FindComponent<ProjectModalHost>().Instance.Draft.Mutation);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-conflict-read']").ClickAsync(new()));
        Assert.Contains("Concurrent phase goal", cut.Find("[data-testid='project-definition-comparison']").TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-conflict-reconcile']").ClickAsync(new()));
        var original = cut.FindComponent<ProjectModalHost>().Instance.Draft;
        Assert.Equal("Local scenario edit", cut.Find("[data-testid='project-name-input']").GetAttribute("value"));
        Assert.NotNull(cut.Find("[data-testid='project-merge-review']"));
        Assert.Contains("Simulated writes: 0", cut.Find("[data-testid='scenario-effects']").TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-merge-name']").QuerySelectorAll("button").Single(button => button.TextContent == "Use my draft").ClickAsync(new()));
        await cut.InvokeAsync(() => cut.FindComponent<ProjectModalHost>().Instance.ApplyDefinitionReconciliation.InvokeAsync(original));
        Assert.Same(original, cut.FindComponent<ProjectModalHost>().Instance.Draft);
        Assert.Equal("Local scenario edit", original.Model.Name);
        Assert.Contains("Simulated writes: 0", cut.Find("[data-testid='scenario-effects']").TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid='project-save-button']").ClickAsync(new()));
        Assert.Contains("Simulated writes: 1", cut.Find("[data-testid='scenario-effects']").TextContent);
        Assert.Empty(cut.FindAll("[data-testid='project-definition-comparison']"));
    }

    [Fact]
    public async Task Result_controls_have_an_independent_EditContext_and_do_not_edit_the_live_draft_before_apply() {
        using var context = Context();
        var original = ProjectDefinitionReviewTests.Original();
        var draft = new ProjectEditorDraft(ProjectEditorDraft.CreateModel(original), original: original);
        draft.Model.Name = "My name";
        draft.InspectCurrent(ProjectDefinitionReviewTests.Current(original, original.Scalars with { Name = "Peer name" }));
        draft.BeginMerge();
        var revision = draft.EditRevision;
        var cut = Render(context, draft);
        var forms = cut.FindComponents<EditForm>();
        Assert.Equal(2, forms.Count);
        Assert.Single(forms, form => ReferenceEquals(form.Instance.EditContext, draft.EditContext));
        Assert.Single(forms, form => ReferenceEquals(form.Instance.EditContext?.Model, draft.Definition.Review));

        await cut.InvokeAsync(() => cut.Find("[data-testid='project-merge-name-result']").InputAsync(new() { Value = "Chosen custom name 東京" }));

        Assert.Equal(revision, draft.EditRevision);
        Assert.Equal("My name", draft.Model.Name);
        Assert.Equal("Chosen custom name 東京", draft.Definition.Review!.Name.Result);
        Assert.True(draft.CanApplyMerge);
        Assert.False(cut.Find("[data-testid='project-merge-apply']").HasAttribute("disabled"));
        var model = draft.Model;
        var editContext = draft.EditContext;
        cut.Render(p => p.Add(x => x.ApplyDefinitionReconciliation, target => target.ApplyMerge()));
        await cut.InvokeAsync(() => cut.FindComponent<ProjectDefinitionMergeDialog>().Instance.Apply.InvokeAsync());
        Assert.Same(model, draft.Model);
        Assert.Same(editContext, draft.EditContext);
        Assert.Equal("Chosen custom name 東京", model.Name);
        Assert.Null(draft.Acknowledgement);
        Assert.True(draft.CanUndoMerge);
    }

    [Fact]
    public async Task Host_capture_validation_runs_before_snapshot_and_can_block_submission() {
        await using var context = Context();
        var draft = NewDraft();
        var cut = Render(context, draft);
        ProjectEditorSubmission? captured = null;
        var validations = 0;
        cut.Render(parameters => parameters.Add(component => component.SubmissionReady, false)
            .Add(component => component.ValidateCapture, _ => {
                validations++;
                return false;
            })
            .Add(component => component.Save, submission => captured = submission));
        Assert.True(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled"));
        Assert.True(cut.Find("[data-testid='project-save-open-button']").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("form").SubmitAsync());
        Assert.Null(captured);
        Assert.Equal(0, validations);
        cut.Render(parameters => parameters.Add(component => component.SubmissionReady, true));
        Assert.False(cut.Find("[data-testid='project-save-button']").HasAttribute("disabled"));
        Assert.False(cut.Find("[data-testid='project-save-open-button']").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("form").SubmitAsync());
        Assert.Null(captured);
        Assert.Equal(1, validations);
        cut.Render(parameters => parameters.Add(component => component.ValidateCapture, value => {
            value.Model.Name = "Validated before snapshot";
            return true;
        }));
        await cut.InvokeAsync(() => cut.Find("form").SubmitAsync());
        Assert.Equal("Validated before snapshot", captured!.Model.Name);
    }

    private static BunitContext Context() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.SetupModule("./_content/CanDoItAll.Projects.UI/project-editor.js")
            .Setup<ProjectFormValidity>("inspect", _ => true).SetResult(new(true, null, null));
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }

    internal static ProjectEditorDraft NewDraft() => new(new() {
        Name = "Project",
        Options = [new() { Category = ProjectOptionCategory.Language }]
    });

    internal static IRenderedComponent<ProjectModalHost> Render(BunitContext context, ProjectEditorDraft draft, Action? save = null)
        => context.Render<ProjectModalHost>(p => p.Add(x => x.Draft, draft).Add(x => x.IsOpen, true).Add(x => x.IsEditorMode, true)
            .Add(x => x.WizardSteps, ["Identity", "Dates and phases", "Stack profile", "Linked objects", "Review"])
            .Add(x => x.WizardTabs, Enumerable.Range(0, 5).Select(index => new SecondaryTabItem(index.ToString(), index.ToString())).ToArray())
            .Add(x => x.StarterObjectKinds, [ProjectObjectType.Note]).Add(x => x.ProjectSummaries, [])
            .Add(x => x.Save, save ?? (() => { })).Add(x => x.SaveAndOpenStructure, save ?? (() => { })));
}
