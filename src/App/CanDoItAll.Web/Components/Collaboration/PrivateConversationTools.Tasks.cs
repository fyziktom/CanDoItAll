using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workbench.Pages;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Workbench.Planning.UI;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Components.Collaboration;

public partial class PrivateConversationTools {
    [Inject] private IOptions<ConversationDefaults> TaskDefaults { get; set; } = default!;
    [Inject] private DialogService Dialogs { get; set; } = default!;

    private readonly List<ConversationEvidence> taskEvidence = [];
    private IReadOnlyList<ConversationEvidence> proposedEvidence = [];
    private bool publishTaskFiles;
    private ConversationDetail? taskPage;
    private bool TaskPageChanged => SourcesChanged(taskPage);
    private bool SourcesChanged(ConversationDetail? snapshot) => snapshot is { } page &&
        (page.Summary.MembershipKey != Context.Detail.Summary.MembershipKey ||
         !page.Messages.Select(SourceIdentity).SequenceEqual(Context.Detail.Messages.Select(SourceIdentity)));

    private static (Guid Message, string? File, ConversationReference? Link) SourceIdentity(ConversationEntry entry) =>
        (entry.MessageId, entry.Attachment?.Name, entry.Reference);
    private string title = string.Empty;
    private string taskNotes = string.Empty;
    private Guid projectId;
    private DateTime start = NextStart();
    private decimal hours = 1;
    private IReadOnlyList<ConversationLink> projects = [];
    private IReadOnlyList<ConversationAgent> taskAgents = [];
    private Guid taskAgent;
    private bool taskDefaultUnavailable;
    private int taskCount;
    private Guid taskThrough;
    private bool showTaskSource;
    private bool includeTaskDraft;
    private string taskDraft = string.Empty;
    private ConversationReview? taskSource;
    private string? taskSuggestion;
    private ConversationFollowUp? followUp;
    private bool submitted;
    private ConversationTaskRequest? request;
    private ProjectTaskEstimate? taskEstimate;
    private ProjectStructureTaskResourceOption? taskResource;

    private static DateTime NextStart() => DateTime.UtcNow.Date.AddDays(1).AddHours(9);
    private int TaskMessageLimit => MessageLimit(taskPage, taskThrough);
    private static int MessageLimit(ConversationDetail? page, Guid through) => page is { Messages.Count: > 0 }
        ? Math.Min(5, 1 + page.Messages.TakeWhile(entry => entry.MessageId != through).Count()) : 0;
    private string TaskSourceText => string.Join("\n\n", new[] { includeTaskDraft ? taskDraft : null, taskSource?.Text }
        .Where(item => !string.IsNullOrWhiteSpace(item)));
    private string TaskEstimateLabel => string.Join(" · ", new[] {
        taskEstimate?.ExpectedEffortHours is { } effort ? $"Effort {effort:0.##} h" : null,
        taskEstimate?.ExpectedCostAmount is { } amount ? $"Cost {amount:0.##} {taskEstimate.ExpectedCostCurrencyCode}" : null
    }.Where(value => value is not null));
    private bool ValidSchedule => projectId != Guid.Empty && hours is >= 0.25m and <= 8760m && start != default &&
        start <= DateTime.MaxValue.AddHours(-(double)hours);
    private bool ValidTask => !busy && ValidSchedule && !string.IsNullOrWhiteSpace(title);
    private bool HasTaskInput => !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(taskNotes) ||
        taskResource is not null || taskEstimate is not null;
    private ConversationLink? TaskProject => projects.SingleOrDefault(row => row.Reference.Id == projectId);
    private Guid TaskLifetime => TaskProject?.Reference.LifetimeId ??
        throw new ConversationRejectedException("Select a project before planning a task.");
    private ProjectStructureTaskResourceSelection? TaskSelection => taskResource is { } item
        ? new(item.Kind, item.ResourceId, item.VersionId) : null;

    private Task PrepareTaskAsync(string suggestion) => RunAsync(async () => {
        if (request is not null || HasTaskInput) {
            throw new ConversationRejectedException("Finish or clear the current task before using a suggestion.");
        }
        title = suggestion;
        await ShowTaskAsync();
    });

