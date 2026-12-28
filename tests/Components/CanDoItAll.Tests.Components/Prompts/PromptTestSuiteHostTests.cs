using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Prompts.Components;
using CanDoItAll.Prompts.UI.Gallery;
using CanDoItAll.SharedKernel;
using CanDoItAll.Tests.Support;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Components.Prompts;

public sealed class PromptTestSuiteHostTests {
    [Fact]
    public async Task Reading_the_suite_list_allows_navigation_but_unpublished_edits_are_protected() {
        var pending = new TaskCompletionSource<PromptTestSuitePage>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var context = CreateContext(new Suites { PendingList = pending.Task });
        var cut = Render(context);
        Assert.False(cut.FindComponent<NavigationLock>().Instance.ConfirmExternalNavigation);
        pending.SetResult(new([], 0));
        await cut.WaitForElement(Id("examples")).ClickAsync();
        cut.Find(Id("title")).Input("Unsaved changes");
        Assert.True(cut.FindComponent<NavigationLock>().Instance.ConfirmExternalNavigation);
    }

    [Fact]
    public void Built_in_examples_start_a_private_editable_copy_without_writing_until_save() {
        var suites = new Suites();
        using var context = CreateContext(suites);
        var cut = Render(context);
        Assert.Contains(PromptTestSuiteExamples.Question, cut.Find("[data-testid='prompt-test-suites']").TextContent);
        cut.Find(Id("examples")).Click();
        var editor = cut.FindComponent<PromptTestSuiteSurface>().Instance.Editor;
        var template = PromptTestSuiteExamples.Create();
        Assert.Equal(template.Title, editor.Title);
        Assert.Equal(template.Cases.Select(item => item.CaseId), editor.Cases.Select(item => item.CaseId));
        Assert.NotEmpty(editor.Current.Answers);
        Assert.Empty(suites.Saves);
        cut.Find(Id("title")).Input("Own safety cases");
        cut.Find(Id("save")).Click();
        var request = Assert.Single(suites.Saves);
        Assert.Equal(0, request.ExpectedRevision);
        Assert.Equal("Own safety cases", request.Content.Title);
        Assert.Empty(suites.Publications);
    }

    [Fact]
    public void Results_only_offer_published_versions_and_never_open_the_editor() {
        var suites = new Suites();
        using var context = CreateContext(suites);
        var cut = Render(context);
        cut.Find(Id("examples")).Click();
        cut.Find(Id("save")).Click();

        var drafts = context.Render<PromptTestSuiteHost>(parameters => parameters.Add(host => host.Results, true));
        Assert.Contains("Publish this suite", drafts.Find(Id("row")).TextContent);
        Assert.Empty(drafts.FindAll("[data-testid='prompt-results-open']"));
        cut.Find(Id("publish")).Click();

        var published = context.Render<PromptTestSuiteHost>(parameters => parameters.Add(host => host.Results, true));
        Assert.Contains("Published v1", published.Find("[data-testid='prompt-results-version']").TextContent);
        Assert.NotNull(published.Find("[data-testid='prompt-results-open']"));
        Assert.Empty(published.FindAll(Id("open")));
        Assert.Empty(published.FindAll(Id("new")));
        Assert.Single(suites.Saves);
        Assert.Single(suites.Publications);
    }

