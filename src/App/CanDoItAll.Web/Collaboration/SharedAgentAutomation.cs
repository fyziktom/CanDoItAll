using CanDoItAll.Composition;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Processes.Application;
using CanDoItAll.Processes.Projections;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Collaboration;

internal sealed record SharedTextWorkflow(string Name, string Instructions) {
    internal LlmCallComponent? CreateComponent(AgentDefinition agent, DateTimeOffset now) {
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 200 || Name.Any(char.IsControl) ||
            string.IsNullOrWhiteSpace(Instructions) || Instructions.Length > 4000) {
            return null;
        }
        return new LlmCallComponent(WorkflowComponentId.New(), Name, agent.ProviderProfileId, agent.Model,
            WorkflowModality.Text, new(null, null, false, ""), Instructions, WorkflowValueShape.Text, WorkflowValueShape.Text,
            AgentPermissionsPolicy.Default, now, now);
    }
}

internal sealed class SharedAgentAutomation(SharedAutomationReader reader, SharedWorkflowExecution workflows,
    SharedProcessExecution processes, SharedRunCosts costs, SharedProjectWebSession session,
    RemoteWorkflowCatalog portable, SharedResourceAuthorization resources,
    IAgentFrameworkWorkspaceService catalog, ICrmPartyCommandService crm, TimeProvider clock) {

    internal async Task<SharedModelReply> PrepareAsync(SharedActionRequest request, string question, AgentDefinition agent, Guid thread,
        SharedStructureGraph? graph, SharedTurnUsage usage, SharedTextWorkflow? previous,
        Func<CancellationToken, ValueTask> authorize, Func<string, string, CancellationToken, Task<SharedModelReply>> sample,
        CancellationToken token) {
        var cs = request.Language == "cs";
        var action = request.Action;
        var actor = await session.RequireAccountAsync(token);
        var project = graph is null ? null : new ProjectCostScope(graph.Project.ProjectId, graph.Project.LifetimeId);
        var intent = Guid.NewGuid();
        var scope = SharedChatActions.ScopeFor(action);
        async ValueTask RequireAsync(CancellationToken current) {
            await authorize(current);
            var viewer = await session.RequireAccountAsync(current);
            if (viewer.UserId != actor.UserId || !viewer.Scopes.Contains(scope) || !await SupportsAsync(agent, action, current)) {
                throw new UnauthorizedAccessException();
            }
        }
        SharedModelReply Message(string czech, string english) => new(cs ? czech : english, usage);
        SharedModelReply Missing() => Message("Zadejte přesný, jednoznačný název z přiděleného katalogu. Pokud tam položku nevidíte, požádejte vedoucího o přístup.",
            "Use a unique exact name from your assigned catalog. If the item is missing, ask your lead for access.");
        SharedModelReply NotGranted() => Message("Váš účet nemá povolené spuštění této konkrétní definice. Požádejte vedoucího nebo správce o přístup ke spuštění.",
            "Your account cannot run this specific definition. Ask your lead or administrator for execute access.");
        bool Match(string name) => string.Equals(name.Trim(), request.Name?.Trim(), StringComparison.OrdinalIgnoreCase);
        if (action is SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson && !MayCreateParty(actor)) {
            return Message("Pro zakládání v CRM potřebujete přístup operátora pracovního prostoru a čtení i zápis CRM. Požádejte správce o kontrolu přístupu.",
                "Creating CRM records requires workspace operation and CRM read/write access. Ask an administrator to review your access.");
        }
        if (action == SharedActionKind.RunWorkflow && !actor.Scopes.Contains(ApiAccessScopeNames.ReadWorkflows)) {
            return Message("Nemáte přístup ke katalogu workflow. Požádejte vedoucího nebo správce o oprávnění číst workflow.",
                "You cannot read the workflow catalog. Ask your lead or administrator for workflow read access.");
        }
        if (action == SharedActionKind.RunProcess && !actor.Scopes.Contains(ApiAccessScopeNames.ReadProcesses)) {
            return Message("Nemáte přístup ke katalogu procesů. Požádejte vedoucího nebo správce o oprávnění číst procesy.",
                "You cannot read the process catalog. Ask your lead or administrator for process read access.");
        }
        if (action is SharedActionKind.CrmChange or SharedActionKind.AgentTemplate or SharedActionKind.EditWorkflow) {
            return new(SharedChatActions.ExplainModule(action, actor.Scopes, cs), usage);
        }
        if (!await SupportsAsync(agent, action, token)) {
            return action switch {
                SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson => Message("Tento agent nemá oprávnění měnit záznamy CRM. Požádejte správce o přidělení oprávněného HR agenta.",
                    "This agent cannot change CRM records. Ask your administrator for an authorized HR agent."),
                SharedActionKind.RunProcess => Message("Tento agent nemá povolené spuštění procesu. Požádejte správce o kontrolu přístupu agenta k procesům.",
                    "This agent cannot launch processes. Ask an administrator to review the agent’s process access."),
                SharedActionKind.EditProcess => Message("Tento agent nemá povolené změny procesu. Požádejte správce o kontrolu přístupu agenta k procesům.",
                    "This agent cannot change processes. Ask an administrator to review the agent’s process access."),
                _ => Message("Tento agent nemá přidělenou požadovanou akci pro workflow. Zkuste Workflow Curator Agent, pokud ho máte k dispozici, nebo požádejte správce o kontrolu schopností agenta.",
                    "This agent is not assigned the requested workflow operation. Choose Workflow Curator Agent if available, or ask an administrator to check the agent’s capabilities.")
            };
        }
        if (action is SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson) {
            return PrepareParty();
        }
        if (action is SharedActionKind.CreateWorkflow or SharedActionKind.TestDraft) {
            return await PrepareDraftAsync();
        }
        if (action is not (SharedActionKind.RunWorkflow or SharedActionKind.RunProcess)) {
            return new(SharedChatActions.ExplainModule(action, actor.Scopes, cs), usage);
        }
        if (string.IsNullOrWhiteSpace(request.Name)) {
            return Missing();
        }
        if (project is not null && !(await costs.OptionsAsync(token)).Any(item =>
                item.Id == project.ProjectId && item.LifetimeId == project.LifetimeId)) {
            return Message("Pro přiřazení nákladů je potřeba oprávnění upravovat strukturu a číst Manager Summary projektu.",
                "Charging a project requires permission to edit structure and read Manager Summary.");
        }
        var headingRun = (cs ? "Spustit s účtováním do " : "Start and charge to ") + (graph?.Name ?? (cs ? "pracovního prostoru" : "workspace"));
        return action == SharedActionKind.RunWorkflow ? await PrepareWorkflowAsync() : await PrepareProcessAsync();

        SharedModelReply PrepareParty() {
            if (string.IsNullOrWhiteSpace(request.Name) || !question.Contains(request.Name, StringComparison.Ordinal) ||
                request.Name.Any(char.IsControl)) {
                return Message("Zadejte přesný název nového záznamu.", "Provide the exact name of the new entry.");
            }
            var kind = action == SharedActionKind.CrmPerson ? PartyType.Person : PartyType.Organization;
            var heading = cs ? "Založit koncept v adresáři CRM" : "Create a draft in the CRM directory";
            return new(SharedChatActions.Preview(heading, kind.ToString(), request.Name), usage) {
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    if (!MayCreateParty(await session.RequireAccountAsync(current)) || actor.UserId is not Guid author) {
                        throw new UnauthorizedAccessException();
                    }
                    var created = await crm.CreatePartyAsync(new(kind, request.Name), author.ToString("D"), current);
                    return created.IsFailure
                        ? new(cs ? "CRM záznam odmítlo. Ověřte zadané údaje v adresáři." : "CRM rejected this entry. Check the details in the directory.", Succeeded: false)
                        : new(cs ? "Koncept je uložený v adresáři CRM." : "Draft saved in the CRM directory.");
                })
            };
        }

        async Task<SharedModelReply> PrepareDraftAsync() {
            var draft = action == SharedActionKind.TestDraft ? previous :
                new SharedTextWorkflow(request.Name?.Trim() ?? "", request.InstructionsText?.Trim() ?? "");
            if (draft?.CreateComponent(agent, clock.GetUtcNow()) is not { } component ||
                action == SharedActionKind.TestDraft && request.Name is not null && !Match(draft.Name) ||
                await portable.PrepareComponentForReviewAsync(component, token) is not { } document) {
                return Message("Upřesněte název a zadání textového workflow v tomto vlákně. Podporován je jeden krok modelu.",
                    "Specify a name and instructions for a text workflow in this thread. One model step is supported.");
            }
            var heading = cs ? "Ověřený soukromý koncept ve vlákně. V katalogu zatím není." : "Validated private draft in this thread. Not published to the catalog.";
            var body = SharedChatActions.Preview(heading, draft.Name, $"Start → {agent.Model} → End\n{draft.Instructions}");
            var archive = await PersonalWorkflowSubmission.PackageAsync(resources.ProfileId, document, null, token);
            await RequireAsync(token);
            var reply = new SharedModelReply(body, usage) { Workflow = draft, WorkflowSubmission = archive };
            if (string.IsNullOrWhiteSpace(request.Input)) {
                return reply with { Answer = body + (cs ? "\n\nPro test pošlete vzorový vstup." : "\n\nProvide a sample input to test it.") };
            }
            if (!actor.Scopes.Contains(ApiAccessScopeNames.ExecuteWorkflows)) {
                return reply with { Answer = body + "\n\n" + SharedChatActions.ExplainModule(SharedActionKind.TestDraft, actor.Scopes, cs) };
            }
            if (!await SupportsAsync(agent, SharedActionKind.TestDraft, token)) {
                return reply with { Answer = body + (cs ? "\n\nTento agent smí vytvořit návrh, ale nesmí ho otestovat. Požádejte správce o oprávnění agenta spouštět workflow."
                    : "\n\nThis agent can create drafts but cannot test them. Ask an administrator to grant the agent workflow execution capability.") };
            }
            var test = cs ? "Zkouška textového kroku spotřebuje kredit modelu. Vstup" : "Testing this text step uses model credit. Input";
            return reply with {
                Answer = body + "\n\n" + SharedChatActions.Preview(test, draft.Name, request.Input),
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    if (!(await session.RequireAccountAsync(current)).Scopes.Contains(ApiAccessScopeNames.ExecuteWorkflows) ||
                        !await SupportsAsync(agent, SharedActionKind.TestDraft, current)) {
                        throw new UnauthorizedAccessException();
                    }
                    var output = await sample(draft.Instructions, request.Input, current);
                    await RequireAsync(current);
                    return new((cs ? "Výsledek zkoušky textového kroku" : "Text step test result") + "\n\n" + output.Answer, output.Usage);
                })
            };
        }

        async Task<SharedModelReply> PrepareWorkflowAsync() {
            var page = await reader.WorkflowCatalogAsync(1, request.Name, null, null, token);
            var cards = page.Cards.Where(card => Match(card.Name)).ToArray();
            if (cards.Length != 1 || page.DefinitionCount > page.Cards.Count() ||
                await reader.WorkflowGraphAsync(cards[0].Id, null, token) is not { } definition || !Match(definition.Item.Name)) {
                return Missing();
            }
            if (!definition.CanExecute) {
                return NotGranted();
            }
            var item = definition.Item;
            if (item.Status != WorkflowLifecycleStatus.Active) {
                return Message($"Workflow není aktivní ({item.Status}). Požádejte vlastníka o aktivaci schválené verze.",
                    $"Workflow is not active ({item.Status}). Ask the owner to activate a reviewed version.");
            }
            if (!definition.Supported) {
                return Message("Toto workflow obsahuje uzly nepodporované ve sdíleném spouštění. Požádejte operátora o kontrolu definice.",
                    "This workflow has nodes unsupported in shared runs. Ask an operator to review the definition.");
            }
            var input = request.Input ?? "";
            return new(SharedChatActions.Preview(headingRun, item.Name, $"{item.VersionId.Value:D}\n{input}"), usage) {
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    if (await reader.WorkflowGraphAsync(item.Id.Value, null, current) is not { Executable: true } fresh ||
                        fresh.Item.VersionId != item.VersionId) {
                        throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
                    }
                    var run = await workflows.StartAsync(item, input, intent, current, project);
                    return new($"{(cs ? "Běh" : "Run")} {run.RunId.Value:D} · {run.State}",
                        Succeeded: run.State is not (WorkflowRunState.Failed or WorkflowRunState.Cancelled or WorkflowRunState.NotStarted));
                })
            };
        }

        async Task<SharedModelReply> PrepareProcessAsync() {
            if (!string.IsNullOrWhiteSpace(request.Input)) {
                return Message("Proces má předem dané vstupy. Tento způsob spuštění nepřijímá vlastní parametry.",
                    "The process has predefined inputs. This launch does not accept custom parameters.");
            }
            var source = await reader.ProcessesAsync(new(request.Name, null, ProcessDefinitionCatalogScopeKind.All, 25), token);
            var matches = source.Catalog.Items.Where(item => Match(item.Name) && source.Direct.Contains(item.Key)).ToArray();
            if (matches.Length != 1 || source.Catalog.MatchingDefinitionCount > source.Catalog.Items.Count) {
                return Missing();
            }
            var key = matches[0].Key;
            var processPolicy = AgentProcessAccessMetadata.Read(agent.ConfigurationJson);
            if (!processPolicy.AllowAllDefinitions && !processPolicy.AllowedDefinitionIds.Contains(ProcessDefinitionCatalogProjectionService.CreateDefinitionId(key).Value)) {
                return Message("Tento proces není v povoleném rozsahu agenta. Požádejte správce o kontrolu přidělených procesů.",
                    "This process is outside the agent’s scope. Ask an administrator to review its assigned processes.");
            }
            var process = await reader.ProcessGraphAsync(key.Value, token);
            if (process is null || process.Launch == SharedProcessLaunch.NotGranted) {
                return NotGranted();
            }
            if (!process.Executable || process.Canvas.Observation is not { PublishedId: { } publication } observed) {
                return process.Launch == SharedProcessLaunch.Unsupported
                    ? Message("Publikovaná verze obsahuje nepodporované kroky. Ve sdíleném režimu musí mít každý krok podporované workflow.",
                        "Every step must have a supported workflow for shared execution.")
                    : Message("Chybí dostupná publikovaná verze procesu. Požádejte vlastníka o kontrolu publikace.",
                        "There is no available process publication. Ask the owner to check its status.");
            }
            return new(SharedChatActions.Preview(headingRun, matches[0].Name, $"{publication:D}"), usage) {
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    var result = await processes.StartAsync(observed, intent, current, project);
                    var details = result.RunId is { } id ? id.Value.ToString("D") :
                        string.Join(", ", result.LaunchPlan.ReadinessFindings.Where(item => item.Severity == ProcessLaunchReadinessSeverity.Error)
                            .Select(item => item.Code).Distinct());
                    return new($"{(cs ? "Spuštění" : "Launch")} · {result.Stage} · {details}",
                        Succeeded: result.Stage is ProcessLaunchStage.Running or ProcessLaunchStage.Completed);
                })
            };
        }
    }

    private static bool MayCreateParty(ApiSessionIdentity viewer) => viewer.Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace)
        && viewer.Scopes.Contains(ApiAccessScopeNames.ReadCrmHr) && viewer.Scopes.Contains(ApiAccessScopeNames.WriteCrmHr);

    private async Task<bool> SupportsAsync(AgentDefinition agent, SharedActionKind action, CancellationToken token) {
        if (action is SharedActionKind.RunProcess or SharedActionKind.EditProcess) {
            return AgentProcessAccessMetadata.Read(agent.ConfigurationJson) is { CanRead: true, CanWrite: true };
        }
        var capabilities = (await catalog.LoadCatalogSnapshotAsync(token)).Snapshot.Catalog.Capabilities.ToArray();
        return action switch {
            SharedActionKind.CreateWorkflow => WorkflowCuratorAgentRuntimeAuthorizationPolicy.IsManagedCuratorActor(agent) &&
                WorkflowCuratorAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, WorkflowCuratorToolPolicy.WorkflowCuratorDraftCreate),
            SharedActionKind.TestDraft or SharedActionKind.RunWorkflow =>
                WorkflowAgentRuntimeAuthorizationPolicy.IsEligibleActor(agent) &&
                WorkflowAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, WorkflowToolPolicy.WorkflowsRunStart),
            SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson => HrAgentRuntimeAuthorizationPolicy.IsManagedHrActor(agent) &&
                HrAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, HrAgentToolPolicy.HrCrmPartyCreate, requiresCrmScope: true),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
    }
}
