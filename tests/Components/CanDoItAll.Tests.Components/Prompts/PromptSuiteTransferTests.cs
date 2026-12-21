using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using CanDoItAll.Prompts.UI.Gallery;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptSuiteTransferTests {
    [Fact]
    public void Valid_file_requires_review_and_confirmation_then_starts_an_unsaved_copy() {
        var suites = new Suites();
        using var context = Context(suites);
        PromptTestSuiteEditor? editor = null;
        var cut = context.Render<PromptSuiteTransfer>(parameters =>
            parameters.Add(item => item.Imported, (PromptTestSuiteContent content) => {
                editor = PromptTestSuiteEditor.FromTemplate(content);
            }));
        cut.Find(Id("import")).Click();
        var file = PromptSuitePackage.Export(suites.Source, PromptSuiteExport.WithAnswerKeys);
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "cases.json", contentType: "application/json"));
        cut.WaitForAssertion(() => Assert.Contains("Private copy", cut.Find(Id("import-review")).TextContent));
        Assert.Contains("Check each key", cut.Markup);
        Assert.DoesNotContain("Hidden answer", cut.Markup);
        Assert.Null(editor);
        cut.Find(Id("import-confirm")).Click();
        Assert.NotNull(editor);
        Assert.True(editor.IsDirty);
        Assert.Null(editor.Version);
        Assert.NotEqual(suites.Source.Summary.SuiteId, editor.SuiteId);
        Assert.Equal(0, editor.Capture().ExpectedRevision);
        Assert.Equal("Hidden answer", Assert.Single(editor.Current.Answers).Text);
        Assert.Empty(suites.Reads);
    }

    [Fact]
    public void Malformed_file_never_enables_confirmation_or_renders_its_contents() {
        var suites = new Suites();
        using var context = Context(suites);
        var confirmed = false;
        var cut = context.Render<PromptSuiteTransfer>(parameters => parameters.Add(item => item.Imported,
            (PromptTestSuiteContent _) => {
                confirmed = true;
            }));
        cut.Find(Id("import")).Click();
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText("private-invalid-text", "untrusted.json"));
        cut.WaitForAssertion(() => Assert.NotNull(cut.Find(Id("transfer-error"))));
        Assert.DoesNotContain("private-invalid-text", cut.Markup);
        Assert.Empty(cut.FindAll(Id("import-confirm")));
        Assert.False(confirmed);
    }

    [Fact]
    public void Export_reloads_the_chosen_publication_only_after_an_explicit_choice() {
        var suites = new Suites();
        using var context = Context(suites);
        var module = context.JSInterop.SetupModule("./_content/CanDoItAll.AppComponents/js/file-tools-host-actions.js");
        module.Mode = JSRuntimeMode.Loose;
        var cut = context.Render<PromptSuiteTransfer>(parameters => parameters
            .Add(item => item.SuiteId, suites.Source.Summary.SuiteId)
            .Add(item => item.Version, 3));
        cut.Find(Id("export")).Click();
        Assert.Empty(suites.Reads);
        Assert.Contains("plain text", cut.Markup);
        cut.Find(Id("export-inputs")).Click();
        Assert.Equal((suites.Source.Summary.SuiteId, (int?)3), Assert.Single(suites.Reads));
        Assert.Equal("prompt-suite-v3-inputs.json", Assert.Single(module.Invocations["downloadFileFromStream"]).Arguments[0]);
        Assert.Empty(cut.FindAll(Id("transfer")));
    }

    private static string Id(string name) => $"[data-testid='prompt-suite-{name}']";

    private static BunitContext Context(Suites suites) {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.JSInterop.SetupModule("./_content/CanDoItAll.Components.BaseLib/js/fileUpload.js").Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<IPromptTestSuiteService>(suites);
        return context;
    }

    private sealed class Suites : IPromptTestSuiteService {
        public PromptTestSuiteSnapshot Source { get; } = new(
            new(Guid.NewGuid(), "Newer draft", 8, 4, true, 1, DateTimeOffset.UnixEpoch),
            new("Private copy", [new(Guid.NewGuid(), "Question", [new("Hidden answer", PromptAnswerGrade.Correct)])]), 3);

        public List<(Guid, int?)> Reads { get; } = [];

        public Task<PromptTestSuiteSnapshot> GetAsync(Guid suiteId, int? version, CancellationToken cancellationToken) {
            Reads.Add((suiteId, version));
            return Task.FromResult(Source);
        }

        public Task<PromptTestSuitePage> ListAsync(int offset, int limit, CancellationToken cancellationToken)
            => throw new InvalidOperationException();

        public Task<PromptTestSuiteSnapshot> SaveAsync(SavePromptTestSuite request, CancellationToken cancellationToken)
            => throw new InvalidOperationException();

        public Task<PromptTestSuiteSnapshot> PublishAsync(PublishPromptTestSuite request, CancellationToken cancellationToken)
            => throw new InvalidOperationException();
    }
}
