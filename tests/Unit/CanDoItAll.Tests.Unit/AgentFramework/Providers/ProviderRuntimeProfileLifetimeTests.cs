using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.ProviderRuntime;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;

namespace CanDoItAll.Tests.Unit.AgentFramework.Providers;

public sealed class ProviderRuntimeProfileLifetimeTests {
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Reading_an_older_snapshot_late_cannot_retire_a_newer_runtime() {
        var profile = ProviderHistoryTestDriver.Provider();
        var old = ProviderRuntimeDescriptor.FromProfile(profile);
        var current = ProviderRuntimeDescriptor.FromProfile(profile with { BaseUrl = "https://replacement.example.test/v1" });
        var source = new DelayedSource(old, current);
        await using var pool = CreatePool(source, new ProviderHistoryTestDriver());
        var reading = pool.GetRequiredAsync(profile.Id).AsTask();
        await source.Captured.Task.WaitAsync(Guard);
        IProviderRuntimeHandle newer;
        try {
            newer = await pool.GetRequiredAsync(profile.Id).AsTask().WaitAsync(Guard);
            Assert.Equal(current.Key, newer.Key);
        } finally {
            source.Resume.TrySetResult();
        }

        var late = await reading.WaitAsync(Guard);
        Assert.Equal(current.Key, late.Key);
        Assert.False(newer.IsDisposed);
        Assert.Same(newer, await pool.GetRequiredAsync(profile.Id));
    }