    private Task PrepareFollowUpAsync(ConversationFollowUp item) => RunAsync(async () => {
        if (request is not null || HasTaskInput || followUp is not null) {
            ChangePanel(Tool.Project);
            throw new ConversationRejectedException("Finish or clear this draft, then return to Review to choose another action.");
        }
        if (item.CreatedTaskId.HasValue || item.Source.MembershipId != Context.Detail.Summary.MembershipId ||
            item.Source.ConversationId != Context.Detail.Summary.ConversationId ||
            item.Project.Reference.LifetimeId is not { } projectLifetime) {
            throw new ConversationRejectedException("Check the conversation and project before creating this task.");
        }
        var token = lifetime.Token;
        var options = await Tasks.OptionsAsync(item.Project.Reference.Id, projectLifetime, token);
        if (await Links.ResolveAsync(item.Block.Reference, token) is null) {
            throw new ConversationRejectedException("The published summary is no longer available.");
        }
        var notes = $"{item.Task.Notes()}\n\nSummary · {item.Block.Route}".Trim();
        if (notes.Length > 2000) {
            throw new ConversationRejectedException("The proposal is too long to include a summary link. Edit the task manually.");
        }
        token.ThrowIfCancellationRequested();
        ChangePanel(Tool.Project);
        ClearTask();
        SelectTaskProject(item.Project);
        followUp = item;
        proposedEvidence = item.Files.ToArray();
        publishTaskFiles = false;
        title = item.Task.Title.Trim();
        taskNotes = notes;
        start = item.Task.Start() ?? NextStart();
        hours = item.Task.Hours ?? 1;
        taskResource = item.Task.Match(item.Source.Text, options.Resources);
        taskSuggestion = "Workflow proposal · Review the schedule and assignment before posting.";
        if (item.Task.Start() is null || !item.Task.Hours.HasValue) {
            taskSuggestion += " Missing values use tomorrow at 09:00 UTC or one hour.";
        }
        if (!string.IsNullOrWhiteSpace(item.Task.Assignee) && taskResource is null) {
            taskSuggestion += $" Unconfirmed assignee: {item.Task.Assignee}.";
        }
    });

    private async Task ShowTaskAsync() {
        ChangePanel(Tool.Project);
        if (request is not null) {
            return;
        }
        taskAgents = await Agents.AvailableAsync(lifetime.Token);
        var configured = TaskDefaults.Value.TaskAgentId;
        taskDefaultUnavailable = configured.HasValue && taskAgents.All(item => item.Id != configured);
        taskAgent = taskDefaultUnavailable ? Guid.Empty : configured
            ?? taskAgents.FirstOrDefault(agent => Context.Detail.Agents.Any(item => item.Id == agent.Id))?.Id
            ?? taskAgents.FirstOrDefault()?.Id ?? Guid.Empty;
    }

    private void ProjectChanged() {
        publishTaskFiles = false;
        taskResource = null;
        taskEstimate = null;
    }

    private void BeginTaskSource() {
        taskPage = Context.Detail;
        taskThrough = taskPage.Messages.LastOrDefault()?.MessageId ?? Guid.Empty;
        taskEvidence.Clear();
        includeTaskDraft = false;
        taskDraft = Context.ReadUnsentDraft?.Invoke() ?? string.Empty;
        showTaskSource = true;
        taskCount = Math.Min(TaskDefaults.Value.TaskMessages, TaskMessageLimit);
        CaptureTaskSource();
    }

    private static string TaskMessageLabel(ConversationEntry message) {
        var text = message.Attachment?.Name ?? message.Body;
        return $"#{message.Sequence} · {message.Author.DisplayName} · {(text.Length > 54 ? text[..54] + "…" : text)}";
    }

    private void CaptureTaskSource() {
        taskSource = null;
        status = null;
        if (taskPage is null) {
            return;
        }
        try {
            taskCount = Math.Min(taskCount, TaskMessageLimit);
            taskSource = ConversationReview.ForTask(taskPage, taskCount, taskCount > 0 ? taskThrough : null);
        } catch (ConversationRejectedException error) {
            status = error.Message;
        }
    }

    private Task ToggleTaskFileAsync(Guid messageId) => ToggleEvidenceAsync(messageId, taskPage, taskSource, taskEvidence);

