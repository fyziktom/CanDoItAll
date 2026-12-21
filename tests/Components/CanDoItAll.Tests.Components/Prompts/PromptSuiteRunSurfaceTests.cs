using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Prompts.UI.Gallery;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptSuiteRunSurfaceTests {
    [Fact]
    public void Jumping_to_another_case_and_back_keeps_uncommitted_draft_input() {
        using var context = CreateContext();
        var editor = PromptTestSuiteEditor.FromTemplate(PromptTestSuiteExamples.Create());
        var cut = context.Render<PromptTestSuiteSurface>(parameters => parameters
            .Add(surface => surface.Editor, editor)
            .Add(surface => surface.AllowEdit, true));
        cut.Find(Id("suite-input")).Input("Edited first case");
        cut.Find(Id("suite-jump")).Change("23");
        Assert.Equal(23, editor.Position);
        cut.Find(Id("suite-jump")).Change("0");
        Assert.Equal("Edited first case", editor.Current.Input);
        Assert.True(editor.IsDirty);
    }

    [Fact]
    public void Distribution_filters_bulk_actions_and_paging_work_across_the_entire_version() {
        using var context = CreateContext();
        var cut = Render(context);
        cut.Find(Id("suite-run-open")).Click();
        Assert.Contains("Selected 24", cut.Find(Id("run-distribution")).TextContent);
        Assert.Equal(PromptSuiteRun.PageSize, cut.FindAll(Id("run-case")).Count);
        cut.Find(Id("run-page-next")).Click();
        Assert.Contains("#7", cut.Find(Id("run-case")).TextContent);
        cut.Find(Id("run-clear")).Click();
        Assert.True(cut.Find(Id("run-next")).HasAttribute("disabled"));
        cut.Find(Id("run-search")).Input("Stačí dva odstavce");
        cut.Find(Id("run-select")).Click();
        Assert.Contains("2 matches · 2 selected", cut.Find(Id("run-count")).TextContent);
        cut.Find(Id("run-include-1")).Change(false);
        cut.Find(Id("run-next")).Click();
        Assert.Contains("#2", Assert.Single(cut.FindAll(Id("run-case"))).TextContent);
    }

    [Fact]
    public void Result_filters_reveal_exact_graded_rows_and_discard_external_responses_on_exit() {
        using var context = CreateContext();
        var cut = Render(context);
        cut.Find(Id("suite-run-open")).Click();
        cut.Find(Id("run-next")).Click();
        cut.Find(Id("run-responses")).Change("1|no\n2|private value");
        cut.Find(Id("run-grade")).Click();
        var summary = cut.Find(Id("run-summary")).TextContent;
        Assert.Contains("Checked 2 of 24", summary);
        Assert.Contains("Scored 2", summary);
        Assert.Contains("Missing 22", summary);
        cut.Find(Id("run-Incorrect")).Click();
        Assert.Contains("Case 2", cut.Find(Id("run-detail")).TextContent);
        Assert.Equal("private value", cut.Find(Id("run-supplied")).GetAttribute("value"));
        cut.Find(Id("run-Missing")).Click();
        Assert.Contains("Case 3", cut.Find(Id("run-detail")).TextContent);
        cut.Find(Id("run-detail-next")).Click();
        Assert.Contains("Case 4", cut.Find(Id("run-detail")).TextContent);
        cut.Find(Id("run-exit")).Click();
        Assert.Empty(cut.FindAll(Id("run")));
        Assert.DoesNotContain("private value", cut.Markup);
        Assert.False(cut.Instance.Editor.IsRunning);
    }

    [Fact]
    public void Invalid_import_stays_editable_and_regrading_uses_the_revised_scope() {
        using var context = CreateContext();
        var cut = Render(context);
        cut.Find(Id("suite-run-open")).Click();
        cut.Find(Id("run-next")).Click();
        cut.Find(Id("run-responses")).Change("1|yes\n1|no");
        cut.Find(Id("run-grade")).Click();
        Assert.Contains("Row 2", cut.Find(Id("run-error")).TextContent);
        cut.Find(Id("run-responses")).Change("1|no");
        cut.Find(Id("run-grade")).Click();
        cut.Find(Id("run-back")).Click();
        cut.Find(Id("run-back")).Click();
        cut.Find(Id("run-include-1")).Change(false);
        cut.Find(Id("run-next")).Click();
        cut.Find(Id("run-grade")).Click();
        Assert.Contains("outside", cut.Find(Id("run-error")).TextContent);
        Assert.Empty(cut.FindAll(Id("run-summary")));
    }

    private static BunitContext CreateContext() {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        return context;
    }

    private static IRenderedComponent<PromptTestSuiteSurface> Render(BunitContext context) {
        var content = PromptTestSuiteExamples.Create();
        var editor = new PromptTestSuiteEditor(new(new(Guid.NewGuid(), content.Title, 2, 1, false,
            content.Cases.Count, DateTimeOffset.UnixEpoch), content, 1));
        return context.Render<PromptTestSuiteSurface>(parameters => parameters.Add(surface => surface.Editor, editor));
    }

    private static string Id(string name) => $"[data-testid='prompt-{name}']";
}