    [Fact]
    public void Grades_multiple_alternatives_and_publishes_only_the_saved_draft() {
        var suites = new Suites();
        using var context = CreateContext(suites);
        var cut = Render(context);
        cut.Find(Id("new")).Click();
        cut.Find(Id("title")).Input("Triage");
        cut.Find(Id("input")).Input("Which queue?");
        cut.Find(Id("add-answer")).Click();
        cut.Find(Id("answer")).Input("support");
        cut.Find(Id("add-answer")).Click();
        cut.FindAll(Id("answer"))[1].Input("general");
        cut.FindAll(Id("answer-grade"))[1].Change(nameof(PromptAnswerGrade.Partial));
        cut.Find(Id("match")).Change(nameof(PromptAnswerMatch.TrimmedIgnoreCase));
        cut.Find(Id("sample")).Input(" GENERAL ");
        cut.Find(Id("grade")).Click();
        Assert.Contains("Partial", cut.Find(Id("result")).TextContent);
        Assert.True(cut.Find(Id("publish")).HasAttribute("disabled"));
        cut.Find(Id("add-case")).Click();
        cut.Find(Id("input")).Input("Second question");
        cut.Find(Id("save")).Click();

        var request = Assert.Single(suites.Saves);
        Assert.Equal(0, request.ExpectedRevision);
        Assert.Equal("Triage", request.Content.Title);
        Assert.Equal(["Which queue?", "Second question"], request.Content.Cases.Select(item => item.Input));
        Assert.Equal(["support", "general"], request.Content.Cases[0].Answers.Select(answer => answer.Text));
        Assert.Empty(request.Content.Cases[1].Answers);
        Assert.DoesNotContain("GENERAL", cut.Markup);
        cut.Find(Id("publish")).Click();
        Assert.Equal(new PublishPromptTestSuite(request.SuiteId, 1), Assert.Single(suites.Publications));
        Assert.True(cut.Find(Id("input")).HasAttribute("readonly"));
        Assert.Empty(cut.FindAll(Id("save")));

        cut.Find(Id("sample")).Input("support");
        cut.Find(Id("grade")).Click();
        Assert.Contains("Checked 1 of 2", cut.Find(Id("report")).TextContent);
        cut.Find(Id("next")).Click();
        cut.Find(Id("sample")).Input("free text");
        cut.Find(Id("grade")).Click();
        Assert.Contains("Checked 2 of 2", cut.Find(Id("report")).TextContent);
        Assert.Contains("Scored 1", cut.Find(Id("report")).TextContent);
        cut.Find(Id("sample")).Input("new response");
        Assert.Contains("Checked 1 of 2", cut.Find(Id("report")).TextContent);
        cut.Find(Id("version")).Change("0");
        Assert.Empty(cut.FindAll(Id("report")));
        Assert.False(cut.Find(Id("input")).HasAttribute("readonly"));
        cut.Find(Id("version")).Change("1");
        cut.Find(Id("copy")).Click();
        Assert.Equal("Triage", cut.FindComponent<PromptTestSuiteSurface>().Instance.Editor.Title);
        cut.Find(Id("title")).Input("My copy");
        cut.FindAll(Id("answer"))[0].Input("billing");
        cut.Find(Id("save")).Click();
        var copy = suites.Saves[1];
        Assert.NotEqual(request.SuiteId, copy.SuiteId);
        Assert.Equal(0, copy.ExpectedRevision);
        Assert.Equal(request.Content.Cases[0].CaseId, copy.Content.Cases[0].CaseId);
        Assert.Equal("support", request.Content.Cases[0].Answers[0].Text);
        Assert.Equal("billing", copy.Content.Cases[0].Answers[0].Text);
        Assert.Equal("My copy", copy.Content.Title);
    }

    [Fact]
    public void Picker_rejects_drafts_and_links_the_exact_full_prompt_version() {
        var suites = new Suites();
        var item = ScriptedPromptGalleryService.Item() with { CurrentVersionNumber = 3 };
        var version = ScriptedPromptGalleryService.Snapshot(item.Id, 3);
        var gallery = new ScriptedPromptGalleryService {
            Search = (query, _) => Task.FromResult(ScriptedPromptGalleryService.Page(query, [ScriptedPromptGalleryService.Item(), item])),
            GetVersionSnapshotByNumber = (id, number) => {
                Assert.Equal((item.Id, 3), (id, number));
                return Task.FromResult(Result<PromptVersionSnapshot>.Success(version));
            }
        };
        using var context = CreateContext(suites, gallery);
        var cut = Render(context);
        cut.Find(Id("new")).Click();
        cut.Find(Id("title")).Input("Linked");
        cut.Find(Id("pick")).Click();
        cut.WaitForElement("[data-testid='prompt-gallery-select']").Click();
        Assert.Contains("published version", cut.Find(Id("error")).TextContent);
        cut.FindAll("[data-testid='prompt-gallery-select']")[1].Click();
        Assert.True(cut.WaitForElement(Id("input")).HasAttribute("readonly"));
        cut.Find(Id("save")).Click();
        var linked = Assert.Single(Assert.Single(suites.Saves).Content.Cases);
        Assert.Equal(version.PromptVersionId, linked.PromptVersionId);
        Assert.Equal(version.Content, linked.Input);
        cut.Find(Id("unlink")).Click();
        cut.Find(Id("input")).Input("My own input");
        cut.Find(Id("save")).Click();
        Assert.Null(Assert.Single(suites.Saves[1].Content.Cases).PromptVersionId);
    }

