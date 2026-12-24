using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration;

[Trait("Category", "HostPlatform")]
public sealed class InferenceAdmissionPersistenceTests {
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task One_owner_wins_and_only_its_initial_claim_can_finish(bool postgres) {
        await using var environment = CanDoItAllTestEnvironment.Create("inference-claims");
        var profile = postgres ? environment.CreatePostgreSqlProfile("primary") : environment.CreateInMemoryProfile("primary");
        var options = new TestHarnessOptions { TestEnvironment = environment, ActiveProfile = profile };
        await using var first = await TestApplication.CreateAsync(options);
        await using var second = postgres ? await TestApplication.CreateAsync(options) : null;
        var left = first.Services.GetRequiredService<InferenceAdmissions>();
        var right = second?.Services.GetRequiredService<InferenceAdmissions>() ??
            ActivatorUtilities.CreateInstance<InferenceAdmissions>(first.Services);
        Assert.NotSame(left, right);
        var key = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contenders = Enumerable.Range(0, 12).Select(async index => {
            await start.Task;
            return await (index % 2 == 0 ? left : right).ClaimAsync(key, owner, PromptChannel.Decision,
                $"fingerprint-{index}", default);
        }).ToArray();
        start.SetResult();
        var results = await Task.WhenAll(contenders);
        var claim = Assert.Single(results, result => result.Acquired).Admission;
        Assert.All(results, result => {
            Assert.Equal(claim.OperationId, result.Admission.OperationId);
            Assert.Equal(claim.Fingerprint, result.Admission.Fingerprint);
            Assert.Equal(InferenceAdmissionStatus.Inspecting, result.Admission.Status);
        });
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => right.FinishAsync(
            claim with { OperationId = Guid.NewGuid() }, InferenceAdmissionStatus.Denied, 1, default));
        await left.FinishAsync(claim, InferenceAdmissionStatus.Uncertain, 4, default);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            right.FinishAsync(claim, InferenceAdmissionStatus.Completed, 4, default));
        var replay = await right.ClaimAsync(key, owner, PromptChannel.Decision, claim.Fingerprint, default);
        Assert.False(replay.Acquired);
        Assert.Equal(InferenceAdmissionStatus.Uncertain, replay.Admission.Status);
        Assert.Equal(4, replay.Admission.PolicyRevision);
        Assert.True((await right.ClaimAsync(key, Guid.NewGuid(), PromptChannel.Decision, claim.Fingerprint, default)).Acquired);
        var agent = await left.ClaimAsync(key, Guid.Empty, PromptChannel.AgentChatApi, claim.Fingerprint, default);
        Assert.True(agent.Acquired);
        Assert.False((await right.ClaimAsync(key, Guid.Empty, PromptChannel.AgentChatApi, "different", default)).Acquired);
        await left.FinishAsync(agent.Admission, InferenceAdmissionStatus.Denied, null, default);
        await Assert.ThrowsAsync<ArgumentException>(() => left.ClaimAsync(key, Guid.Empty, PromptChannel.Decision, "x", default));
        await Assert.ThrowsAsync<ArgumentException>(() => left.ClaimAsync(key, owner, PromptChannel.Decision, new string('x', 513), default));
        await Assert.ThrowsAsync<ArgumentException>(() => left.ClaimAsync(Guid.Empty, owner, PromptChannel.Decision, "x", default));
    }
}
