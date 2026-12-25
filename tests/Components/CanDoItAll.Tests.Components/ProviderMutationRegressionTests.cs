using System.Reflection;
using Bunit;
using CanDoItAll.AgentFramework.Providers.UI;
using CanDoItAll.Editing;
using ProviderEditingOpening = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderEditingOpening;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.AgentFramework.Pages.Components;
using Microsoft.Extensions.DependencyInjection;
using RuntimeAdministration = CanDoItAll.Modules.AgentFramework.ProviderManagement.IProviderRuntimeAdministrationService;
using ProjectionException = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderCatalogProjectionException;
using ProjectionKind = CanDoItAll.Modules.AgentFramework.ProviderManagement.ProviderCatalogProjectionOperationKind;

namespace CanDoItAll.Tests.Components.AgentFramework;

public sealed class ProviderMutationRegressionTests {
    [Fact]
    public async Task New_commit_projection_failure_retains_identity_without_another_write() {
        var reads = new Reads();
        var runtime = DispatchProxy.Create<RuntimeAdministration, RuntimeProxy>();
        var proxy = (RuntimeProxy)(object)runtime;
        proxy.Save = _ => Task.FromException<Guid>(new ProjectionException(reads.Id, ProjectionKind.Upsert,
            "Read the committed provider.", new IOException("Projection unavailable")));
        await using var harness = await ComponentTestHarness.CreateAsync(services => {
            services.AddSingleton<IProviderProfilesReads>(reads);
            services.AddSingleton(runtime);
        });
        var cut = harness.Context.Render<AgentProviderProfilesPanel>();
        cut.WaitForElement("[data-testid='providers-name-input']");
        await cut.Find("[data-testid='providers-new']").ClickAsync();
        cut.Find("[data-testid='providers-model-input']").Input("model");
        await cut.FindComponent<ProviderProfileEditorForm>().Find("form").SubmitAsync();
        var draft = Assert.IsType<ProviderProfileEditorModel>(cut.FindComponent<ProviderProfileEditorForm>().Instance.Context.Model);
        Assert.Equal(reads.Id, draft.Id);
        Assert.Equal(1, proxy.WriteCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pending_save_owns_submission_and_preserves_later_edits(bool firstSave) {
        var reads = new Reads();
        var pending = new TaskCompletionSource<Guid>();
        ProviderProfileEditorModel? submitted = null;
        var runtime = DispatchProxy.Create<RuntimeAdministration, RuntimeProxy>();
        ((RuntimeProxy)(object)runtime).Save = model => {
            submitted = model;
            return pending.Task;
        };
        await using var harness = await ComponentTestHarness.CreateAsync(services => {
            services.AddSingleton<IProviderProfilesReads>(reads);
            services.AddSingleton(runtime);
        });
        var cut = harness.Context.Render<AgentProviderProfilesPanel>();
        cut.WaitForElement("[data-testid='providers-name-input']");
        if (firstSave) {
            await cut.Find("[data-testid='providers-new']").ClickAsync();
            cut.Find("[data-testid='providers-model-input']").Input("model");
        }
        cut.Find("[data-testid='providers-name-input']").Input("Submitted");
        var context = cut.FindComponent<ProviderProfileEditorForm>().Instance.Context;
        var save = cut.FindComponent<ProviderProfileEditorForm>().Find("form").SubmitAsync();
        cut.WaitForAssertion(() => Assert.NotNull(submitted));
        cut.Find("[data-testid='providers-name-input']").Input("Later edit");
        var capturedName = submitted!.Name;
        var independent = !ReferenceEquals(context.Model, submitted);
        await cut.InvokeAsync(() => pending.SetResult(reads.Id));
        await save;
        Assert.True(independent);
        Assert.Equal("Submitted", capturedName);
        Assert.Same(context, cut.FindComponent<ProviderProfileEditorForm>().Instance.Context);
        var draft = (ProviderProfileEditorModel)context.Model;
        Assert.Equal(reads.Id, draft.Id);
        Assert.Equal("Later edit", draft.Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Changing_trust_requires_a_current_review_even_when_some_uses_are_hidden(bool editAfterReview) {
        var reads = new Reads();
        var runtime = DispatchProxy.Create<RuntimeAdministration, RuntimeProxy>();
        var proxy = (RuntimeProxy)(object)runtime;
        proxy.Save = _ => Task.FromResult(reads.Id);
        var notices = new LimitedReview();
        await using var harness = await ComponentTestHarness.CreateAsync(services => {
            services.AddSingleton<IProviderProfilesReads>(reads);
            services.AddSingleton<IProviderModelNotices>(notices);
            services.AddSingleton(runtime);
        });
        var cut = harness.Context.Render<AgentProviderProfilesPanel>();
        cut.WaitForElement("[data-testid='provider-private-input']").Change(true);
        await cut.FindComponent<ProviderProfileEditorForm>().Find("form").SubmitAsync();
        var confirm = cut.WaitForElement("[data-testid='provider-impact-confirm']");
        Assert.Equal(0, proxy.WriteCount);
        Assert.Equal(reads.Id, notices.ProviderId);
        if (editAfterReview) {
            cut.Find("[data-testid='providers-name-input']").Input("Later edit");
        }
        await confirm.ClickAsync();
        Assert.Equal(editAfterReview ? 0 : 1, proxy.WriteCount);
        Assert.True(notices.Grant?.IsDisposed);
    }

    private sealed class LimitedReview : IProviderModelNotices {
        public Guid ProviderId { get; private set; }
        public EditingUiGrant? Grant { get; private set; }
        public ProviderLifecycleSnapshot CaptureLifecycle() => new("test", (_, _, _) => null);
        public void Defer(ProviderEditingOpening opening) { }
        public Task ObserveAsync(ProviderEditingOpening opening, Func<bool> busy, Action<string?> notify, CancellationToken token) =>
            Task.CompletedTask;

        public Task<ModelReviewSnapshot> ReadImpactAsync(ProviderEditingOpening opening, Guid providerId, CancellationToken token) {
            ProviderId = providerId;
            Grant = new(new(opening.Scope, EditingOwner.ProviderModelReview), opening.PrincipalStamp, "Reviewer");
            return Task.FromResult(new ModelReviewSnapshot(new("test", DateTimeOffset.UtcNow, [], ["Restricted"]), Grant,
                new Dictionary<ModelUseKey, ModelRepairSource>()));
        }
    }

    public class RuntimeProxy : DispatchProxy {
        public Func<ProviderProfileEditorModel, Task<Guid>> Save { get; set; } = _ => throw new InvalidOperationException();
        public int WriteCount { get; private set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) {
            if (targetMethod?.Name == nameof(RuntimeAdministration.SaveProviderEditorAsync)) {
                WriteCount++;
                return SaveEditorAsync((ProviderProfileEditorModel)args![0]!);
            }
            throw new InvalidOperationException("Unexpected runtime operation.");
        }
        private async Task<ProviderProfileEditorModel> SaveEditorAsync(ProviderProfileEditorModel request) {
            var accepted = ProviderEditorSubmission.Copy(request);
            accepted.Id = await Save(request);
            accepted.ExpectedConcurrencyToken = Guid.NewGuid();
            return accepted;
        }
    }

    private sealed class Reads : IProviderProfilesReads {
        public Guid Id { get; } = Guid.NewGuid();
        public Task<ProviderProfilesCatalog> LoadCatalogAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(new ProviderProfilesCatalog([new ProviderProfile(Id, "Saved", ProviderKind.OpenAi,
                string.Empty, string.Empty, "model", ProviderTransportKind.Responses, true, true, true, false, true,
                "{}", string.Empty, string.Empty, null, ["model"])], new([])));
        public Task<ProviderProfileEditorModel> LoadEditorAsync(Guid providerId, CancellationToken cancellationToken = default)
            => Task.FromResult(new ProviderProfileEditorModel { Id = Id, Name = "Saved", DefaultModel = "model", SuggestedModels = ["model"] });
    }
}

