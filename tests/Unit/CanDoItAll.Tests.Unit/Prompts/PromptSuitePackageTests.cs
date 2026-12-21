using System.Text;
using System.Text.Json.Nodes;
using CanDoItAll.Modules.Prompts;

namespace CanDoItAll.Tests.Unit.Prompts;

public sealed class PromptSuitePackageTests {
    [Fact]
    public void Keyed_round_trip_preserves_case_order_text_and_grades_but_no_workspace_links_or_current_draft_metadata() {
        var published = Publication();
        var file = PromptSuitePackage.Export(published, PromptSuiteExport.WithAnswerKeys);
        var json = Encoding.UTF8.GetString(file);
        Assert.DoesNotContain("Current draft", json);
        Assert.DoesNotContain(published.Summary.SuiteId.ToString(), json);
        Assert.DoesNotContain(published.Content.Cases[0].PromptVersionId!.Value.ToString(), json);
        var review = PromptSuitePackage.Review(file);
        Assert.Equal(PromptSuiteExport.WithAnswerKeys, review.Mode);
        Assert.Equal(2, review.SourceVersion);
        Assert.Equal(published.Content.Title, review.Content.Title);
        Assert.Equal(published.Content.Cases.Select(item => item.CaseId), review.Content.Cases.Select(item => item.CaseId));
        Assert.Equal(published.Content.Cases[0].Input, review.Content.Cases[0].Input);
        Assert.Equal(PromptAnswerMatch.TrimmedIgnoreCase, review.Content.Cases[0].Match);
        Assert.Equal(published.Content.Cases[0].Answers, review.Content.Cases[0].Answers);
        Assert.Empty(review.Content.Cases[1].Answers);
        Assert.All(review.Content.Cases, item => Assert.Null(item.PromptVersionId));
        Assert.Equal(file, PromptSuitePackage.Export(published with { Content = review.Content }, review.Mode));
    }

    [Fact]
    public void Inputs_only_excludes_private_keys_and_does_not_mutate_the_original() {
        var published = Publication();
        var package = PromptSuitePackage.Export(published, PromptSuiteExport.Inputs);
        Assert.DoesNotContain("private-answer", Encoding.UTF8.GetString(package));
        var review = PromptSuitePackage.Review(package);
        Assert.Equal(PromptSuiteExport.Inputs, review.Mode);
        Assert.All(review.Content.Cases, item => Assert.Empty(item.Answers));
        Assert.NotEmpty(published.Content.Cases[0].Answers);
    }

    [Fact]
    public void Drafts_and_unknown_export_modes_are_rejected() {
        var published = Publication();
        Assert.Throws<PromptTestSuiteException>(() => PromptSuitePackage.Export(published with { Version = null }, PromptSuiteExport.Inputs));
        Assert.Throws<PromptTestSuiteException>(() => PromptSuitePackage.Export(published, (PromptSuiteExport)42));
    }

    [Fact]
    public void Changes_to_content_or_publication_invalidate_the_checksum() {
        var document = Document();
        document["payload"]!["publication"] = 3;
        var failure = Reject(document);
        Assert.Contains("checksum", failure.Message);
        document["payload"]!["publication"] = 2;
        document["payload"]!["answerKeys"]![0]!["answers"]![0]!["grade"] = (int)PromptAnswerGrade.Incorrect;
        Assert.Contains("checksum", Reject(document).Message);
    }

