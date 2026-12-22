#:property PublishAot=false
#:project ../../src/MAF/Common/CanDoItAll.AgentFramework.Models/CanDoItAll.AgentFramework.Models.csproj

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.AgentFramework.Models;

if (args.Length is not (1 or 4) || !Uri.TryCreate(args[0], UriKind.Absolute, out var host) ||
    !host.IsLoopback || host.Scheme is not ("http" or "https") || host.UserInfo.Length != 0 ||
    host.PathAndQuery != "/" || host.Fragment.Length != 0) {
    Console.Error.WriteLine("Usage: CreateDecisionExamples.cs <loopback origin> [refund|meeting <profile GUID> <model>]");
    return 2;
}

using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) {
    BaseAddress = new(host, "/api/workflows/")
};
if (Environment.GetEnvironmentVariable("CANDOITALL_EXAMPLE_TOKEN") is { Length: > 0 } token) {
    client.DefaultRequestHeaders.Authorization = new("Bearer", token);
}

try {
    var providers = await client.GetFromJsonAsync<WorkflowProviderOption[]>("provider-options") ?? [];
    var available = providers.Where(provider => provider.IsEnabled)
        .SelectMany(provider => provider.DecisionTargets.Where(target => target.ProviderProfileId == provider.ProviderProfileId));
    if (args.Length == 1) {
        foreach (var item in available) {
            var provider = providers.Single(provider => provider.ProviderProfileId == item.ProviderProfileId);
            Console.WriteLine($"{provider.Name} | {item.ProviderProfileId:D} | {item.Model} | {item.Protocol}");
        }
        return 0;
    }

    var example = args[1] switch {
        "refund" => new Example(
            new(Guid.Parse("a1b53721-d54a-4efb-9ec4-b828e9862745")), new(Guid.Parse("7d74aa41-5c29-449d-bc8d-becc500d192f")),
            "Žádost o vrácení peněz", "Refundace?", "Žádá zákazník výslovně o vrácení peněz za objednávku?",
            "Prosím o vrácení celé částky za tuto objednávku.", "Kdy mi dorazí objednávka?",
            "Žádost o refundaci", "Jiný požadavek"),
        "meeting" => new Example(
            new(Guid.Parse("865d0eae-6ce4-4666-b2dc-83dffced4e65")), new(Guid.Parse("edd4325f-7576-4a62-abf0-444bb849631e")),
            "Domluvení schůzky", "Schůzka?", "Žádá autor zprávy o sjednání nové schůzky?",
            "Domluvte mi prosím na pátek schůzku s účetní.", "Pošlete mi zápis ze včerejší schůzky.",
            "Návrh nové schůzky", "Bez nové schůzky"),
        _ => null
    };
    if (example is null || !Guid.TryParse(args[2], out var profile) ||
        available.Where(item => item.ProviderProfileId == profile && item.Model == args[3]).ToArray() is not [var target]) {
        Console.Error.WriteLine("Choose refund or meeting and exactly one enabled decision target from the list.");
        return 2;
    }

    var path = $"definitions/{example.Id}";
    var catalog = await client.GetFromJsonAsync<WorkflowCatalogItem[]>(
        $"definitions?externalNamespace={Example.Namespace}&externalKey={args[1]}") ?? throw new JsonException();
    if (catalog.Any(entry => entry.Id != example.Id)) {
        Console.Error.WriteLine("The example key is already in use. No changes made.");
        return 1;
    }
    var saved = await ReadAsync<WorkflowDefinitionDetail>(path);
    if (saved is not null) {
        var decision = saved.Definition.Graph.Nodes.SingleOrDefault(node => node.Id == Example.JudgeId)?.Settings;
        if (decision?.ComponentId != example.Component || decision.ProviderProfileId != profile ||
            decision.Model != target.Model || decision.Decision?.Protocol != target.Protocol) {
            Console.Error.WriteLine("The example ID is already in use with different settings. No changes made.");
            return 1;
        }
        Console.WriteLine($"Already present, left unchanged: {example.Id}");
    } else {
        var component = await ReadAsync<LlmCallComponent>($"components/{example.Component}");
        if (component is null) {
            await CreateAsync("components", example.Call(target));
        } else if (component.ProviderProfileId != profile || component.Model != target.Model ||
            component.ModelSettings.DecisionOnly != target.Protocol || component.Instructions != example.Question) {
            Console.Error.WriteLine("The component ID is already in use with different settings. No changes made.");
            return 1;
        }
        await CreateAsync("definitions", example.Draft(target, args[1]));
        saved = await ReadAsync<WorkflowDefinitionDetail>(path);
    }
    if (saved is null || !saved.Validation.Succeeded) {
        Console.Error.WriteLine("Definition missing or invalid. Inspect the example in the workflow editor.");
        return 1;
    }
    Console.WriteLine(new Uri(host, $"/agents/workflows/{example.Id}"));
    return 0;
} catch (Exception error) when (error is HttpRequestException or OperationCanceledException or JsonException) {
    var reason = error is HttpRequestException { StatusCode: { } status } ? $"HTTP {(int)status}" : error.GetType().Name;
    Console.Error.WriteLine($"Workflow API failed ({reason}). Verify the server and access before retrying.");
    return 1;
}