    [Fact]
    public void Conflict_retains_typed_changes_and_requires_explicit_discard_or_a_copy() {
        var suites = new Suites { Rejection = new PromptTestSuiteException(PromptTestSuiteFailure.Conflict, "Stale draft") };
        using var context = CreateContext(suites);
        var cut = Render(context);
        cut.Find(Id("new")).Click();
        cut.Find(Id("title")).Input("My draft");
        cut.Find(Id("input")).Input("Keep my text");
        cut.Find(Id("save")).Click();
        Assert.Contains("saved suite changed", cut.Find(Id("error")).TextContent);
        Assert.True(cut.Find(Id("save")).HasAttribute("disabled"));
        cut.Find(Id("back")).Click();
        cut.Find(Id("keep")).Click();
        Assert.Equal("My draft", cut.Find(Id("title")).GetAttribute("value"));
        Assert.Equal("Keep my text", cut.FindComponent<PromptTestSuiteSurface>().Instance.Editor.Current.Input);
        cut.Find(Id("back")).Click();
        cut.Find(Id("discard")).Click();
        Assert.NotNull(cut.Find(Id("new")));
        Assert.Single(suites.Saves);
    }

    [Fact]
    public void Unknown_write_result_does_not_leak_details_or_allow_blind_retry() {
        var suites = new Suites { Rejection = new IOException("private-storage-detail") };
        using var context = CreateContext(suites);
        var cut = Render(context);
        cut.Find(Id("new")).Click();
        cut.Find(Id("title")).Input("Suite");
        cut.Find(Id("input")).Input("Question");
        cut.Find(Id("save")).Click();
        Assert.Contains("unknown", cut.Find(Id("error")).TextContent);
        Assert.DoesNotContain("private-storage-detail", cut.Markup);
        Assert.True(cut.Find(Id("save")).HasAttribute("disabled"));
        Assert.Single(suites.Saves);
    }

    [Fact]
    public void Losing_access_hides_private_data_and_prevents_a_write() {
        var access = new PromptGalleryUiTestAccess();
        var suites = new Suites();
        using var context = CreateContext(suites, access: access);
        var cut = Render(context);
        cut.Find(Id("new")).Click();
        cut.Find(Id("title")).Input("Confidential question");
        access.Principal = "new-identity";
        cut.Find(Id("save")).Click();
        cut.WaitForAssertion(() => Assert.Contains("access changed", cut.Markup));
        Assert.DoesNotContain("Confidential question", cut.Markup);
        Assert.Empty(suites.Saves);
    }

    private static string Id(string name) => $"[data-testid='prompt-suite-{name}']";

    private static IRenderedComponent<PromptTestSuiteHost> Render(BunitContext context) =>
        context.Render<PromptTestSuiteHost>(parameters => parameters.Add(host => host.AllowEdit, true));

    private static BunitContext CreateContext(Suites suites, ScriptedPromptGalleryService? gallery = null, PromptGalleryUiTestAccess? access = null) {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton<IPromptGalleryService>(gallery ?? new ScriptedPromptGalleryService());
        context.Services.AddSingleton<IPromptTestSuiteService>(suites);
        PromptGalleryUiTestAccess.Register(context.Services, access: access);
        return context;
    }

    internal sealed class Suites : IPromptTestSuiteService {
        private PromptTestSuiteSnapshot? snapshot;
        public Task<PromptTestSuitePage>? PendingList { get; init; }
        public List<SavePromptTestSuite> Saves { get; } = [];
        public List<PublishPromptTestSuite> Publications { get; } = [];
        public Exception? Rejection { get; init; }

        public Task<PromptTestSuitePage> ListAsync(int offset, int limit, CancellationToken cancellationToken) =>
            PendingList ?? Task.FromResult(new PromptTestSuitePage(snapshot is null ? [] : [snapshot.Summary], snapshot is null ? 0 : 1));

        public Task<PromptTestSuiteSnapshot> GetAsync(Guid suiteId, int? version, CancellationToken cancellationToken) =>
            Task.FromResult(snapshot! with { Version = version });

        public Task<PromptTestSuiteSnapshot> SaveAsync(SavePromptTestSuite request, CancellationToken cancellationToken) {
            Saves.Add(request);
            if (Rejection is not null) {
                return Task.FromException<PromptTestSuiteSnapshot>(Rejection);
            }
            snapshot = new(new(request.SuiteId, request.Content.Title, request.ExpectedRevision + 1, 0, true,
                request.Content.Cases.Count, DateTimeOffset.UnixEpoch), request.Content, null);
            return Task.FromResult(snapshot);
        }

        public Task<PromptTestSuiteSnapshot> PublishAsync(PublishPromptTestSuite request, CancellationToken cancellationToken) {
            Publications.Add(request);
            snapshot = snapshot! with {
                Summary = snapshot.Summary with { Revision = request.ExpectedRevision + 1, LatestVersion = 1, HasUnpublishedChanges = false },
                Version = 1
            };
            return Task.FromResult(snapshot);
        }
    }
}