    private Task ToggleEvidenceAsync(Guid messageId, ConversationDetail? page, ConversationReview? source,
        List<ConversationEvidence> evidence) => RunAsync(async () => {
        if (evidence.RemoveAll(item => item.Asset.MessageId == messageId) > 0) {
            return;
        }
        if (SourcesChanged(page) || source?.MembershipId != Context.Detail.Summary.MembershipId ||
            !source.TaskFiles.Any(file => file.MessageId == messageId) || evidence.Count >= ConversationProjectFiles.MaximumTaskFiles) {
            throw new ConversationRejectedException("The file selection changed. Review the messages again.");
        }
        var token = lifetime.Token;
        var file = await Actions.ReviewFileAsync(Context.Detail.Summary.MembershipKey, messageId, token);
        token.ThrowIfCancellationRequested();
        if (SourcesChanged(page)) {
            throw new ConversationRejectedException("The messages changed. Refresh sources before selecting this file.");
        }
        evidence.Add(file);
    });

    private async Task GenerateTaskAsync() {
        if (taskSource is not { } source || HasTaskInput || request is not null || source.MembershipId != Context.Detail.Summary.MembershipId) {
            return;
        }
        if (TaskPageChanged) {
            throw new ConversationRejectedException("The conversation changed. Review the messages and files again.");
        }
        var draft = includeTaskDraft ? taskDraft : string.Empty;
        if (includeTaskDraft && Context.ReadUnsentDraft?.Invoke() != draft) {
            BeginTaskSource();
            throw new ConversationRejectedException("Your unsent draft changed. Review it before including it again.");
        }
        if (string.IsNullOrWhiteSpace(source.Text) && string.IsNullOrWhiteSpace(draft) && taskEvidence.Count == 0) {
            throw new ConversationRejectedException("Choose messages, attach a file or include your draft.");
        }
        var instruction = ConversationTaskProposal.Instruction(draft);
        if (instruction.Length > 2000) {
            throw new ConversationRejectedException("Shorten your unsent draft before asking the agent.");
        }
        var token = lifetime.Token;
        var options = await Tasks.OptionsAsync(projectId, TaskLifetime, token);
        var response = await Actions.AskAsync(source, ConversationPurpose.Question, instruction,
            taskAgent, Guid.NewGuid(), token, evidence: taskEvidence.Select(file => file.Asset).ToArray());
        token.ThrowIfCancellationRequested();
        var proposal = ConversationTaskProposal.Parse(response.Text);
        proposedEvidence = taskEvidence.ToArray();
        publishTaskFiles = proposedEvidence.Count > 0;
        title = proposal.Title.Trim();
        taskNotes = proposal.Notes();
        start = proposal.Start() ?? NextStart();
        hours = proposal.Hours ?? 1;
        taskResource = proposal.Match($"{source.Text}\n{draft}", options.Resources);
        taskSuggestion = $"AI draft · {response.Tokens} tokens.";
        if (proposal.Start() is null || proposal.Hours is null) {
            taskSuggestion += " Check the schedule. Missing values use tomorrow at 09:00 UTC or one hour.";
        }
        if (!string.IsNullOrWhiteSpace(proposal.Assignee) && taskResource is null) {
            taskSuggestion += $" Unconfirmed assignee: {proposal.Assignee}. Select a resource in Assign details.";
        }
        EndTaskSource();
    }

    private void EndTaskSource() {
        taskPage = null;
        taskEvidence.Clear();
        showTaskSource = false;
        includeTaskDraft = false;
        taskDraft = string.Empty;
        taskSource = null;
        status = null;
    }

    private void ClearTask() {
        followUp = null;
        proposedEvidence = [];
        title = string.Empty;
        taskNotes = string.Empty;
        start = NextStart();
        hours = 1;
        taskSuggestion = null;
        ProjectChanged();
        EndTaskSource();
    }