    [Fact]
    public void Unknown_schema_missing_fields_bad_keys_aliases_and_foreign_links_fail_before_checksum_validation() {
        Action<JsonNode>[] edits = [
            payload => payload["schemaVersion"] = 47,
            payload => payload["format"] = "unknown",
            payload => payload.AsObject().Remove("answerKeys"),
            payload => payload["cases"]![0]!["promptVersionId"] = Guid.NewGuid().ToString(),
            payload => payload["cases"]![0] = null,
            payload => payload["cases"]![0]!["text"] = "",
            payload => payload["answerKeys"]![0]!["caseId"] = Guid.NewGuid().ToString(),
            payload => payload["answerKeys"]!.AsArray().RemoveAt(1),
            payload => payload["answerKeys"]![0]!["match"] = -1,
            payload => payload["answerKeys"]![0]!["answers"]![0]!["grade"] = 99,
            payload => payload["answerKeys"]![0]!["answers"]![0]!.AsObject().Remove("grade"),
            payload => payload["answerKeys"]![0]!["answers"]![1]!["text"] = " PRIVATE-ANSWER "
        ];
        foreach (var edit in edits) {
            var document = Document();
            edit(document["payload"]!);
            var error = Reject(document);
            Assert.DoesNotContain("checksum", error.Message);
            Assert.DoesNotContain("private-answer", error.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Invalid_duplicate_deep_oversize_and_excessive_token_packages_fail_without_unbounded_materialization() {
        var valid = Encoding.UTF8.GetString(PromptSuitePackage.Export(Publication(), PromptSuiteExport.Inputs));
        var duplicate = valid.Replace("\"publication\":2", "\"publication\":2,\"publication\":2", StringComparison.Ordinal);
        Assert.NotEqual(valid, duplicate);
        foreach (var invalid in new[] { "", "null", "{\"payload\":null,\"sha256\":\"\"}", duplicate, "[[[[[[[[[]]]]]]]]]" }) {
            Assert.Throws<PromptTestSuiteException>(() => PromptSuitePackage.Review(Encoding.UTF8.GetBytes(invalid)));
        }
        var many = Encoding.UTF8.GetBytes("[" + new string('0', 110_000).Replace("0", "0,", StringComparison.Ordinal) + "0]");
        Assert.Contains("too many", Assert.Throws<PromptTestSuiteException>(() => PromptSuitePackage.Review(many)).Message);
        var oversized = new byte[PromptSuitePackage.MaximumBytes + 1];
        Assert.Throws<PromptTestSuiteException>(() => PromptSuitePackage.Review(oversized));
    }

    [Fact]
    public void Maximum_case_and_alternative_counts_fit_the_format() {
        var keys = Enumerable.Range(1, PromptAnswerGrading.MaximumAnswers)
            .Select(i => new PromptExpectedAnswer($"option {i}", PromptAnswerGrade.Acceptable)).ToArray();
        var cases = Enumerable.Range(1, PromptTestSuiteLimits.MaximumCases)
            .Select(i => new PromptTestCase(Guid.NewGuid(), new string('ř', 4000), keys)).ToArray();
        var published = Publication() with { Content = new("Full", cases) };
        var file = PromptSuitePackage.Export(published, PromptSuiteExport.WithAnswerKeys);
        Assert.Equal(PromptTestSuiteLimits.MaximumCases, PromptSuitePackage.Review(file).Content.Cases.Count);
    }

    private static JsonNode Document() =>
        JsonNode.Parse(PromptSuitePackage.Export(Publication(), PromptSuiteExport.WithAnswerKeys))!;

    private static PromptTestSuiteException Reject(JsonNode document) =>
        Assert.Throws<PromptTestSuiteException>(() => PromptSuitePackage.Review(Encoding.UTF8.GetBytes(document.ToJsonString())));

    private static PromptTestSuiteSnapshot Publication() =>
        new(new(Guid.NewGuid(), "Current draft", 9, 4, true, 5, DateTimeOffset.UnixEpoch),
            new("Reference release", [
                new(Guid.NewGuid(), " Věta\n", [new("private-answer", PromptAnswerGrade.Correct), new("no", PromptAnswerGrade.Forbidden)],
                    PromptAnswerMatch.TrimmedIgnoreCase, Guid.NewGuid()),
                new(Guid.NewGuid(), "Second question", [])
            ]), 2);
}
