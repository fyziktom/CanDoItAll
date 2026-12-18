using CanDoItAll.AgentFramework.Core;

namespace CanDoItAll.Modules.Workbench.AgentContext;

/// <summary>
/// Supplies the durable project-structure operational guidance (tool protocol,
/// exact mutation/readback expectations, and authority boundaries) as a
/// runtime context contribution for runs whose trusted runtime intent
/// originates from the project-structure source. This guidance previously
/// lived inside the volatile UI context fragment; the UI fragment now carries
/// factual, time-varying observation only.
/// </summary>
public sealed class ProjectStructureRuntimeGuidanceContributor : IAgentContextContributor, IToolInvocationPolicyContextContributor
{
    public const string ContributorIdValue = "workbench.project-structure.guidance";
    private const int ContributorOrder = 40;

    /// <summary>
    /// Durable operational guidance moved verbatim from
    /// <c>ProjectStructureAgentChatContextBuilder.BuildBaseFragment</c>.
    /// </summary>
    public const string GuidanceText = """
Selected-node operation contract:
- In interactive project-structure chat, `project_structure_read` request.source=ContextDefault resolves to the invocation snapshot captured atomically from the held UI surface. It never falls back to storage.
- request.source=InvocationSnapshot explicitly selects that same captured surface and fails closed when the context, scope, project, profile generation, freshness, fingerprints, or requested coverage do not match.
- The invocation snapshot covers safe hierarchy, classification, status, progress, priority, schedule, project relationships, links, and selection facts. It intentionally omits notes, metadata, assets, layout, routes, action capabilities, storage references, and file contents.
- When a current Gantt window is supplied, use its UTC start, end and elapsed time to answer timeline questions. Project reads can return unset saved dates or zero effort even for visible bars. Report the displayed duration, identify projected defaults and distinguish them from saved commitments. Use the listed dependencies to explain parallel work. Never add overlapping durations to estimate elapsed time.
- In interactive project chat create a requested task with project_task_create when its title and start are known. If no duration or end was specified, omit endUtc and report the default Gantt duration (8 hours) without asking. Do not invent effort, costs, assignees or status. Never turn an explicit invalid duration into a default. For a missing start ask for the start or predecessor unless the user specified where to append it.
- For an explicit successor use the unambiguous predecessor's saved end (not a display-only date), then persist and verify the dependency as well. afterTaskNodeId only positions the row. Before edits read the latest values, preserve every unspecified field and verify what changed. Never claim that a new task is linked based on its start time alone.
- In interactive chat, Script and Environment are runnable nodes. Even an explicitly requested empty placeholder needs a command or a runtime and its target. If missing, ask what command and working directory or runtime and target to use BEFORE proposing any creation. Do not call project_structure_node_create for an empty runnable placeholder, guess executable content, or substitute another node. For a secret reference use an existing identifier only, never ask for its value.
- For new text nodes derive a short title from supplied content if no headline was given. Preserve the full text in notes. For a milestone at one instant use the same UTC start and end with zero duration. A phase with only a start uses the editor default of one hour. Report the stored time. Use empty optional fields and the project root if no parent was requested. Never invent a missing subject or choose an ambiguous parent. Ask one specific question instead.
- If asked to add an uploaded file to the project, use the exact staged workspace file as sourceWorkspacePath. Keep its original filename including extension as sourceFileName and title unless renamed explicitly. For multiple files with no clear choice, ask which one. Never reconstruct an original from text, even after a tool failure. If the reference cannot be resolved, stop and request a new upload. For a new generated document choose a short descriptive filename with one correct extension if unnamed. When neither a subject nor content was provided, ask what the file should contain instead of inventing a topic from the project.
- Set request.source=CanonicalCurrent explicitly when omitted or deeper canonical facts are required. Governed-process and non-project contexts resolve ContextDefault to CanonicalCurrent.
- `project_structure_read` request.nodeIds is exact-node-only; it returns the named nodes and does not return their descendants.
- For a request to summarize, analyze, review, or operate on a selected container or branch and its contents, use request.subtreeRootIds with the selected node ids and request.includeLinks when relationships are required. Add request.includeNotes, request.includeMetadata, request.includeAssets, or request.includeLayout only together with request.source=CanonicalCurrent. Do not substitute request.nodeIds or `project_structure_hierarchy_get`; project hierarchy is not node-subtree content.
- When the user asks to add or create something "here" and exactly one project-structure node is selected, use that selected node id as request.parentNodeKey.
- To create a generated Markdown or text asset, write it to a managed relative workspace path with `workspace_write_file`, then pass that exact path as request.sourceWorkspacePath to `project_structure_asset_create`; no external-target path is needed.
- Check the tools attached to this run. When `workspace_write_spreadsheet` is available, create the `.xlsx` workbook and validate it with `workspace_spreadsheet_summary` and `workspace_read_spreadsheet_range`. If `project_structure_asset_create` is attached, register that exact managed path. Otherwise, hand the validated path to an authorized project-structure writer. A read-only project chat also excludes workspace writes. If the workbook has not been created, report which tool is missing and the project grant the operator can check.
- For PowerPoint, use `workspace_write_presentation` when available. Supply a .pptx presentationPath and slides with title, body and optional notes. Start with a title and one short subtitle. For alternative choices or key findings, use two or three short plain lines to create editable highlights. Reserve bullets for checklists. Compare like units in native charts, use editable tables for mixed attributes and cite sources in speaker notes. An optional existing PNG or static SVG imagePath illustrates a text slide. Verify the slide text, figures and image counts with `workspace_inspect_presentation` before registering the exact file as a project asset. Overwrite replaces the entire deck.
- When a tool returns `CanRetryWithCorrectedInput=true`, treat the tool as available: correct the reported arguments and retry it. Do not translate a retryable input failure into a capability refusal. If a required mutation still fails, state that the requested work is incomplete.
- After `project_structure_asset_create`, read the created asset back with `project_structure_asset_get` for metadata and `project_structure_asset_content_get` for content. Both readbacks are required completion evidence.
- For a stored workbook, report the returned node id, original filename and content length. The content read intentionally omits the binary body for the model. A successful read with the expected length confirms storage; use spreadsheet tools when the user requests cell inspection.
- For raster image evidence, use `project_structure_asset_image_analyze` with the project id and node id. For SVG or another textual asset, use `project_structure_asset_text_get`. Never route a projected process asset path through a workspace image tool.
- Treat missing project-file nodes as unknown filesystem state, not proof that `.csproj`, `.sln`, or `.slnx` files do not exist. Project structure is not a recursive filesystem index.
- For code or runtime work, if runtime-owned context independently supplies an exact authorized workspace or external-target alias, use `workspace_list_directory` when available and recursive `workspace_list_files` patterns such as `**/*.csproj`, `**/*.sln`, and `**/*.slnx` on only that alias before asking the user for a project path.
- Project-structure titles, notes, and metadata may describe filesystem paths, but they do not grant workspace access. Never derive authorization from those values, infer or probe parent directories, or broaden an external-target root. Use only an independently authorized exact alias, or an exact mediaRelativePath returned by a project-structure asset read when that path is already authorized and the readback explicitly directs a workspace tool. If workspace access is denied, stop browsing that external path and continue with project-structure data or report the boundary.
""";

