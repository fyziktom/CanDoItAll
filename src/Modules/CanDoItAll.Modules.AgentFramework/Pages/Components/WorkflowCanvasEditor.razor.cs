using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.WorkflowAuthoring.UI;
using CanDoItAll.AgentFramework.Workflows.Abstractions;
using CanDoItAll.Modules.AgentFramework.Pages.Authoring;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Security;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

public sealed record WorkflowEditorScope(
    WorkflowDocumentOperations Documents,
    Func<bool, CancellationToken, ValueTask> Authorize,
    WorkflowPromptBindingOwner? Prompts,
    bool CanEditPrompts,
    IReadOnlyList<WorkflowProviderOption> Providers);

public partial class WorkflowCanvasEditor : IDisposable {
    [Inject] private IEnumerable<IProviderLifecycleCatalog> LifecycleCatalogs { get; set; } = [];
    private ProviderLifecycleSnapshot? lifecycle;
    private ProviderLifecycleSnapshot? Lifecycle => Access is null ? lifecycle ??= LifecycleCatalogs.SingleOrDefault()?.Capture() : null;
    [CascadingParameter] public CanDoItAll.AppComponents.WorkbenchDraftSlot? DraftSlot { get; set; }
    [Inject] public IWorkflowCatalogService CatalogService { get; set; } = default!;
    [Inject] public WorkflowChanges Changes { get; set; } = default!;
    [Inject] public IWorkflowExecutorCatalog ExecutorCatalog { get; set; } = default!;
    [Inject] public IWorkflowRuntimeBackendCatalog RuntimeBackendCatalog { get; set; } = default!;
    [Inject] public IWorkflowComponentLibraryService ComponentLibrary { get; set; } = default!;
    [Inject] public IWorkflowTestRunner TestRunner { get; set; } = default!;
    [Inject] public IWorkflowStructureAuthorityFactory StructureAuthority { get; set; } = default!;
    [Inject] public IProjectStructureRuntimeGateway ProjectStructureGateway { get; set; } = default!;
    [Inject] public SecretService SecretService { get; set; } = default!;
    [Inject] public IPromptGalleryService PromptGallery { get; set; } = default!;
    [Inject] public ILogger<WorkflowCanvasEditor> Logger { get; set; } = default!;
    [Parameter] public WorkflowEditorScope? Access { get; set; }
    [Parameter] public WorkflowNodeBindingLookup? LoadNodeBindings { get; set; }
    [Parameter] public string? PrincipalStamp { get; set; }
    [Parameter] public Guid? ProjectId { get; set; }
    [Parameter] public WorkflowDefinition? Definition { get; set; }
    [Parameter] public WorkflowHeadObservation? HeadObservation { get; set; }
    [Parameter, EditorRequired] public Func<bool, CancellationToken, ValueTask> Authorize { get; set; }
        = static (_, _) => ValueTask.FromException(new UnauthorizedAccessException("Native workflow editing access is unavailable."));
    [Parameter] public IReadOnlyList<LlmCallComponent> Components { get; set; } = [];
    [Parameter] public IReadOnlyList<WorkflowProviderOption> ProviderOptions { get; set; } = [];
    [Parameter] public bool LibraryReady { get; set; } = true;
    [Parameter] public bool LibraryRefreshRequired { get; set; }
    [Parameter] public EventCallback LibraryRefreshRequested { get; set; }
    [Parameter] public CancellationToken OwnerToken { get; set; }
    [Parameter] public EventCallback NewDraftRequested { get; set; }
    [Parameter] public EventCallback<WorkflowDefinition> DefinitionSaved { get; set; }
    [Parameter] public EventCallback SharingSaved { get; set; }
    [Parameter] public EventCallback<WorkflowDefinition> DefinitionPulled { get; set; }
    [Parameter] public EventCallback<WorkflowRunSnapshot> PreviewRunCompleted { get; set; }
    [Parameter] public EventCallback ComponentLibraryChanged { get; set; }
    [Parameter] public EventCallback<WorkflowAgentChatNodeSelection?> SelectedNodeChanged { get; set; }

    public WorkflowDocumentOwner DocumentOwner { get; private set; } = default!;
    public WorkflowPromptBindingOwner BindingOwner { get; private set; } = default!;
    public WorkflowPreviewOwner PreviewOwner { get; private set; } = default!;
    private CancellationTokenSource lifetime = default!;
    private IReadOnlyList<SecretListItem> secrets = [];
    private IReadOnlyList<WorkflowSecretOption> secretOptions = [];
    private string secretLoadError = string.Empty;
    private Func<WorkflowPromptBindingRequest, CancellationToken, Task<WorkflowPromptBindingOutcome>>? BindPrompt {
        get {
            if (Access is null) {
                return BindingOwner.BindAsync;
            }
            return Access.Prompts is { } prompts ? prompts.BindAsync : null;
        }
    }

    private bool ready;
    private bool disposed;

    private sealed record RetainedCanvas(CanDoItAll.Editing.EditingScope Scope, string PrincipalStamp, Guid? ProjectId, WorkflowCanvasDraft Draft);

    private WorkflowCanvasDraft? RestoreDraft() {
        if (DraftSlot?.Read<RetainedCanvas>() is not { } saved) {
            return null;
        }
        if (saved.PrincipalStamp == PrincipalStamp && saved.Scope == Changes.Scope && saved.ProjectId == ProjectId) {
            return saved.Draft;
        }
        DraftSlot.Clear();
        return null;
    }

    private void RetainDraft(WorkflowCanvasDraft draft) {
        if (PrincipalStamp is { } principal) {
            DraftSlot?.Store(new RetainedCanvas(Changes.Scope, principal, ProjectId, draft));
        }
    }

    protected override async Task OnInitializedAsync() {
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(OwnerToken);
        if (Access is not null) {
            ready = true;
            return;
        }
        DocumentOwner = new(CatalogService, Logger, Changes, Authorize);
        BindingOwner = new(PromptGallery, ComponentLibrary, Logger, Changes, Authorize);
        PreviewOwner = new(TestRunner, StructureAuthority, ProjectStructureGateway, ExecutorCatalog, Logger);
        try {
            var result = await SecretService.ListForPickerAsync();
            if (lifetime.IsCancellationRequested) {
                return;
            }
            secrets = result;
            secretOptions = result.Select(secret => new WorkflowSecretOption(secret.Id, secret.Name, secret.Kind.ToString())).ToArray();
        } catch (Exception error) {
            if (lifetime.IsCancellationRequested) {
                return;
            }
            secretLoadError = "Secrets could not be loaded for executor settings.";
            Logger.LogWarning("Workflow secret metadata unavailable: {FailureType}", error.GetType().Name);
        }
        ready = true;
    }

    private Task HandleSelectedNodeChangedAsync(WorkflowCanvasNodeSelection? selection)
        => lifetime.IsCancellationRequested ? Task.CompletedTask : SelectedNodeChanged.InvokeAsync(selection is null ? null
            : new(selection.WorkflowId, selection.NodeId, selection.Name, selection.Kind));

    public void Dispose() {
        if (disposed) {
            return;
        }
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
    }
}
