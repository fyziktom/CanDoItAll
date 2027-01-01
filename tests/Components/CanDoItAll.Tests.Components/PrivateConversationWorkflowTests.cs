using System.Text.Json;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Components.Collaboration;

[Trait("Category", "HostPlatform")]
public sealed class PrivateConversationWorkflowTests {
    private static ConversationReviewRange Range(params ConversationFileChoice[] files) {
        var source = new ConversationReviewSource(Guid.NewGuid(), Guid.NewGuid(),
            [Guid.NewGuid(), .. files.Select(file => file.MessageId)], "Raw message body outside the preview");
        return new(source, [source]) { Transcript = "#70 Alice · Verify the totals.", Files = files };
    }

    private static ConversationEvidence Extract(ConversationFileChoice file, string text) =>
        new(new(file.MessageId, file.Name, "private-version", null), text, "private-image"u8.ToArray());

    [Fact]
    public void Preview_orders_checked_versions_by_message_and_omits_unchecked_uploads_and_private_metadata() {
        var first = new ConversationFileChoice(Guid.NewGuid(), 71, "Boris", "audit.xlsx");
        var hidden = new ConversationFileChoice(Guid.NewGuid(), 72, "Private sender", "restricted.pdf");
        var last = new ConversationFileChoice(Guid.NewGuid(), 73, "Alice", first.Name);
        var range = Range(first, hidden, last);
        var before = Extract(first, "Amount 281");
        var after = Extract(last, "Amount 731");

        var preview = ConversationWorkflowPlan.Preview(range, [after, before]);

        Assert.Contains(range.Transcript, preview);
        Assert.Contains($"#71 Boris · audit.xlsx{Environment.NewLine}Amount 281", preview);
        Assert.Contains($"#73 Alice · audit.xlsx{Environment.NewLine}Amount 731", preview);
        Assert.True(preview.IndexOf("Amount 281", StringComparison.Ordinal) < preview.IndexOf("Amount 731", StringComparison.Ordinal));
        Assert.DoesNotContain(hidden.Name, preview);
        Assert.DoesNotContain(hidden.Author, preview);
        Assert.DoesNotContain(range.Whole.Text, preview);
        Assert.DoesNotContain(before.Asset.Revision, preview);
        Assert.DoesNotContain(Convert.ToBase64String(before.Thumbnail!), preview);
        Assert.DoesNotContain(first.MessageId.ToString("D"), preview);

        var uncheckedFirst = ConversationWorkflowPlan.Preview(range, [after]);
        Assert.DoesNotContain("Amount 281", uncheckedFirst);
        Assert.Contains("Amount 731", uncheckedFirst);
        Assert.DoesNotContain(first.Name, ConversationWorkflowPlan.Preview(range, []));
    }