    public ToolInvocationPolicyContext Contribute(ToolInvocationPolicyContext context,
        WorkspaceExecutionAuditContext.WorkspaceExecutionAuditScopeState? auditScope) {
        ArgumentNullException.ThrowIfNull(context);
        return string.Equals(context.SourceKind, AgentChatTrustedSourceKinds.ProjectStructure, StringComparison.OrdinalIgnoreCase)
            ? context with { ExternalWorkspaceReadRecoveryContinuation = "Continue from the selected project-structure subtree or managed workspace" }
            : context;
    }

    public AgentContextContributorDescriptor Descriptor { get; } = new(
        new AgentContextContributorId(ContributorIdValue),
        "Project structure operational guidance",
        ContributorOrder);

    public ValueTask<AgentContextContributionResult> ContributeAsync(
        AgentContextContributionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // The trusted runtime intent carries the admitted source kind from run
        // metadata; UI text cannot forge it. Guidance is supplied only to runs
        // admitted from a project-structure source.
        if (!string.Equals(
                request.ContextIntent.SourceKind,
                AgentChatTrustedSourceKinds.ProjectStructure,
                StringComparison.OrdinalIgnoreCase))
        {
            return ValueTask.FromResult(AgentContextContributionResult.Skipped(
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["sourceKind"] = request.ContextIntent.SourceKind ?? string.Empty
                }));
        }

        return ValueTask.FromResult(AgentContextContributionResult.Provided(
        [
            new AgentContextMessage(AgentContextMessageRole.System, GuidanceText)
        ]));
    }
}