    private async Task AssignDetailsAsync() {
        var token = lifetime.Token;
        var options = await Tasks.OptionsAsync(projectId, TaskLifetime, token);
        var plannedStart = new DateTimeOffset(DateTime.SpecifyKind(start, DateTimeKind.Utc));
        var result = await Dialogs.OpenAsync<ProjectStructureGanttTaskDialog>("Assign task details",
            new Dictionary<string, object?> {
                [nameof(ProjectStructureGanttTaskDialog.ProjectId)] = projectId,
                [nameof(ProjectStructureGanttTaskDialog.QuoteContext)] = new ProjectTaskQuoteContext(
                    options.Project.DatabaseProfileId, options.Project.LifetimeId, Guid.NewGuid()),
                [nameof(ProjectStructureGanttTaskDialog.DefaultTitle)] = title,
                [nameof(ProjectStructureGanttTaskDialog.DefaultResource)] = TaskSelection,
                [nameof(ProjectStructureGanttTaskDialog.DefaultStartUtc)] = plannedStart,
                [nameof(ProjectStructureGanttTaskDialog.DefaultEndUtc)] = plannedStart.AddHours((double)hours),
                [nameof(ProjectStructureGanttTaskDialog.DefaultCurrencyCode)] = options.CurrencyCode,
                [nameof(ProjectStructureGanttTaskDialog.DefaultEstimate)] = taskEstimate ??
                    new ProjectTaskEstimate(hours, ProjectWorkItemEffortUnit.Hours, null, string.Empty),
                [nameof(ProjectStructureGanttTaskDialog.ResourceOptions)] = options.Resources,
                [nameof(ProjectStructureGanttTaskDialog.CreateLabel)] = "Apply to draft",
                [nameof(ProjectStructureGanttTaskDialog.CreateSubmitted)] =
                    new Func<ProjectStructureTaskCreateRequest, Task<PlanningTaskSaveResult>>(_ => Task.FromResult(PlanningTaskSaveResult.Accepted))
            }, new DialogOptions {
                Eyebrow = TaskProject?.Label,
                Subtitle = "Review workforce, estimates and timing. Applying changes updates your draft only.",
                Size = ModalSize.Wide,
                DenseChrome = true,
                TestId = "private-task-details-dialog"
            }, token);
        token.ThrowIfCancellationRequested();
        if (result is not ProjectStructureTaskCreateRequest plan) {
            return;
        }
        taskResource = plan.Resource is { } selection ? options.Resources.Single(item =>
            item.Kind == selection.Kind && item.ResourceId == selection.ResourceId && item.VersionId == selection.VersionId) : null;
        title = plan.Title;
        start = plan.StartUtc.UtcDateTime;
        hours = (decimal)plan.Duration.TotalHours;
        taskEstimate = plan.Estimate;
    }

    private void ReviewTask() {
        if (!ValidTask || request is not null) {
            return;
        }
        var summary = Context.Detail.Summary;
        request = new(followUp?.OperationId ?? Guid.NewGuid(), summary.ConversationId, summary.MembershipId, projectId, TaskLifetime,
            title.Trim(), DateTime.SpecifyKind(start, DateTimeKind.Utc), TimeSpan.FromHours((double)hours));
    }

    private Task ConfirmProposalAsync() {
        if (taskSuggestion is null || request is not null || !ValidTask) {
            return Task.CompletedTask;
        }
        ReviewTask();
        return RunAsync(CommitTaskAsync);
    }

    private async Task CommitTaskAsync() {
        if (request is null) {
            return;
        }
        var retry = submitted;
        submitted = true;
        ConversationTaskResult result;
        try {
            if (followUp is not null && (request.MembershipId != followUp.Source.MembershipId ||
                request.ProjectId != followUp.Project.Reference.Id || request.LifetimeId != followUp.Project.Reference.LifetimeId ||
                await Links.ResolveAsync(followUp.Block.Reference, lifetime.Token) is null)) {
                throw new ConversationRejectedException("The source summary or destination changed. Check the project.", ConversationFailure.Unavailable);
            }
            result = await Tasks.CreateAsync(request, lifetime.Token, new(taskNotes.Trim(), TaskSelection, taskEstimate) {
                Assets = publishTaskFiles ? proposedEvidence.Select(file => file.Asset).ToArray() : null
            });
        } catch (ConversationRejectedException error) when (!retry && error.Failure == ConversationFailure.Unavailable) {
            request = null;
            submitted = false;
            throw;
        }
        if (!result.Linked) {
            status = "Task created. Retry the link without creating another task.";
            return;
        }
        request = null;
        submitted = false;
        var completed = followUp;
        if (completed is not null) {
            completed.CreatedTaskId = result.TaskId;
            completed.CreatedTitle = title.Trim();
        }
        ClearTask();
        panel = completed is null ? Tool.None : Tool.Review;
        status = completed is null ? "Task created and linked." : null;
        await Context.Refresh.InvokeAsync();
    }
}