    [Fact]
    public void Preview_rejects_files_outside_the_selection_and_non_text_or_ambiguous_evidence() {
        var upload = new ConversationFileChoice(Guid.NewGuid(), 71, "Boris", "audit.xlsx");
        var range = Range(upload);
        var file = Extract(upload, "Amount 281");
        var link = new ConversationReference(ConversationTargetKind.File, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        ConversationEvidence[] invalid = [
            file with { Asset = file.Asset with { MessageId = Guid.NewGuid() } },
            file with { Asset = file.Asset with { Name = "another.xlsx" } },
            file with { Asset = file.Asset with { Revision = "" } },
            file with { Asset = file.Asset with { Reference = link } },
            file with { Text = null },
            file with { Text = "  " },
            file with { Text = "an embedded\0character" }
        ];
        foreach (var item in invalid) {
            Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Preview(range, [item]));
        }
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Preview(range, [file, file]));
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Preview(range with { Files = [] }, [file]));
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Preview(range with { Files = [upload, upload] }, [file]));
        var differentSource = range with { Whole = range.Whole with { Messages = [Guid.NewGuid()] } };
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Preview(differentSource, [file]));
    }

    [Fact]
    public void Preview_accepts_five_checked_uploads_and_preserves_the_full_over_limit_length_for_the_counter() {
        var uploads = Enumerable.Range(1, ConversationRound.MaximumFiles + 1)
            .Select(index => new ConversationFileChoice(Guid.NewGuid(), 70 + index, "Alice", $"ledger-{index}.txt")).ToArray();
        var evidence = uploads.Select(file => Extract(file, $"Cell {file.Sequence}")).ToArray();
        var range = Range(uploads);
        var preview = ConversationWorkflowPlan.Preview(range, evidence[..^1]);
        Assert.Contains(uploads[^2].Name, preview);
        Assert.DoesNotContain(uploads[^1].Name, preview);
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Preview(range, evidence));

        var padding = new string('x', ConversationWorkflowPlan.InputLimit - preview.Length);
        var exact = range with { Transcript = range.Transcript + padding };
        Assert.Equal(8000, ConversationWorkflowPlan.Preview(exact, evidence[..^1]).Length);
        var tooLong = exact with { Transcript = exact.Transcript + "!" };
        Assert.Equal(8001, ConversationWorkflowPlan.Preview(tooLong, evidence[..^1]).Length);
    }

    [Fact]
    public void Json_review_retains_the_summary_and_distinct_editable_follow_ups_without_inventing_missing_details() {
        var plan = ConversationWorkflowPlan.Parse("""
            ```json
            {"summary":"  Schváleno po kontrole.  ","tasks":[
              {"title":"Opravit součet","description":"audit.xlsx uvádí 731","acceptanceCriteria":"Výsledek je 731",
               "assignee":"Boris","startUtc":"2030-02-12T09:00Z","hours":1.25},
              {"title":"Ověřit opravu","description":null,"acceptanceCriteria":null,"assignee":null,"startUtc":null,"hours":null}
            ]}
            ```
            """);

        Assert.Equal("Schváleno po kontrole.", plan.Summary);
        Assert.Collection(plan.Tasks, fix => {
            Assert.Equal("Opravit součet", fix.Title);
            Assert.Equal("audit.xlsx uvádí 731\n\nVýsledek je 731", fix.Notes());
            Assert.Equal("Boris", fix.Assignee);
            Assert.Equal(1.25m, fix.Hours);
            Assert.Equal(new DateTime(2030, 2, 12, 9, 0, 0, DateTimeKind.Utc), fix.Start());
        }, verify => {
            Assert.Equal("Ověřit opravu", verify.Title);
            Assert.Null(verify.Assignee);
            Assert.Null(verify.Start());
            Assert.Null(verify.Hours);
        });
        var noAction = ConversationWorkflowPlan.Parse("""{"summary":"No decision yet","tasks":[]}""");
        Assert.Empty(noAction.Tasks);
    }

    [Fact]
    public void Review_rejects_excess_tasks_or_summary_text_without_silently_truncating_either() {
        static string Response(int size, int count) => JsonSerializer.Serialize(new {
            summary = new string('x', size),
            tasks = Enumerable.Range(1, count).Select(index => new { title = $"Action {index}" })
        });

        var plan = ConversationWorkflowPlan.Parse(Response(ConversationLimits.Body, ConversationWorkflowPlan.TaskLimit));
        Assert.Equal(ConversationLimits.Body, plan.Summary.Length);
        Assert.Equal("Action 8", plan.Tasks[^1].Title);
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Parse(Response(ConversationLimits.Body + 1, 0)));
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Parse(Response(1, ConversationWorkflowPlan.TaskLimit + 1)));
    }

    [Theory]
    [InlineData("not JSON")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"tasks":[]}""")]
    [InlineData("""{"summary":"Incomplete"}""")]
    [InlineData("""{"summary":" ","tasks":[]}""")]
    [InlineData("""{"summary":42,"tasks":[]}""")]
    [InlineData("""{"summary":"A\u0000B","tasks":[]}""")]
    [InlineData("""{"summary":"A\uD800B","tasks":[]}""")]
    [InlineData("""{"summary":"Ok","tasks":{}}""")]
    [InlineData("""{"summary":"Ok","tasks":[],"publish":true}""")]
    [InlineData("""{"summary":"One","summary":"Two","tasks":[]}""")]
    [InlineData("""{"summary":"Ok","tasks":[{"title":"First"}],"tasks":[]}""")]
    public void Malformed_or_ambiguous_response_is_rejected(string text) {
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Parse(text));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"title":"  "}""")]
    [InlineData("""{"title":"Two\nlines"}""")]
    [InlineData("""{"title":"One","title":"Two"}""")]
    [InlineData("""{"title":"One","Title":"Two"}""")]
    [InlineData("""{"title":"Fix","projectId":"another-project"}""")]
    [InlineData("""{"title":"Fix","assignee":"A\u0000B"}""")]
    [InlineData("""{"title":"Fix","startUtc":"2030-02-30T09:00Z"}""")]
    [InlineData("""{"title":"Fix","hours":0}""")]
    [InlineData("""{"title":"Fix","hours":0.3}""")]
    [InlineData("""{"title":"Fix","hours":8760.25}""")]
    [InlineData("""{"title":"Fix","hours":"1.25"}""")]
    public void One_invalid_action_rejects_the_entire_plan(string action) {
        var response = $$"""{"summary":"Ok","tasks":[{"title":"Check"},{{action}}]}""";
        Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Parse(response));
    }

    [Theory]
    [InlineData("Oprava", " OPRAVA ")]
    [InlineData("Úkol", "U\u0301kol")]
    public void Duplicate_follow_ups_are_rejected_even_when_title_spelling_uses_different_unicode_forms(string first, string second) {
        var response = JsonSerializer.Serialize(new { summary = "Reviewed", tasks = new[] { new { title = first }, new { title = second } } });
        var error = Assert.Throws<ConversationRejectedException>(() => ConversationWorkflowPlan.Parse(response));
        Assert.Contains("duplicate", error.Message, StringComparison.OrdinalIgnoreCase);
    }
}
