using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedActionReceipt(string Message, SharedTurnUsage? Usage = null, bool Succeeded = true,
    SharedWorkflowTestReceipt? WorkflowTest = null);

internal sealed class SharedChatReview(Guid thread, AgentDefinition agent, bool czech, Func<CancellationToken, Task<SharedActionReceipt>> apply) {
    private int used;
    public bool Czech => czech;

    public Task<SharedActionReceipt> ApplyAsync(Guid sessionId, AgentDefinition current, CancellationToken token) {
        if (thread != sessionId || current.Id != agent.Id || current.UpdatedAtUtc != agent.UpdatedAtUtc ||
            Interlocked.Exchange(ref used, 1) != 0) {
            throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
        }
        return apply(token);
    }
}

internal sealed class SharedChatActions(SharedProjectWebSession session, SharedResourceAuthorization resources,
    SharedProjectEdits projects, SharedAgentAutomation automation, SharedProjectUploads uploads, ILogger<SharedChatActions> logger) {
    internal async Task<SharedModelReply> PrepareAsync(string response, SharedTurnUsage usage, AgentDefinition agent,
        Guid thread, SharedStructureGraph? graph, (Guid AccountId, Guid SessionId) viewer, string question, SharedTextWorkflow? previous,
        Func<string, string, CancellationToken, Task<SharedModelReply>> sample, CancellationToken token, IReadOnlyList<LlmAttachment>? currentUploads) {
        SharedActionRequest request;
        try {
            request = SharedActionRequest.Parse(response);
        } catch (JsonException) {
            logger.LogWarning("Invalid structured response from agent {AgentId} for thread {Thread}.", agent.Id, thread);
            return new("The model returned an invalid response. Nothing was changed. Please rephrase your request.", usage);
        }
        var cs = request.Language == "cs";
        var profile = resources.ProfileId;
        async ValueTask AuthorizeAsync(CancellationToken current) {
            var access = await resources.ReadAsync(AccountResourceKind.Agent, current, directOnly: true);
            if (profile != resources.ProfileId || viewer != await session.RequireBrowserBindingAsync(current) ||
                access.AccountId != viewer.AccountId || !access.Has(agent.Id, AccountResourceRights.Read | AccountResourceRights.Execute)) {
                throw new UnauthorizedAccessException();
            }
        }

        await AuthorizeAsync(token);
        if (request.Action == SharedActionKind.Answer) {
            return new(request.Answer, usage);
        }
        if (!agent.Permissions.CanUseTools) {
            return new(cs ? "Tento agent má vypnuté používání nástrojů. Požádejte správce o kontrolu oprávnění agenta."
                : "Tool use is disabled for this agent. Ask an administrator to review the agent’s permissions.", usage);
        }
        if (request.Action is not (SharedActionKind.ProjectEdit or SharedActionKind.OtherProjectChange or SharedActionKind.AttachUpload)) {
            var actor = await session.RequireAccountAsync(token);
            var scope = ScopeFor(request.Action);
            if (!actor.Scopes.Contains(scope)) {
                return new(ExplainModule(request.Action, actor.Scopes, cs), usage);
            }
            return await automation.PrepareAsync(request, question, agent, thread, graph, usage, previous, AuthorizeAsync, sample, token);
        }
        if (graph is null) {
            return new(cs ? "Otevřete chat v projektu, jehož plán nebo strukturu chcete změnit."
                : "Start a chat in the project whose plan or structure you want to change.", usage);
        }
        if (!graph.Features.HasFlag(ProjectWorkspaceFeatures.EditStructure)) {
            return new(Explain(ProjectEditBlock.UserStructure, cs), usage);
        }
        if (request.Action == SharedActionKind.AttachUpload) {
            if (!graph.Features.HasFlag(SharedProjectUploads.Required)) {
                return new(cs ? "K přidání souboru potřebujete přístup k souborům projektu. Požádejte vedoucího nebo správce."
                    : "Ask your project lead or administrator for project file access to add an attachment.", usage);
            }
            var block = SharedProjectEdits.Check(graph.Features, AgentProjectStructureAccessMetadata.Read(agent.ConfigurationJson), false, false);
            if (block != ProjectEditBlock.None) {
                return new(Explain(block, cs), usage);
            }
            var source = SelectUpload(currentUploads, request.Name, question);
            if (source is null) {
                return new(cs ? "Přiložte k této zprávě jeden soubor nebo uveďte jeho přesný název mezi přiloženými soubory."
                    : "Attach one file to this message or specify the exact name of one of the current attachments.", usage);
            }
            if (source.Bytes.Length > SharedProjectAttachments.MaximumContentBytes ||
                !SharedProjectUploads.AcceptedExtensions.Split(',').Contains(Path.GetExtension(source.Name), StringComparer.OrdinalIgnoreCase)) {
                return new(cs ? "Vyberte podporovaný soubor o velikosti nejvýše 8 MiB." : "Choose a supported file up to 8 MiB.", usage);
            }
            var heading = cs ? "Přidat původní přílohu do projektu?" : "Add the original attachment to the project?";
            return new(Preview(heading, graph.Name, $"+ {source.Name} · {source.Bytes.Length} B"), usage) {
                Review = new(thread, agent, cs, async current => {
                    await AuthorizeAsync(current);
                    try {
                        await uploads.AttachForAgentAsync(graph.Project, agent, source.Name, source.Bytes.ToArray(), AuthorizeAsync, current);
                        return new(cs ? "Příloha je uložená v projektu." : "Attachment saved to the project.");
                    } catch (SharedProjectUploads.RejectedException rejected) {
                        return new(rejected.Message, Succeeded: false);
                    }
                })
            };
        }
        if (request.Action == SharedActionKind.ProjectEdit && request.Edits.Length == 0 &&
            !graph.Features.HasFlag(ProjectWorkspaceFeatures.Gantt)) {
            return new(Explain(ProjectEditBlock.UserGantt, cs), usage);
        }
        if (request.Action == SharedActionKind.OtherProjectChange) {
            var guidance = cs
                ? "Tuto změnu sdílený chat nepodporuje v jednom kroku. Při vytváření větve přidávejte uzly postupně od rodiče. Pro ostatní typy uzlů použijte editor struktury. Nic se neuložilo."
                : "Shared chat cannot apply this change in one step. Add non-task nodes one at a time, starting with the parent. Use the structure editor for other types and settings. Nothing was saved.";
            return new(string.IsNullOrWhiteSpace(request.Answer) ? guidance : $"{request.Answer.Trim()}\n\n{guidance}", usage);
        }
        try {
            var edit = await projects.ReviewAsync(agent, thread, graph, request.Edits, AuthorizeAsync, token);
            var heading = cs ? "Návrh změn před uložením" : "Proposed changes for review";
            var preview = Preview(heading, graph.Name, edit.Description);
            if (request.Edits.Any(item => item.Kind == ProjectEditKind.AddTask && item.Minutes is null)) {
                preview += cs
                    ? "\n\n(*) Navrhuji výchozí délku z Ganttu. Jinou délku stačí napsat do chatu."
                    : "\n\n(*) Proposed default Gantt duration. You can request a different duration in chat.";
            }
            var saved = cs ? "Změny jsou uložené v projektu." : "Changes saved to the project.";
            return new(preview, usage) {
                Review = new(thread, agent, cs, async current => {
                    await SharedProjectEdits.ApplyAsync(edit, current);
                    return new(saved);
                })
            };
        } catch (ProjectEditRefusedException rejected) {
            return new(Explain(rejected.Reason, cs), usage);
        } catch (ProjectStructureGanttMutationException invalid) {
            return new(Explain(invalid.Code, cs), usage);
        } catch (ArgumentOutOfRangeException) {
            return new(Explain(ProjectEditBlock.Invalid, cs), usage);
        }
    }

    internal static LlmAttachment? SelectUpload(IReadOnlyList<LlmAttachment>? files, string? name, string question) {
        if (files is not { Count: > 0 }) {
            return null;
        }
        if (string.IsNullOrWhiteSpace(name)) {
            return files.Count == 1 ? files[0] : null;
        }
        var candidates = files.Count == 1 ? files : files.Where(file => IsNamed(file.Name)).Take(2).ToArray();
        return candidates.Count == 1 && candidates[0].Name.Equals(name, StringComparison.OrdinalIgnoreCase) ? candidates[0] : null;

        bool IsNamed(string candidate) {
            if (string.IsNullOrWhiteSpace(candidate)) {
                return false;
            }
            for (var offset = 0; offset < question.Length;) {
                var index = question.IndexOf(candidate, offset, StringComparison.OrdinalIgnoreCase);
                if (index < 0) {
                    return false;
                }
                offset = index + candidate.Length;
                if ((index == 0 || char.IsWhiteSpace(question[index - 1]) || "([\"'«„“".Contains(question[index - 1])) &&
                    (offset == question.Length || char.IsWhiteSpace(question[offset]) || ")]\"'»“”,!?;:".Contains(question[offset]) ||
                     question[offset] == '.' && (offset + 1 == question.Length || char.IsWhiteSpace(question[offset + 1])))) {
                    return true;
                }
            }
            return false;
        }
    }

    internal static string Preview(string heading, string name, string description) {
        var body = $"{name}\n{description}";
        var fence = "```";
        while (body.Contains(fence, StringComparison.Ordinal)) {
            fence += "`";
        }
        return $"{heading}\n\n{fence}\n{body}\n{fence}";
    }

    internal static string Explain(ProjectEditBlock reason, bool cs) => reason switch {
        ProjectEditBlock.UserStructure => cs
            ? "Nemáte oprávnění upravovat úkoly ani strukturu tohoto projektu. Požádejte vedoucího nebo správce o právo upravovat strukturu projektu."
            : "You cannot edit tasks or structure in this project. Ask your project lead or administrator for permission to edit project structure.",
        ProjectEditBlock.UserGantt => cs
            ? "Nemáte přístup ke Ganttu tohoto projektu. Požádejte vedoucího nebo správce o zpřístupnění Ganttu."
            : "You cannot access Gantt for this project. Ask your project lead or administrator for Gantt access.",
        ProjectEditBlock.UserSchedule => cs
            ? "Gantt můžete číst, ale nemáte právo měnit harmonogram. Požádejte vedoucího nebo správce o oprávnění upravovat harmonogram."
            : "You can view Gantt, but cannot change the schedule. Ask your project lead or administrator for permission to edit the schedule.",
        ProjectEditBlock.AgentTasks => cs
            ? "Váš účet má potřebná práva, ale tento agent nesmí měnit úkoly. Vyberte jiného agenta nebo požádejte správce o úpravu oprávnění agenta."
            : "Your account has access, but this agent cannot change tasks. Choose another agent or ask an administrator to review the agent’s permissions.",
        ProjectEditBlock.AgentStructure => cs
            ? "Tento agent nesmí měnit tyto uzly projektu. Vyberte jiného agenta nebo požádejte správce o oprávnění agenta upravovat strukturu."
            : "This agent cannot change these project nodes. Choose another agent or ask an administrator to enable structure edits for the agent.",
        ProjectEditBlock.HierarchyCycle => cs
            ? "Přesun by vytvořil cyklus. Vyberte cíl mimo přesouvanou větev."
            : "Moving this branch would create a cycle. Choose a destination outside the branch.",
        ProjectEditBlock.SameParent => cs
            ? "Uzel už je pod zvoleným rodičem. Není co přesouvat."
            : "The node is already under the selected parent. No move is needed.",
        ProjectEditBlock.RestrictedBranch => cs
            ? "V této větvi lze přesouvat jen viditelné textové uzly bez úkolů, souborů a spravovaných položek. Použijte editor struktury."
            : "Only visible text nodes without tasks, files or managed items can be moved here. Use the structure editor.",
        ProjectEditBlock.InvalidDuration => cs
            ? "Délka úkolu musí být alespoň jedna minuta a nejvýše 365 dní. Zadejte jinou délku."
            : "Task duration must be between one minute and 365 days. Specify a different duration.",
        ProjectEditBlock.MissingNodeTitle => cs
            ? "Jak se má nový uzel jmenovat? Můžete také napsat jeho obsah."
            : "What should the new node be called? You can also provide its content.",
        ProjectEditBlock.MissingTarget => cs
            ? "Kterou položku máte na mysli? Uveďte její přesný název a případně nadřazenou větev."
            : "Which item do you mean? Specify its exact name and, if needed, the parent branch.",
        ProjectEditBlock.MissingChange => cs
            ? "Co se má u této položky změnit?"
            : "What should change on this item?",
        ProjectEditBlock.MissingDependency => cs
            ? "Uveďte prosím oba úkoly a jejich pořadí. Který má skončit jako první?"
            : "Specify both tasks and their order. Which one should finish first?",
        ProjectEditBlock.InvalidProgress => cs
            ? "Zadejte postup od 0 do 100 %." : "Enter progress from 0 to 100%.",
        ProjectEditBlock.InvalidPriority => cs
            ? "Zadejte prioritu od 1 do 6 nebo 0 pro její zrušení." : "Enter a priority from 1 to 6 or 0 to clear it.",
        ProjectEditBlock.ConflictingProgress => cs
            ? "Změna stavu přepočítá postup. Chcete změnit stav, nebo nastavit procento dokončení?"
            : "Changing status recalculates progress. Should I set the status or the completion percentage?",
        ProjectEditBlock.InvalidTiming => cs
            ? "U fáze uveďte začátek v UTC a případně kladnou délku do 365 dní. U milníku stačí okamžik v UTC."
            : "Specify a UTC start for a phase, optionally with a positive duration up to 365 days. A milestone takes only a UTC instant.",
        ProjectEditBlock.MissingTaskTitle => cs
            ? "Jak se má nový úkol jmenovat?"
            : "What should the new task be called?",
        ProjectEditBlock.MissingStart => cs
            ? "Na který úkol má nový úkol navazovat? Případně zadejte datum a čas začátku v UTC."
            : "Which task should the new task follow? You can also specify a start date and time in UTC.",
        ProjectEditBlock.PredecessorOverlap => cs
            ? "Nový úkol by začal před dokončením předchůdce. Zadejte pozdější začátek nebo nechte úkol navázat přímo na jeho konec."
            : "The new task would start before its predecessor finishes. Choose a later start or let it start when its predecessor ends.",
        ProjectEditBlock.NoPlan => cs
            ? "Chybí platný uložený termín. Uveďte začátek v UTC nebo nejdřív uložte termíny předchůdce v Ganttu."
            : "A saved schedule is missing. Specify a UTC start or first save the predecessor’s dates in Gantt.",
        ProjectEditBlock.Stale => cs
            ? "Podklady se změnily nebo návrh vypršel. Obnovte projekt a vyžádejte si nový návrh."
            : "The data changed or the proposal expired. Refresh the project and request a new proposal.",
        ProjectEditBlock.Mixed or ProjectEditBlock.TooMany => cs
            ? "Požádejte o jednu změnu uzlu nebo o 1 až 12 změn v Ganttu najednou."
            : "Request one structure node change or 1–12 Gantt changes at a time.",
        _ => cs ? "Návrh nelze bezpečně provést. Zkontrolujte cílové položky, termíny a návaznosti. Nic se neuložilo."
            : "Invalid proposal. Check the target items, dates and dependencies. Nothing was saved."
    };

    internal static string Explain(ProjectStructureGanttMutationErrorCode reason, bool cs) => reason switch {
        ProjectStructureGanttMutationErrorCode.CycleDetected => cs ? "Vznikl by cyklus závislostí. Nic se neuložilo."
            : "This link would create a cycle. Nothing was saved.",
        ProjectStructureGanttMutationErrorCode.TaskNotFound => cs
            ? "Úkol se v aktuálním Ganttu nepodařilo najít. Zadejte jeho přesný název."
            : "The task could not be matched in the current Gantt. Specify its exact name.",
        ProjectStructureGanttMutationErrorCode.DuplicateDependency => cs
            ? "Tato návaznost už existuje. Nic se nezměnilo."
            : "This dependency already exists. Nothing changed.",
        ProjectStructureGanttMutationErrorCode.DependencyNotFound => cs
            ? "Tato návaznost v plánu není. Zkontrolujte pořadí předchůdce a následníka."
            : "This dependency is missing from the plan. Check the order of the predecessor and successor.",
        ProjectStructureGanttMutationErrorCode.ProjectionOnlySchedule => Explain(ProjectEditBlock.NoPlan, cs),
        ProjectStructureGanttMutationErrorCode.StaleTask => Explain(ProjectEditBlock.Stale, cs),
        _ => Explain(ProjectEditBlock.Invalid, cs)
    };

    internal static string ScopeFor(SharedActionKind action) => Module(action, false).Scope;

    private static (string Scope, string Area) Module(SharedActionKind action, bool cs) => action switch {
        SharedActionKind.CrmChange or SharedActionKind.CrmPerson or SharedActionKind.CrmOrganization or SharedActionKind.CrmAffiliation => (ApiAccessScopeNames.WriteCrmHr, "CRM / HR"),
        SharedActionKind.CapabilityChange => (ApiAccessScopeNames.WriteAgents, cs ? "úpravy dovedností, nástrojů a serverů MCP" : "editing skills, tools and MCP servers"),
        SharedActionKind.AgentTemplate or SharedActionKind.CreateAgentTemplate => (ApiAccessScopeNames.WriteAgents, cs ? "šablony agentů" : "agent templates"),
        SharedActionKind.RunProcess => (ApiAccessScopeNames.ExecuteProcesses, cs ? "spuštění procesu" : "running processes"),
        SharedActionKind.EditProcess or SharedActionKind.RenameProcessStep => (ApiAccessScopeNames.WriteProcesses, cs ? "úpravy procesů" : "editing processes"),
        SharedActionKind.RunWorkflow or SharedActionKind.TestDraft => (ApiAccessScopeNames.ExecuteWorkflows, cs ? "spuštění workflow" : "running workflows"),
        SharedActionKind.CreateWorkflow or SharedActionKind.EditWorkflow => (ApiAccessScopeNames.WriteWorkflows, cs ? "úpravy workflow" : "editing workflows"),
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    internal static string ExplainModule(SharedActionKind action, IEnumerable<string> scopes, bool cs) {
        var (scope, area) = Module(action, cs);
        if (!scopes.Contains(scope)) {
            return cs ? $"Nemáte oprávnění pro {area}. Požádejte vedoucího nebo správce o úpravu práv."
                : $"Your account lacks permission for {area}. Ask your lead or administrator to review your access.";
        }
        if (action == SharedActionKind.CapabilityChange) {
            return cs
                ? "Sdílený chat nepodporuje úpravy dovedností, nástrojů ani serverů MCP. Sdílený katalog je pouze pro čtení. Požádejte správce o změnu ve zdrojovém pracovním prostoru. Nic se nezměnilo."
                : "Shared chat does not support editing skills, tools or MCP servers. The shared catalog is read-only. Ask the operator to make the change in the source workspace. Nothing changed.";
        }
        return cs ? $"Sdílený chat zatím tuto akci nepodporuje ({area}). Použijte příslušný editor. Nic se nezměnilo."
            : $"Shared chat does not yet support this operation ({area}). Use the corresponding editor. Nothing changed.";
    }
}
