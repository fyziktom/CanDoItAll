using CanDoItAll.Modules.Prompts;
using Microsoft.AspNetCore.Components.Forms;

namespace CanDoItAll.Prompts.UI.Gallery;

public sealed class PromptTestSuiteEditor {
    internal static string MatchLabel(PromptAnswerMatch match) => match switch {
        PromptAnswerMatch.Exact => "Exact text",
        PromptAnswerMatch.Trimmed => "Ignore outer whitespace",
        PromptAnswerMatch.TrimmedIgnoreCase => "Ignore outer whitespace and case",
        _ => throw new ArgumentOutOfRangeException(nameof(match))
    };

    private readonly PromptTestSuiteSnapshot? publication;

    public PromptTestSuiteEditor(PromptTestSuiteSnapshot? snapshot = null) {
        publication = snapshot?.Version is > 0 ? snapshot : null;
        Summary = snapshot?.Summary;
        SuiteId = Summary?.SuiteId ?? Guid.NewGuid();
        Version = snapshot?.Version;
        Title = snapshot?.Content.Title ?? string.Empty;
        Source = snapshot?.Content.Source;
        License = snapshot?.Content.License;
        Cases = snapshot is null ? [new()] : snapshot.Content.Cases.Select(item => new Case(item)).ToList();
        Context = new(this);
    }

    public Guid SuiteId { get; }
    public PromptTestSuiteSummary? Summary { get; }
    public int? Version { get; }
    public int SelectedVersion => Version ?? 0;
    public string Title { get; set; }
    public string? Source { get; set; }
    public string? License { get; set; }
    public bool ShowDetails { get; set; }
    public List<Case> Cases { get; }
    public int Position { get; private set; }
    public Case Current => Cases[Position];
    public EditContext Context { get; }
    public bool IsDirty { get; private set; }
    public PromptSuiteRun? Run { get; private set; }
    public bool IsRunning => Run is not null;

    public void BeginRun() {
        if (publication is not null) {
            Run ??= new(publication);
        }
    }

    public void EndRun() => Run = null;

    public PromptSuiteReport? Report => Version is { } version && Cases.Any(item => item.Evaluation is not null)
        ? PromptSuiteGrading.Summarize(SuiteId, version, Cases.Select(item => new PromptCaseResult(item.CaseId, item.Evaluation)).ToArray())
        : null;

    public void MarkChanged() {
        IsDirty = true;
        Current.ClearGrade();
    }

    public void AddCase() {
        Cases.Add(new());
        Position = Cases.Count - 1;
        MarkChanged();
    }

    public void RemoveCurrent() {
        if (Cases.Count > 1) {
            Cases.RemoveAt(Position);
            Select(Position);
            MarkChanged();
        }
    }

    public void Select(int position) => Position = Math.Clamp(position, 0, Cases.Count - 1);

    public SavePromptTestSuite Capture() =>
        new(SuiteId, Summary?.Revision ?? 0, new(Title, Cases.Select(item => item.Capture()).ToArray(), Source, License));

    public static PromptTestSuiteEditor FromTemplate(PromptTestSuiteContent template) {
        var copy = new PromptTestSuiteEditor { Title = template.Title, Source = template.Source, License = template.License };
        copy.Cases.Clear();
        copy.Cases.AddRange(template.Cases.Select(item => new Case(item)));
        copy.MarkChanged();
        return copy;
    }

    public sealed class Case(PromptTestCase? item = null) {
        public Guid CaseId { get; } = item?.CaseId ?? Guid.NewGuid();
        public string Input { get; set; } = item?.Input ?? string.Empty;
        public Guid? PromptVersionId { get; set; } = item?.PromptVersionId;
        public PromptAnswerMatch Match { get; set; } = item?.Match ?? PromptAnswerMatch.Exact;
        public PromptCasePartition Partition { get; set; } = item?.Partition ?? PromptCasePartition.Test;
        public PromptCaseAttachment? Attachment { get; set; } = item?.Attachment;
        public string? Family { get; set; } = item?.Family;
        public string? Language { get; set; } = item?.Language;
        public decimal Weight { get; set; } = item?.Weight ?? 1;
        public List<Answer> Answers { get; } = item?.Answers.Select(answer => new Answer(answer)).ToList() ?? [];
        public string Sample { get; set; } = string.Empty;
        public PromptAnswerEvaluation? Evaluation { get; private set; }
        public string? Feedback { get; private set; }

        public PromptTestCase Capture() =>
            new(CaseId, Input, Answers.Select(answer => new PromptExpectedAnswer(answer.Text, answer.Grade)).ToArray(),
                Match, PromptVersionId, Family, Language, Partition, Weight, Attachment);

        public void ClearGrade() {
            Evaluation = null;
            Feedback = null;
        }

        public void Grade() {
            var answers = Capture().Answers;
            if (PromptAnswerGrading.Validate(answers, Match) is { } error) {
                Feedback = error;
                return;
            }
            Evaluation = PromptAnswerGrading.Evaluate(answers, Match, Sample);
            Feedback = Evaluation.Score is { } score ? $"{Evaluation.Grade} · {score:P0}" : "Unassessed · no answer key";
        }
    }

    public sealed class Answer(PromptExpectedAnswer? answer = null) {
        public string Text { get; set; } = answer?.Text ?? string.Empty;
        public PromptAnswerGrade Grade { get; set; } = answer?.Grade ?? PromptAnswerGrade.Correct;
    }
}