async Task<T?> ReadAsync<T>(string path) where T : class {
    using var response = await client.GetAsync(path);
    if (response.StatusCode == HttpStatusCode.NotFound) {
        return null;
    }
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<T>() ?? throw new JsonException();
}

async Task CreateAsync<T>(string path, T request) {
    using var response = await client.PostAsJsonAsync(path, request);
    response.EnsureSuccessStatusCode();
}

sealed record Example(WorkflowId Id, WorkflowComponentId Component, string Title, string Label, string Question, string Positive,
    string Negative, string YesLabel, string NoLabel) {
    public const string Namespace = "candoitall.decision-examples";
    public static readonly WorkflowNodeId JudgeId = new("judge");
    private static readonly WorkflowNodeId Start = new("start");
    private static readonly WorkflowNodeId End = new("end");
    private static readonly WorkflowPortId Input = new("workflow:input");
    private static readonly WorkflowPortId Output = new("workflow:output");
    private static readonly WorkflowValueShape Message = new(WorkflowValueShapeKind.Json, "", "Zpráva v poli message");
    private static readonly WorkflowValueShape Verdict = WorkflowDecisionBinding.Output;
    private const string Path = "$.message";

    public LlmCallComponentSaveRequest Call(DecisionTarget target) => new(
        Component, $"Rozhodnutí · {Title} ({target.Protocol})", target.ProviderProfileId, target.Model, WorkflowModality.Text,
        new(null, null, false, "") { DecisionOnly = target.Protocol }, Question, Message, Verdict,
        new(false, false, false, false, false, true));

    public WorkflowDefinitionSaveRequest Draft(DecisionTarget target, string key) {
        var steps = new List<WorkflowNode> {
            Node(Start, WorkflowNodeKind.Start, "Zpráva", null, Message, 90, 330),
            Node(JudgeId, WorkflowNodeKind.LlmCall, Label, Message, Verdict, 470, 330, target)
        };
        var edges = new List<WorkflowEdge> { Connect(Start, JudgeId) };
        AddBranch(WorkflowDecisionBinding.Yes, "Ano", YesLabel, 110);
        AddBranch(WorkflowDecisionBinding.Uncertain, "Nejisté", "K ručnímu posouzení", 330);
        AddBranch(WorkflowDecisionBinding.No, "Ne", NoLabel, 550);
        steps.Add(Node(End, WorkflowNodeKind.End, "Výsledek a pravděpodobnost", Verdict, null, 1230, 330));
        return new(Id, null, $"Ukázka · {Title} ({target.Protocol})",
            $"{Question} Model čte pouze pole message. Příklad pro ano — {Positive} Příklad pro ne — {Negative} Větve vracejí výsledek bez dalších akcí.",
            WorkflowLifecycleStatus.Draft, new(Start, steps, edges),
            new(WorkflowRuntimeBackendKind.InProcess, true, false, false, false)) {
            ExternalNamespace = Namespace,
            ExternalKey = key,
            InputParameters = [new("message", "Zpráva", WorkflowInputParameterKind.Text, true, "Text k posouzení", Path, Positive,
                WorkflowInputParameterOptionSource.None, null, null, Positive)]
        };

        void AddBranch(string outcome, string caption, string name, int y) {
            var branch = new WorkflowNodeId(outcome);
            steps.Add(Node(branch, WorkflowNodeKind.StrictLogic, name, Verdict, Verdict, 850, y));
            edges.Add(Connect(JudgeId, branch) with {
                Kind = WorkflowEdgeKind.Conditional,
                Routing = WorkflowEdgeRouting.SwitchCase(WorkflowDecisionBinding.OutcomePath, JsonSerializer.Serialize(outcome),
                    WorkflowRouteValueKind.String, caption)
            });
            edges.Add(Connect(branch, End));
        }
    }

    private static WorkflowEdge Connect(WorkflowNodeId from, WorkflowNodeId to) =>
        new(new($"{from.Value}-to-{to.Value}"), from, Output, to, Input, WorkflowEdgeKind.Direct, "");

    private WorkflowNode Node(WorkflowNodeId id, WorkflowNodeKind kind, string name, WorkflowValueShape? input,
        WorkflowValueShape? output, int x, int y, DecisionTarget? target = null) {
        var ports = new List<WorkflowPort>();
        if (input is not null) {
            ports.Add(new(Input, "Vstup", WorkflowPortDirection.Input, input, true));
        }
        if (output is not null) {
            ports.Add(new(Output, "Výstup", WorkflowPortDirection.Output, output, true));
        }
        var settings = new WorkflowNodeSettings(null, null, null, null, "", input, output);
        if (target is not null) {
            settings = settings with {
                ComponentId = Component, Instructions = Question, Decision = new(target.Protocol, Path),
                ProviderProfileId = target.ProviderProfileId, Model = target.Model
            };
        }
        return new(id, kind, name, ports, settings, x, y);
    }
}
