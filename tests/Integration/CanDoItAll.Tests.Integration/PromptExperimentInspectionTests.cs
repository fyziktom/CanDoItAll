using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Api;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class PromptExperimentInspectionTests {
    [Fact]
    public void Managed_and_batch_use_identical_text_and_only_mark_uncovered_media() {
        var route = PromptExperimentDetectors.Targets.Single(target => target.Method == PromptExperimentMethod.Similarity);
        var input = new PromptExperimentInput(Guid.NewGuid(), new(route), "base", new("text/plain", "marker"u8.ToArray()), new("owner"));
        var text = PromptExperimentInspection.Text(input);
        var inspected = PromptExperimentInspection.Project(input, text, Allow, null);
        Assert.Equal("base\n\nmarker", text);
        Assert.Equal(text, inspected.Text);
        Assert.False(inspected.HasAttachments);
        var binary = input with { Attachment = new("image/png", [1]) };
        Assert.True(PromptExperimentInspection.Project(binary, PromptExperimentInspection.Text(binary), Allow, null).HasAttachments);
        Assert.Throws<PromptExperimentBlockedException>(() =>
            PromptExperimentInspection.Text(input with { Attachment = new("text/plain", [0xff]) }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancellation_after_model_completion_keeps_only_the_charge(bool duringInspection) {
        var response = new PromptExperimentResponse("sensitive", .91, 23, 5, .01m, RiskScore: .99);
        var permission = new PromptAuthorization(new(true, PromptVerdict.Clear)) { OutputMode = PromptOutputMode.Enforce };
        var guard = new InterruptedInspection();
        var error = await Assert.ThrowsAsync<PromptExperimentBlockedException>(() =>
            PromptExperimentInspection.ReleaseAsync(guard, Guid.NewGuid(), response, permission,
                duringInspection ? Allow : Cancel, null, default));
        Assert.Equal(duringInspection ? 1 : 0, guard.Calls);
        Assert.Equal(new PromptExperimentResponse("", InputTokens: 23, OutputTokens: 5, CostUsd: .01m), error.Billing);
    }

    private static ValueTask Allow(CancellationToken token) => ValueTask.CompletedTask;
    private static ValueTask Cancel(CancellationToken token) => throw new OperationCanceledException(token);

    private sealed class InterruptedInspection : IPromptFirewall {
        public int Calls { get; private set; }

        public ValueTask<PromptInspection> InspectAsync(PromptInput input, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException();

        public ValueTask<PromptAuthorization> AuthorizeOutputAsync(PromptInput output, PromptOutputKind kind, int revision,
            CancellationToken token = default) {
            Calls++;
            throw new OperationCanceledException(token);
        }
    }
}
