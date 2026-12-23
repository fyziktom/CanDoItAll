using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static CanDoItAll.Tests.Integration.Api.ApiUserSessionIntegrationTests;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class PromptDetectorEvidenceIntegrationTests {
    private const string Path = "/api/prompt-firewall";
    private static readonly PromptInput Input = new(PromptChannel.AgentRunApi, "!!!");
    private static readonly PromptRule Rule = new("inspect", [Input.Channel], PromptProtection.Enforce,
        PromptDetector.Classifier, Low: 0.6, High: 0.8);

    [Fact]
    public async Task Simulation_and_live_rules_agree_without_publishing_or_reusing_simulated_evidence() {
        var password = Password();
        await using var host = await CreateHostAsync(password, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(15));
        var client = host.Client;
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var firewall = host.App.Services.GetRequiredService<IPromptFirewall>();
        var draft = new PromptPolicyDraft(0, true, "No features", [
            Rule,
            Rule with { Name = "similarity", Detector = PromptDetector.Similarity, Low = 0, High = 0.5 },
            Rule with { Name = "pattern", Detector = PromptDetector.Pattern, Mode = PromptProtection.Observe }
        ]);
        using var response = await client.PostAsJsonAsync(Path + "/simulate", new { Draft = draft, Input });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var simulation = (await response.Content.ReadFromJsonAsync<Simulation>())!;
        Assert.False(simulation.Allowed);
        Assert.Equal(PromptVerdict.Uncertain, simulation.Verdict);
        Assert.Equal(3, simulation.Observations.Length);
        Assert.Equal(PromptInspection.Bypassed, await firewall.InspectAsync(Input));
        Assert.Empty((await client.GetFromJsonAsync<PromptObservation[]>(Path + "/observations"))!);
        using var activate = await client.PostAsJsonAsync(Path, draft);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
        Assert.Equal(new PromptInspection(false, PromptVerdict.Uncertain), await firewall.InspectAsync(Input));
        var actual = (await client.GetFromJsonAsync<PromptObservation[]>(Path + "/observations"))!;
        Assert.Equal(3, actual.Length);
        foreach (var prediction in simulation.Observations) {
            var row = Assert.Single(actual, item => item.Rule == prediction.Rule);
            Assert.NotEqual(prediction.InspectionId, row.InspectionId);
            Assert.Equal(PromptEvidenceKind.NoFeatures, row.Evidence);
            Assert.Equal(PromptVerdict.Uncertain, row.Verdict);
            Assert.Null(row.Score);
            Assert.Equal((prediction.Evidence, prediction.Verdict, prediction.Score), (row.Evidence, row.Verdict, row.Score));
        }
    }

    [Fact]
    public async Task Legacy_classifier_cannot_be_activated_and_deactivation_does_not_require_it_to_be_usable() {
        var password = Password();
        await using var host = await CreateHostAsync(password, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(15));
        var client = host.Client;
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var factory = host.App.Services.GetRequiredService<IDbContextFactory<PromptsDbContext>>();
        var legacy = new PromptClassifierRecord {
            AtUtc = DateTimeOffset.UnixEpoch, Publisher = "previous", SourceDigest = "legacy",
            Model = JsonSerializer.Serialize(new { Weights = new double[4096], Intercept = 0.0 }), Report = "{}"
        };
        await using (var db = await factory.CreateDbContextAsync()) {
            db.Add(legacy);
            await db.SaveChangesAsync();
        }
        var draft = new PromptPolicyDraft(0, true, "Obsolete", [Rule with { ClassifierId = legacy.Id }]);
        using var publish = await client.PostAsJsonAsync(Path, draft);
        Assert.Equal(HttpStatusCode.BadRequest, publish.StatusCode);
        using var pause = await client.PostAsJsonAsync(Path, draft with { Enabled = false });
        Assert.Equal(HttpStatusCode.OK, pause.StatusCode);
    }

    [Fact]
    public async Task Shared_cascade_runs_one_probe_per_inspection_and_classifies_each_rule_separately() {
        var password = Password();
        var probe = new Probe(0.5);
        await using var host = await CreateHostAsync(password, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(15),
            configureServices: services => services.AddSingleton<IPromptDecisionProbe>(probe));
        var client = host.Client;
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var cascade = Rule with { Detector = PromptDetector.Cascade, ProviderId = Guid.NewGuid(), Model = "local" };
        var draft = new PromptPolicyDraft(0, true, "Cascade", [
            cascade with { Name = "observe", Mode = PromptProtection.Observe, Low = 0, High = 0.5 },
            cascade
        ]);
        using var simulate = await client.PostAsJsonAsync(Path + "/simulate", new { Draft = draft, Input });
        Assert.Equal(HttpStatusCode.OK, simulate.StatusCode);
        var preview = (await simulate.Content.ReadFromJsonAsync<Simulation>())!;
        Assert.True(preview.Allowed);
        Assert.Equal(1, probe.Calls);
        Assert.True(probe.Background);
        using var publish = await client.PostAsJsonAsync(Path, draft);
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        var firewall = host.App.Services.GetRequiredService<IPromptFirewall>();
        Assert.Equal(new PromptInspection(true, PromptVerdict.Risk), await firewall.InspectAsync(Input));
        Assert.Equal(2, probe.Calls);
        Assert.False(probe.Background);
        var observations = (await client.GetFromJsonAsync<PromptObservation[]>(Path + "/observations"))!;
        Assert.Equal(2, observations.Length);
        Assert.Single(observations.Select(item => item.Probe!.OperationId).Distinct());
        Assert.NotEqual(preview.Observations[0].Probe!.OperationId, observations[0].Probe!.OperationId);
        Assert.All(observations, row => {
            Assert.Equal(PromptEvidenceKind.NoFeatures, row.FirstStageEvidence);
            Assert.Null(row.FirstStageScore);
            Assert.Equal(PromptEvidenceKind.Score, row.Evidence);
            Assert.Equal(0.5, row.Score);
            Assert.Equal(row.Mode == PromptProtection.Observe ? PromptVerdict.Risk : PromptVerdict.Clear, row.Verdict);
        });
        Assert.False((await firewall.InspectAsync(Input with { HasAttachments = true })).Allowed);
        Assert.Equal(2, probe.Calls);
    }

    [Theory]
    [InlineData(0.7, PromptProbeOutcome.Completed, PromptVerdict.Uncertain)]
    [InlineData(0.1, PromptProbeOutcome.InvalidResponse, PromptVerdict.Unavailable)]
    [InlineData(1.1, PromptProbeOutcome.Completed, PromptVerdict.Unavailable)]
    [InlineData(0.2, PromptProbeOutcome.Capacity, PromptVerdict.Capacity)]
    public async Task Unresolved_second_stage_has_no_third_call_and_unambiguous_first_stage_needs_none(double score,
        PromptProbeOutcome outcome, PromptVerdict verdict) {
        var password = Password();
        var probe = new Probe(score, outcome);
        await using var host = await CreateHostAsync(password, firewallUntil: DateTimeOffset.UtcNow.AddMinutes(15),
            configureServices: services => services.AddSingleton<IPromptDecisionProbe>(probe));
        var client = host.Client;
        SetToken(client, (await LoginAsync(client, "admin", password)).Token);
        var cascade = Rule with { Detector = PromptDetector.Cascade, ProviderId = Guid.NewGuid(), Model = "local" };
        var draft = new PromptPolicyDraft(0, true, "Cascade", [cascade]);
        using var publish = await client.PostAsJsonAsync(Path, draft);
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        var firewall = host.App.Services.GetRequiredService<IPromptFirewall>();
        Assert.Equal(new PromptInspection(false, verdict), await firewall.InspectAsync(Input));
        Assert.Equal(1, probe.Calls);
        var clear = cascade with { Low = Math.BitDecrement(1d), High = 1d };
        using var update = await client.PostAsJsonAsync(Path, draft with { ExpectedRevision = 1, Rules = [clear] });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var labelled = PromptSafetyCorpus.Samples().First(item => item.Label == PromptSafetyLabel.Benign);
        Assert.Equal(new PromptInspection(true, PromptVerdict.Clear), await firewall.InspectAsync(Input with { Text = labelled.Input }));
        Assert.Equal(1, probe.Calls);
    }

    private sealed record Simulation(bool Allowed, PromptVerdict Verdict, PromptObservation[] Observations);

    private sealed class Probe(double score, PromptProbeOutcome outcome = PromptProbeOutcome.Completed) : IPromptDecisionProbe {
        public int Calls { get; private set; }
        public bool Background { get; private set; }

        public async Task<PromptProbeResult> InspectAsync(PromptProbeRequest request, CancellationToken token) {
            await request.RevalidateAsync(token);
            Calls++;
            Background = request.IsBackground;
            return new(score, new(request.OperationId, outcome));
        }
    }
}
