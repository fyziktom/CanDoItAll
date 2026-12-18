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

internal sealed class SharedAgentAutomation(SharedAutomationReader reader, SharedWorkflowExecution workflows,
    SharedProcessExecution processes, SharedRunCosts costs, SharedProjectWebSession session,
    RemoteWorkflowCatalog portable, SharedResourceAuthorization resources,
    IAgentFrameworkWorkspaceService catalog, ICrmPartyCommandService crm, PartyDirectoryService directory, TimeProvider clock) {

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
        if (action is SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson or SharedActionKind.CrmAffiliation && !MayCreateParty(actor)) {
            return Message("Pro zakládání v CRM potřebujete přístup operátora pracovního prostoru a čtení i zápis CRM. Požádejte správce o kontrolu přístupu.",
                "Creating CRM records requires workspace operation and CRM read/write access. Ask an administrator to review your access.");
        }
        if (action == SharedActionKind.RunWorkflow && !actor.Scopes.Contains(ApiAccessScopeNames.ReadWorkflows)) {
            return Message("Nemáte přístup ke katalogu workflow. Požádejte vedoucího nebo správce o oprávnění číst workflow.",
                "You cannot read the workflow catalog. Ask your lead or administrator for workflow read access.");
        }
        if (action is SharedActionKind.RunProcess or SharedActionKind.RenameProcessStep && !actor.Scopes.Contains(ApiAccessScopeNames.ReadProcesses)) {
            return Message("Nemáte přístup ke katalogu procesů. Požádejte vedoucího nebo správce o oprávnění číst procesy.",
                "You cannot read the process catalog. Ask your lead or administrator for process read access.");
        }
        if (action is SharedActionKind.CrmChange or SharedActionKind.AgentTemplate or SharedActionKind.EditWorkflow or SharedActionKind.CapabilityChange) {
            return new(SharedChatActions.ExplainModule(action, actor.Scopes, cs), usage);
        }
        if (action == SharedActionKind.CreateAgentTemplate && !SharedResourceAuthorization.CanInspectCapabilities(actor)) {
            return Message("K založení šablony potřebujete přístup operátora a oprávnění číst i upravovat agenty. Požádejte správce.",
                "Creating a template requires workspace operation and read/write access to agents. Contact an administrator.");
        }
        if (!await SupportsAsync(agent, action, token)) {
            return action switch {
                SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson or SharedActionKind.CrmAffiliation => Message("Tento agent nemá oprávnění měnit záznamy CRM. Požádejte správce o přidělení oprávněného HR agenta.",
                    "This agent cannot change CRM records. Ask your administrator for an authorized HR agent."),
                SharedActionKind.RunProcess => Message("Tento agent nemá povolené spuštění procesu. Požádejte správce o kontrolu přístupu agenta k procesům.",
                    "This agent cannot launch processes. Ask an administrator to review the agent’s process access."),
                SharedActionKind.CreateAgentTemplate => Message("Tento agent nesmí zakládat šablony. Vyberte HR agenta s oprávněním zakládat agenty.",
                    "Choose the managed HR agent with permission to create agents to draft a template."),
                SharedActionKind.EditProcess or SharedActionKind.RenameProcessStep => Message("Tento agent nemá povolené změny procesu. Požádejte správce o kontrolu přístupu agenta k procesům.",
                    "This agent cannot change processes. Ask an administrator to review the agent’s process access."),
                _ => Message("Tento agent nemá přidělenou požadovanou akci pro workflow. Zkuste Workflow Curator Agent, pokud ho máte k dispozici, nebo požádejte správce o kontrolu schopností agenta.",
                    "This agent is not assigned the requested workflow operation. Choose Workflow Curator Agent if available, or ask an administrator to check the agent’s capabilities.")
            };
        }
        if (action is SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson) {
            return PrepareParty();
        }
        if (action == SharedActionKind.CreateAgentTemplate) {
            return PrepareTemplate();
        }
        if (action == SharedActionKind.CrmAffiliation) {
            return await PrepareAffiliationAsync();
        }
        if (action is SharedActionKind.CreateWorkflow or SharedActionKind.TestDraft) {
            return await PrepareDraftAsync();
        }
        if (action is not (SharedActionKind.RunWorkflow or SharedActionKind.RunProcess or SharedActionKind.RenameProcessStep)) {
            return new(SharedChatActions.ExplainModule(action, actor.Scopes, cs), usage);
        }
        if (string.IsNullOrWhiteSpace(request.Name)) {
            return Missing();
        }
        if (action != SharedActionKind.RenameProcessStep && project is not null && !(await costs.OptionsAsync(token)).Any(item =>
                item.Id == project.ProjectId && item.LifetimeId == project.LifetimeId)) {
            return Message("Pro přiřazení nákladů je potřeba oprávnění upravovat strukturu a číst Manager Summary projektu.",
                "Charging a project requires permission to edit structure and read Manager Summary.");
        }
        var headingRun = (cs ? "Spustit s účtováním do " : "Start and charge to ") + (graph?.Name ?? (cs ? "pracovního prostoru" : "workspace"));
        return action == SharedActionKind.RunWorkflow ? await PrepareWorkflowAsync() : await PrepareProcessAsync();

        bool Supplied(string value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit &&
            !value.Any(char.IsControl) && question.Contains(value, StringComparison.Ordinal);

        SharedModelReply PrepareTemplate() {
            if (request.Name is not { } name || !Supplied(name, 120) || string.IsNullOrWhiteSpace(request.InstructionsText)) {
                return Message("Zadejte přesný název nové šablony a popis role.", "Provide the exact new template name and role description.");
            }
            var template = NewTemplate(name, request.InstructionsText);
            var heading = cs ? "Uložit koncept šablony do katalogu agentů. Bez publikace, modelu, nástrojů a přidělení uživatelům."
                : "Save a draft in the agent catalog. No publication, model, tools or user assignments.";
            return new(SharedChatActions.Preview(heading, template.Name, template.Instructions), usage) {
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    if (!SharedResourceAuthorization.CanInspectCapabilities(await session.RequireAccountAsync(current))) {
                        throw new UnauthorizedAccessException();
                    }
                    if ((await catalog.ListAgentsAsync(true, current)).Any(item => item.Name == template.Name)) {
                        return new(cs ? "Jméno už je obsazeno. Zvolte jiný název šablony."
                            : "That name is in use. Choose another template name.", Succeeded: false);
                    }
                    await RequireAsync(current);
                    await catalog.SaveAgentDefinitionAsync(template, current);
                    return new(cs ? "Šablona byla uložena jako koncept. Před použitím ji musí správce zkontrolovat a nastavit model."
                        : "Template saved as a draft. An administrator must review it and select a model before use.");
                })
            };
        }

        SharedModelReply PrepareStepRename(SharedProcessGraph? process, string name) {
            if (process?.Editor?.StepEditor is not { } editor) {
                return Message("Nemáte právo upravovat tento proces. Požádejte vedoucího nebo správce o přístup k úpravám definice.",
                    "You cannot edit this process. Ask your lead or administrator for edit access to the definition.");
            }
            if (request.Rename is not { } rename || !Supplied(rename.Step, 200) || !Supplied(rename.NewTitle, 200) ||
                !Supplied(name, 200) || rename.NewTitle.Trim() != rename.NewTitle ||
                editor.StepDrafts.Any(step => step.Basic.Title == rename.NewTitle)) {
                return Message("Uveďte přesný název procesu, původní název kroku a nový, dosud nepoužitý název.",
                    "Specify the exact process name, old step title, and an unused new step title.");
            }
            var steps = editor.StepDrafts.Where(step => step.Basic.Title == rename.Step).ToArray();
            if (steps.Length != 1) {
                return Message("Krok nenalezen nebo jeho název není jednoznačný. Ověřte název v editoru procesu.",
                    "Step title is missing or ambiguous. Check it in the process editor.");
            }
            var change = new ProcessStepTitleChange(editor.DefinitionKey, steps[0].Basic.StepKey, editor.VersionToken,
                rename.Step, rename.NewTitle, intent);
            var heading = cs ? "Přejmenovat krok v konceptu procesu pro celý pracovní prostor. Publikovaná verze se nezmění."
                : "Rename a step in the workspace process draft. The published version will stay unchanged.";
            return new(SharedChatActions.Preview(heading, name, $"{rename.Step} → {rename.NewTitle}"), usage) {
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    if (await reader.RenameStepAsync(change, RequireAsync, current) != ProcessAuthoringOutcome.Accepted) {
                        throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
                    }
                    return new(cs ? "Název kroku je uložený v konceptu procesu." : "Step renamed in the process draft.");
                })
            };
        }

        SharedModelReply PrepareParty() {
            if (request.Name is null || !Supplied(request.Name, CrmPartyCommandLimits.MaximumDisplayNameLength)) {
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

        async Task<SharedModelReply> PrepareAffiliationAsync() {
            if (request.Name is not { } person || request.Affiliation is not { } link ||
                !Supplied(person, CrmPartyCommandLimits.MaximumDisplayNameLength) ||
                !Supplied(link.Organization, CrmPartyCommandLimits.MaximumDisplayNameLength) ||
                link.JobTitle is { } job && !Supplied(job, PartyOrganizationAffiliationLimits.MaximumJobTitleLength)) {
                return Message("Ve zprávě uveďte přesné jméno osoby, organizace a případnou pracovní pozici.",
                    "Include the exact person and organization names and optional job title in the message.");
            }

            var employee = await directory.FindVisiblePartyAsync(person, PartyType.Person, token);
            var company = await directory.FindVisiblePartyAsync(link.Organization, PartyType.Organization, token);
            if (employee is null || company is null) {
                return Message("Osobu nebo organizaci se nepodařilo jednoznačně vybrat. Zkontrolujte přesné názvy a přístup v CRM.",
                    "A unique match for both entries is required. Check names and visibility in CRM.");
            }
            var connections = await crm.ListAffiliationsAsync(employee.Id, token);
            if (connections.IsFailure || connections.Value is not { } links || links.Any(item => item.OrganizationPartyId == company.Id && item.AffiliationKind == link.Kind)) {
                return Message("Před přidáním zkontrolujte stávající vazby v CRM. Duplicitní ani neověřenou vazbu nelze přidat.",
                    "Check existing links in CRM. Duplicate or unverified links cannot be added.");
            }
            await RequireAsync(token);
            var heading = cs ? "Přidat vazbu v CRM bez změny hlavní organizace" : "Link in CRM without changing the primary organization";
            var label = $"{person} → {company.DisplayName}";
            var details = link.JobTitle is null ? link.Kind.ToString() : $"{link.Kind} · {link.JobTitle}";
            return new(SharedChatActions.Preview(heading, label, details), usage) {
                Review = new(thread, agent, cs, async current => {
                    await RequireAsync(current);
                    if (!MayCreateParty(await session.RequireAccountAsync(current)) || actor.UserId is not Guid author) {
                        throw new UnauthorizedAccessException();
                    }
                    if (await directory.FindVisiblePartyAsync(person, PartyType.Person, current) != employee ||
                        await directory.FindVisiblePartyAsync(link.Organization, PartyType.Organization, current) != company) {
                        throw new ProjectEditRefusedException(ProjectEditBlock.Stale);
                    }
                    var saved = await crm.UpsertAffiliationAsync(new(null, employee.Id, company.Id, link.Kind, false, link.JobTitle ?? ""),
                        author.ToString("D"), current);
                    return saved.IsFailure
                        ? new(cs ? "CRM odmítlo vazbu. Zkontrolujte stávající vazby v adresáři." : "CRM rejected the link. Check existing affiliations.", Succeeded: false)
                        : new(cs ? "Vazba je uložená v CRM." : "Link saved in CRM.");
                })
            };
        }

        async Task<SharedModelReply> PrepareDraftAsync() {
            var draft = action == SharedActionKind.TestDraft ? previous :
                new SharedTextWorkflow(request.Name?.Trim() ?? "", request.InstructionsText?.Trim() ?? "", request.Steps);
            if (draft?.CreateComponents(agent, clock.GetUtcNow()) is not { } components ||
                action == SharedActionKind.TestDraft && request.Name is not null && !Match(draft.Name) ||
                await portable.PrepareComponentsForReviewAsync(draft.Name, components, token) is not { } document) {
                return Message("Upřesněte název a zadání textového workflow v tomto vlákně. Použijte jeden až pět různě pojmenovaných navazujících textových kroků.",
                    "Specify a name and instructions for a text workflow in this thread. Use one to five sequential text steps with distinct names.");
            }
            var heading = cs ? "Ověřený soukromý koncept ve vlákně. V katalogu zatím není." : "Validated private draft in this thread. Not published to the catalog.";
            var sequence = string.Join("\n", components.Select((step, index) => $"{index + 1}. {step.Name} · {agent.Model}\n{step.Instructions}"));
            var body = SharedChatActions.Preview(heading, draft.Name, sequence);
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
            async ValueTask CheckExecutionAsync(CancellationToken current) {
                await RequireAsync(current);
                if (!(await session.RequireAccountAsync(current)).Scopes.Contains(ApiAccessScopeNames.ExecuteWorkflows) ||
                    !await SupportsAsync(agent, SharedActionKind.TestDraft, current)) {
                    throw new UnauthorizedAccessException();
                }
            }
            var test = cs ? $"Zkouška použije kredit modelu pro {components.Length} volání. Vstup"
                : $"The test uses model credit for {components.Length} calls. Input";
            return reply with {
                Answer = body + "\n\n" + SharedChatActions.Preview(test, draft.Name, request.Input),
                Review = new(thread, agent, cs, current => SharedTextWorkflow.TryStepsAsync(
                    components, request.Input, cs, CheckExecutionAsync, sample, current))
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
            if (action == SharedActionKind.RenameProcessStep) {
                return PrepareStepRename(process, matches[0].Name);
            }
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

    internal static AgentEditorModel NewTemplate(string name, string instructions) => new() {
        Name = name.Trim(), RoleTitle = name.Trim(), Instructions = instructions.Trim(),
        IsTemplate = true, Status = AgentLifecycleStatus.Draft, ApiAvailable = false, SharedTemplate = false,
        TemplateKey = $"hr-draft-{Guid.NewGuid():N}",
        Permissions = new(CanUseTools: false, CanAskOtherAgents: false, CanEscalateToHuman: false, CanObserveOtherAgents: false,
            CanScheduleWork: false, RequiresApprovalForExternalCalls: true, AllowedSecrets: [])
    };

    private static bool MayCreateParty(ApiSessionIdentity viewer) => viewer.Scopes.Contains(ApiAccessScopeNames.OperateSharedWorkspace)
        && viewer.Scopes.Contains(ApiAccessScopeNames.ReadCrmHr) && viewer.Scopes.Contains(ApiAccessScopeNames.WriteCrmHr);

    private async Task<bool> SupportsAsync(AgentDefinition agent, SharedActionKind action, CancellationToken token) {
        var snapshot = (await catalog.LoadCatalogSnapshotAsync(token)).Snapshot.Catalog;
        var active = snapshot.Agents.SingleOrDefault(item => item.Id == agent.Id);
        if (active is not { IsTemplate: false, Status: AgentLifecycleStatus.Active, Permissions.CanUseTools: true } ||
            active.UpdatedAtUtc != agent.UpdatedAtUtc) {
            throw new UnauthorizedAccessException();
        }
        if (action is SharedActionKind.RunProcess or SharedActionKind.EditProcess or SharedActionKind.RenameProcessStep) {
            return AgentProcessAccessMetadata.Read(active.ConfigurationJson) is { CanRead: true, CanWrite: true };
        }
        var capabilities = snapshot.Capabilities.ToArray();
        return action switch {
            SharedActionKind.CreateWorkflow => WorkflowCuratorAgentRuntimeAuthorizationPolicy.IsManagedCuratorActor(agent) &&
                WorkflowCuratorAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, WorkflowCuratorToolPolicy.WorkflowCuratorDraftCreate),
            SharedActionKind.TestDraft or SharedActionKind.RunWorkflow =>
                WorkflowAgentRuntimeAuthorizationPolicy.IsEligibleActor(agent) &&
                WorkflowAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, WorkflowToolPolicy.WorkflowsRunStart),
            SharedActionKind.CreateAgentTemplate => HrAgentRuntimeAuthorizationPolicy.IsManagedHrActor(agent) &&
                HrAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, HrAgentToolPolicy.HrAgentCreate, requiresCrmScope: false),
            SharedActionKind.CrmAffiliation => HrAgentRuntimeAuthorizationPolicy.IsManagedHrActor(agent) &&
                HrAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, HrAgentToolPolicy.HrCrmSearch, requiresCrmScope: true) &&
                HrAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, HrAgentToolPolicy.HrCrmPartyAffiliationsList, requiresCrmScope: true) &&
                HrAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, HrAgentToolPolicy.HrCrmAffiliationUpsert, requiresCrmScope: true),
            SharedActionKind.CrmOrganization or SharedActionKind.CrmPerson => HrAgentRuntimeAuthorizationPolicy.IsManagedHrActor(agent) &&
                HrAgentRuntimeAuthorizationPolicy.IsToolAuthorized(agent, capabilities, HrAgentToolPolicy.HrCrmPartyCreate, requiresCrmScope: true),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
    }
}