    [Fact]
    public async Task Replacing_configuration_allows_an_active_call_to_finish_without_admitting_more_work_to_its_generation() {
        var profile = ProviderHistoryTestDriver.Provider();
        var store = new ProviderProfileRuntimeDescriptorStore();
        store.Upsert(profile);
        await using var pool = CreatePool(store, new ProviderHistoryTestDriver());
        var original = await pool.GetRequiredAsync(profile.Id);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new ProviderRuntimeDispatchRequest<int>(new(profile, AgentProviderCapabilityKind.ChatCompletion,
            AgentProviderOperationKind.CompleteChat, profile.DefaultModel), 1);
        var active = original.DispatchAsync(request, async (context, token) => {
            started.SetResult();
            await release.Task.WaitAsync(token);
            return context.Descriptor.BaseUrl;
        });
        await started.Task.WaitAsync(Guard);
        var attempts = 0;
        var waiting = original.DispatchAsync(request, (_, _) => Task.FromResult(Interlocked.Increment(ref attempts)));
        try {
            Assert.False(waiting.IsCompleted);
            var changed = profile with { BaseUrl = "https://replacement.example.test/v1" };
            store.Upsert(changed);
            var replacement = await pool.GetRequiredAsync(profile.Id).AsTask().WaitAsync(Guard);
            Assert.NotSame(original, replacement);
            Assert.Equal(changed.BaseUrl, replacement.Descriptor.BaseUrl);
            await Assert.ThrowsAsync<ObjectDisposedException>(() =>
                original.DispatchAsync(request, (_, _) => Task.FromResult(2)).WaitAsync(Guard));
        } finally {
            release.TrySetResult();
        }
        Assert.Equal(profile.BaseUrl, await active.WaitAsync(Guard));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiting.WaitAsync(Guard));
        Assert.Equal(0, attempts);
    }

    [Fact]
    public async Task Stale_profile_is_rejected_before_lookup_and_again_after_waiting_for_a_lane() {
        var source = new Generations();
        var profile = ProviderHistoryTestDriver.Provider() with { RuntimeGeneration = source.Current };
        var store = new ProviderProfileRuntimeDescriptorStore(source);
        await using var pool = CreatePool(store, new ProviderHistoryTestDriver());
        var original = await pool.AcquireAsync(store, profile, default);
        var release = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new ProviderRuntimeDispatchRequest<int>(new(profile, AgentProviderCapabilityKind.ChatCompletion,
            AgentProviderOperationKind.CompleteChat, profile.DefaultModel), 1);
        var active = original.DispatchAsync(request, (_, token) => release.Task.WaitAsync(token));
        var attempts = 0;
        var waiting = original.DispatchAsync(request, (_, _) => Task.FromResult(Interlocked.Increment(ref attempts)));
        try {
            Assert.False(waiting.IsCompleted);
            source.Current = Guid.NewGuid();
        } finally {
            release.TrySetResult(1);
        }
        Assert.Equal(1, await active.WaitAsync(Guard));
        await Assert.ThrowsAsync<InvalidOperationException>(() => waiting.WaitAsync(Guard));
        Assert.Equal(0, attempts);
        var updated = profile with { RuntimeGeneration = source.Current };
        var current = await pool.AcquireAsync(store, updated, default);
        Assert.NotEqual(current.Key, original.Key);
        await Assert.ThrowsAsync<InvalidOperationException>(() => pool.AcquireAsync(store, profile, default).AsTask());
        Assert.Same(current, await pool.GetRequiredAsync(profile.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Invalid_or_projected_decision_configuration_cannot_restore_manual_chat(bool malformed) {
        var profile = ProviderHistoryTestDriver.Provider();
        var model = profile.DefaultModel;
        var projected = profile with {
            ConfigurationJson = malformed
                ? """{"decisionModels":[null]}"""
                : DecisionModelPolicy.Write("{}", [new(model, DecisionProtocol.OpenAI, profile.BaseUrl, DecisionOnly: true)]),
            ModelSelectionConstraint = new ProviderModelSelectionConstraint([model])
        };
        Assert.Empty(DecisionModelPolicy.Targets(projected));
        Assert.False(DecisionModelPolicy.SupportsChat(projected, model));
        Assert.Throws<ProviderModelSelectionException>(() => new ProviderDispatchQuery(projected,
            AgentProviderCapabilityKind.ChatCompletion, AgentProviderOperationKind.CompleteChat, model));
    }

    private sealed class Generations : IProviderRuntimeGenerationSource {
        public Guid Current { get; set; } = Guid.NewGuid();
        public bool IsCurrent(Guid providerProfileId, Guid generation) => Current == generation;
    }

    [Fact]
    public async Task Dedicated_model_accepts_decision_while_the_chat_model_is_busy_and_rejects_manual_chat() {
        const string dedicated = "decision-model";
        var source = ProviderHistoryTestDriver.Provider();
        var profile = source with {
            SuggestedModels = [source.DefaultModel, dedicated],
            ConfigurationJson = DecisionModelPolicy.Write(source.ConfigurationJson,
                [new(dedicated, DecisionProtocol.OpenAI, source.BaseUrl, DecisionOnly: true)])
        };
        var driver = new ProviderHistoryTestDriver();
        var store = new ProviderProfileRuntimeDescriptorStore();
        await using var pool = CreatePool(store, driver);
        var chat = new ProviderBackedLlmInvocationAdapter(store, pool);
        var decisions = new ProviderBackedDecisionInvocationAdapter(new ProfileSource(profile), store, pool, chat);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = chat.InvokeAsync(new LlmInvocationRequest(profile, profile.DefaultModel,
            [new LlmMessage(LlmMessageRole.User, "Chat.")]) {
            RevalidateAsync = async token => {
                entered.SetResult();
                await release.Task.WaitAsync(token);
            }
        });
        try {
            await entered.Task.WaitAsync(Guard);
            var target = new DecisionTarget(profile.Id, dedicated, DecisionProtocol.OpenAI);
            var decision = await decisions.InvokeAsync(new(Guid.NewGuid(), target, "Decision.", [new("check", "Is this a check?")]))
                .WaitAsync(Guard);
            Assert.Equal(target, decision.Target);
            Assert.Equal(1, driver.Calls);
            var manual = new LlmInvocationRequest(profile, dedicated, [new LlmMessage(LlmMessageRole.User, "Chat.")]);
            var denied = await Assert.ThrowsAsync<LlmInvocationException>(() => chat.InvokeAsync(manual));
            Assert.IsType<ProviderModelSelectionException>(denied.InnerException);
            Assert.Equal(1, driver.Calls);
        } finally {
            release.TrySetResult();
        }
        Assert.Equal(profile.DefaultModel, (await pending.WaitAsync(Guard)).Model);
        Assert.Equal(2, driver.Calls);
    }

    private static ProviderRuntimePool CreatePool(IProviderRuntimeDescriptorSource source, ProviderHistoryTestDriver driver) =>
        new(source, new ProviderRuntimeHandleFactory(new AgentProviderDriverRegistry([driver])));

    private sealed class ProfileSource(ProviderProfile profile) : IProviderRuntimeProfileSource {
        public Task<ProviderProfile?> GetProviderAsync(Guid providerId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProviderProfile?>(profile.Id == providerId ? profile : null);

        public Task<IReadOnlyList<ProviderProfile>> ListProvidersAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProviderProfile>>([profile]);
    }

    private sealed class DelayedSource(ProviderRuntimeDescriptor first, ProviderRuntimeDescriptor current)
        : IProviderRuntimeDescriptorSource {
        private int reads;
        public TaskCompletionSource Captured { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ProviderRuntimeDescriptor> GetRequiredAsync(Guid providerProfileId, CancellationToken cancellationToken = default) {
            if (Interlocked.Increment(ref reads) != 1) {
                return current;
            }
            Captured.SetResult();
            await Resume.Task.WaitAsync(cancellationToken);
            return first;
        }
    }
}
