using Bunit;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Collaboration;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Collaboration;

public sealed partial class PrivateConversationAgentTests {
    [Theory]
    [InlineData(AgentPromptFile.Pdf)]
    [InlineData(AgentPromptFile.Word)]
    [InlineData(AgentPromptFile.Presentation)]
    public void Ollama_requires_documents_to_be_extracted_before_the_model_request(string documentType) {
        var local = new ProviderProfile(Guid.NewGuid(), "Local", ProviderKind.Ollama, "", "", "",
            ProviderTransportKind.ChatCompletions, true, false, false, false, false, "{}", "", "", null, []);
        var original = new LlmAttachment("source", documentType, "document"u8.ToArray());
        Assert.Contains("text extract", ConversationProjectFiles.UnsupportedDocuments(local, [original]));
        var extract = new LlmAttachment("ledger.txt", AgentPromptFile.Text, "Shipment 78"u8.ToArray());
        Assert.Null(ConversationProjectFiles.UnsupportedDocuments(local, [extract]));
    }

    private sealed class CleanFiles : ISharedTransferScanner {
        public Task<TransferScanVerdict> ScanAsync(ReadOnlyMemory<byte> archive, CancellationToken token) =>
            Task.FromResult(TransferScanVerdict.Clean);
    }

    [Fact]
    public async Task Agent_toolbar_preserves_checked_versions_across_paging_and_sends_only_reviewed_content_to_each_agent() {
        var key = runtime.Detail.Summary.MembershipKey;
        var files = new ConversationProjectFiles(null!, null!, runtime, runtime, seed, null!, new CleanFiles());
        Services.AddSingleton(new ConversationAgentActions(runtime, runtime, actions.Ledger, files));
        var chosen = "Packing station 284"u8.ToArray();
        await seed.SendFileAsync(key, Guid.NewGuid(), new("handover.txt", "Packing station 731"u8.ToArray()), default);
        await seed.SendFileAsync(key, Guid.NewGuid(), new("handover.txt", chosen), default);
        var full = Assert.IsType<ConversationDetail>(await seed.OpenAsync(key.ConversationId));
        runtime.Detail = full with { Messages = full.Messages.Skip(1).ToArray(), HasOlder = true };
        var cut = Tools();
        await ClickAsync(cut, "Agents");
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent]").Change(runtime.Second.Id.ToString()));
        await ClickAsync(cut, "Add to request");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-purpose]").Change(nameof(ConversationPurpose.Summary)));
        Assert.True(cut.Find("[data-testid=private-agent-confirm]").HasAttribute("disabled"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-history]").Change("2"));
        Assert.Empty(cut.FindAll("[data-testid=private-agent-source]"));
        Assert.True(cut.Find("[data-testid=private-agent-confirm]").HasAttribute("disabled"));
        var choices = cut.FindAll("[data-testid=private-agent-file]");
        Assert.Equal(2, choices.Count);
        Assert.Contains("#4", choices[1].GetAttribute("aria-label"));
        await cut.InvokeAsync(() => choices[1].Change(true));
        Assert.Contains("Packing station 284", cut.Markup);
        Assert.DoesNotContain("Packing station 731", cut.Markup);
        Assert.Empty(runtime.Calls);

        runtime.Detail = full;
        var context = cut.Instance.Context with { Detail = full };
        cut.Render(parameters => parameters.Add(item => item.Context, context));
        Assert.True(cut.Find("[data-testid=private-agent-confirm]").HasAttribute("disabled"));
        await ClickAsync(cut, "Refresh sources");
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-history]").Change("1"));
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-through]").Change(full.Messages[1].MessageId.ToString()));
        Assert.Equal("Approved text", cut.Find("[data-testid=private-agent-source]").TextContent);
        await cut.InvokeAsync(() => cut.Find("[data-testid=private-agent-history]").Change("0"));
        Assert.Single(cut.FindAll("[data-testid=private-agent-extract]"));
        Assert.False(cut.Find("[data-testid=private-agent-confirm]").HasAttribute("disabled"));
        Assert.Empty(runtime.Calls);

        runtime.RejectSecond = true;
        await ClickAsync(cut, "Send request to selected agents");
        Assert.Equal(2, runtime.Calls.Count);
        Assert.All(runtime.Files, sent => Assert.Equal(chosen, Assert.Single(sent).Bytes.ToArray()));
        Assert.All(runtime.Calls, call => Assert.DoesNotContain("Approved text", call.Prompt));
        Assert.Contains("Review unavailable.", cut.Markup);
        Assert.Empty(draft);
        Assert.Equal(0, runtime.Posts);
    }
}
