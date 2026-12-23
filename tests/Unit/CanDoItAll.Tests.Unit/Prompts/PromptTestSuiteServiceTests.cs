using CanDoItAll.Modules.Prompts;
using CanDoItAll.Tests.Support;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptTestSuiteServiceTests {
    [Fact]
    public async Task Rejects_stale_digests_unsafe_file_types_and_cross_partition_duplicates_before_writing() {
        var draft = Create();
        var item = draft.Content.Cases.Single() with { Family = "Family" };
        var second = item with { CaseId = Guid.NewGuid(), Partition = PromptCasePartition.Training };
        PromptTestCase[] invalid = [
            second with { Family = null },
            second with { Family = null, Input = "ＩＮＰＵＴ!" },
            second with { Input = "Variant", Family = "ＦＡＭＩＬＹ" },
            second with { Input = "Variant", Family = " family " },
            second with { Family = null, Input = "B", Weight = 0 },
            second with { Family = null, Input = "B", Attachment = new("image/png", "text"u8.ToArray()) },
            second with { Family = null, Input = "B", Attachment = new("image/jpeg", [0xff, 0xd8, 0xff, 0xd9]) },
            second with { Family = null, Input = "B", Attachment = new("text/plain", [0xff]) },
            second with { Family = null, Input = "B", Attachment = new("text/plain", "file"u8.ToArray(), "stale") },
            second with { Family = null, Input = "B", Attachment = new("application/octet-stream", [1]) }
        ];
        foreach (var bad in invalid) {
            await Assert.ThrowsAsync<PromptTestSuiteException>(() => Service().SaveAsync(draft with { Content = new("Suite", [item, bad]) }));
        }
        Assert.Empty((await Service().ListAsync(0, 1)).Items);
        var bytes = "context"u8.ToArray();
        var file = second with { Family = null, Attachment = new("text/plain", bytes) };
        var saved = await Service().SaveAsync(draft with { Content = new("Suite", [item, file]) });
        bytes[0] = 0;
        var publication = await Service().PublishAsync(new(draft.SuiteId, saved.Summary.Revision));
        Assert.Equal("context"u8.ToArray(), publication.Content.Cases.Last().Attachment!.Data);
    }

    private static SavePromptTestSuite Create() => new(Guid.NewGuid(), 0,
        new("Private", [new(Guid.NewGuid(), "  Input  ", [new("One", PromptAnswerGrade.Correct)])]));

    private readonly PromptGalleryTestSupport.TestDbContextFactory factory = PromptGalleryTestSupport.CreateFactory(nameof(PromptTestSuiteServiceTests));

    private PromptTestSuiteService Service(Func<string>? owner = null) =>
        new(factory, new Access(owner ?? (() => "owner")), PromptGalleryObservationTestSupport.Create(), new PromptGalleryTestSupport.FixedClock());

    [Fact]
    public async Task Changing_the_owner_while_saving_cannot_create_a_suite_in_either_partition() {
        var actor = "initial";
        var service = Service(() => {
            var current = actor;
            actor = "changed";
            return current;
        });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SaveAsync(Create()));
        Assert.Empty((await Service(() => "initial").ListAsync(0, 1)).Items);
        Assert.Empty((await Service(() => "changed").ListAsync(0, 1)).Items);
    }

    [Fact]
    public async Task New_suites_preserve_input_and_each_owner_has_an_independent_identity_space() {
        var original = Create();
        var service = Service();
        var saved = await service.SaveAsync(original);
        var second = Service(() => "other");
        await second.SaveAsync(original with { Content = original.Content with { Title = "Other title" } });
        Assert.Equal("Other title", (await second.GetAsync(original.SuiteId)).Content.Title);
        var read = await service.GetAsync(original.SuiteId);
        Assert.Equal(original.Content.Title, read.Content.Title);
        Assert.Equal("  Input  ", Assert.Single(read.Content.Cases).Input);
        Assert.Equal(saved.Summary.Revision, read.Summary.Revision);
        var duplicate = await Assert.ThrowsAsync<PromptTestSuiteException>(() => service.SaveAsync(original));
        Assert.Equal(PromptTestSuiteFailure.Conflict, duplicate.Failure);
    }

    [Fact]
    public async Task Invalid_or_oversized_submissions_do_not_leave_partial_rows() {
        var service = Service();
        var draft = Create();
        var item = Assert.Single(draft.Content.Cases);
        var inputs = Enumerable.Range(0, 32).Select(_ =>
            item with { CaseId = Guid.NewGuid(), Input = new string('x', PromptTestSuiteLimits.MaximumInputLength) }).ToArray();
        PromptTestSuiteContent[] invalid = [
            new(" ", [item]),
            new("Empty", []),
            new("Duplicate", [item, item]),
            new("No identity", [item with { CaseId = Guid.Empty }]),
            new("Empty reference", [item with { PromptVersionId = Guid.Empty }]),
            new("No input", [item with { Input = " " }]),
            new("Oversize", inputs),
            new("Missing", [null!]),
            new("No key array", [item with { Answers = null! }]),
            new("Unknown matching mode", [item with { Match = (PromptAnswerMatch)99 }])
        ];
        foreach (var content in invalid) {
            var failure = await Assert.ThrowsAsync<PromptTestSuiteException>(() => service.SaveAsync(draft with { Content = content }));
            Assert.Equal(PromptTestSuiteFailure.Invalid, failure.Failure);
        }
        Assert.Empty((await service.ListAsync(0, 1)).Items);
    }

    [Fact]
    public async Task Archiving_a_source_after_save_prevents_new_publication_and_leaves_the_draft_readable() {
        var service = Service();
        var draft = Create();
        var item = Assert.Single(draft.Content.Cases);
        var artifact = new PromptArtifact { Title = "Source", CurrentVersionNumber = 1 };
        var source = new PromptVersion { PromptArtifactId = artifact.Id, VersionNumber = 1, Content = item.Input };
        await using var db = factory.CreateDbContext();
        db.AddRange(artifact, source);
        await db.SaveChangesAsync();
        var saved = await service.SaveAsync(draft with {
            Content = new("Linked", [item with { PromptVersionId = source.Id }])
        });
        artifact.IsArchived = true;
        await db.SaveChangesAsync();
        var failure = await Assert.ThrowsAsync<PromptTestSuiteException>(() =>
            service.PublishAsync(new(draft.SuiteId, saved.Summary.Revision)));
        Assert.Equal(PromptTestSuiteFailure.Invalid, failure.Failure);
        var current = await service.GetAsync(draft.SuiteId);
        Assert.Equal(0, current.Summary.LatestVersion);
        Assert.Equal(source.Id, Assert.Single(current.Content.Cases).PromptVersionId);
    }

    [Fact]
    public async Task Publishing_requires_a_saved_change_and_versions_keep_ordered_immutable_keys() {
        var service = Service();
        var draft = Create();
        var original = Assert.Single(draft.Content.Cases);
        var saved = await service.SaveAsync(draft);
        var first = await service.PublishAsync(new(draft.SuiteId, saved.Summary.Revision));
        var duplicate = await Assert.ThrowsAsync<PromptTestSuiteException>(() =>
            service.PublishAsync(new(draft.SuiteId, first.Summary.Revision)));
        Assert.Equal(PromptTestSuiteFailure.Conflict, duplicate.Failure);
        var edit = await service.SaveAsync(new(draft.SuiteId, first.Summary.Revision,
            new("Updated", [new(Guid.NewGuid(), "First", []), original with { Answers = [] }])));
        var second = await service.PublishAsync(new(draft.SuiteId, edit.Summary.Revision));
        Assert.Equal(2, second.Version);
        var issued = await service.GetAsync(draft.SuiteId, 1);
        Assert.Equal(draft.Content.Title, issued.Content.Title);
        var published = Assert.Single(issued.Content.Cases);
        Assert.Equal(original.CaseId, published.CaseId);
        Assert.Equal(original.Answers, published.Answers);
        Assert.Equal(original.CaseId, second.Content.Cases[1].CaseId);
        Assert.Empty(second.Content.Cases[1].Answers);
    }

    private sealed class Access(Func<string> owner) : IPromptTestSuiteAccess {
        public ValueTask<PromptTestSuiteOwner> RequireAsync(bool write, CancellationToken cancellationToken)
            => ValueTask.FromResult(new PromptTestSuiteOwner(owner()));
    }
}
