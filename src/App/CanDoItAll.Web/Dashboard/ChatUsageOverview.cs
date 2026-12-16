using CanDoItAll.AgentFramework.Components;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Web.Collaboration;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Web.Dashboard;

internal sealed record UsageLine(string Label, string Summary);

internal sealed class ChatUsageOverview(ILlmChatUsage simple, IOptions<WorkspaceHostingOptions> hosting, TimeProvider clock,
    SharedProjectWebSession? session = null, AccountAgentUsageStore? assigned = null, SharedAutomationActivity? activity = null,
    SharedProjectPortfolio? projects = null) {
    internal const int Days = 7;

    internal async Task<IReadOnlyList<UsageLine>> ReadAsync(CancellationToken token) {
        var account = session is null ? null : await session.RequireAccountAsync(token);
        var member = account is { IsAdministrator: false };
        if (member && account!.UserId is null) {
            throw new UnauthorizedAccessException();
        }
        var since = clock.GetUtcNow().AddDays(-Days);
        var lines = new List<UsageLine>();
        var chats = new List<LlmChatUsage>();
        if (!member || account!.Scopes.Contains(ApiAccessScopeNames.ReadLlmChats)) {
            var summary = await simple.SummarizeAsync(member ? account!.UserId : null, null, since, token);
            if (summary.Requests > 0) {
                chats.Add(summary);
                lines.Add(new("Simple Chats", Format(summary)));
            }
        }
        if (assigned is not null && account is not null) {
            var host = hosting.Value;
            var rows = await assigned.SummarizeAsync(host.InstanceId, host.ProfileId, member ? account.UserId : null, since, token);
            foreach (var group in rows.OrderBy(item => item.Activity)) {
                var summary = new LlmChatUsage(group.Requests, group.Tokens, group.KnownUsd, group.Unpriced);
                chats.Add(summary);
                lines.Add(new(group.Activity switch {
                    AccountAgentActivity.Project => "Project chats",
                    AccountAgentActivity.WorkflowReview => "Workflow reviews",
                    AccountAgentActivity.ProcessReview => "Process reviews",
                    _ => "Agent chats"
                }, Format(summary)));
            }
        }
        if (chats.Count > 1) {
            lines.Insert(0, new("All chats", Format(Total(chats))));
        }
        if (account is not null && activity is not null) {
            var combined = new List<LlmChatUsage>(chats);
            foreach (var kind in new[] { AccountResourceKind.Workflow, AccountResourceKind.Process }) {
                var page = await activity.DashboardAsync(kind, Days, token);
                if (page.Total == 0) {
                    continue;
                }
                lines.Add(new(kind == AccountResourceKind.Workflow ? "Workflow runs" : "Process runs",
                    ChatUsageText.Summary(page.Total, page.Tokens, page.Cost, page.MissingCost)));
                combined.Add(new(page.Total, page.Tokens ?? 0, page.Cost ?? 0, page.MissingCost));
            }
            if (combined.Count > chats.Count) {
                lines.Insert(0, new("Chats and runs", Format(Total(combined))));
            }
        }
        if (session is not null) {
            var current = await session.RequireAccountAsync(token);
            if (account is null || current.UserId != account.UserId || current.IsAdministrator != account.IsAdministrator ||
                !current.Scopes.SequenceEqual(account.Scopes)) {
                throw new UnauthorizedAccessException();
            }
        }
        return lines;
    }

    internal async Task<IReadOnlyList<UsageLine>> ProjectAsync(SharedProjectSummary project, CancellationToken token) {
        if (assigned is null || session is null || projects is null) {
            throw new UnauthorizedAccessException();
        }
        var account = await session.RequireAccountAsync(token);
        if ((!account.IsAdministrator && !account.UserId.HasValue) ||
            (await projects.RequireProjectAsync(project.Id, token)).LifetimeId != project.LifetimeId) {
            throw new UnauthorizedAccessException();
        }
        var host = hosting.Value;
        var start = new DateTimeOffset(clock.GetUtcNow().UtcDateTime.Date.AddDays(-29), TimeSpan.Zero);
        var days = await assigned.ProjectHistoryAsync(host.InstanceId, host.ProfileId, account.IsAdministrator ? null : account.UserId,
            project.Id, project.LifetimeId, start, token);
        var current = await session.RequireAccountAsync(token);
        if (current.UserId != account.UserId || current.IsAdministrator != account.IsAdministrator ||
            (await projects.RequireProjectAsync(project.Id, token)).LifetimeId != project.LifetimeId) {
            throw new UnauthorizedAccessException();
        }
        return days.Select(day => new UsageLine(day.DateUtc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ChatUsageText.Summary(day.Requests, day.Tokens, day.KnownUsd, day.Unpriced))).ToArray();
    }

    private static LlmChatUsage Total(IReadOnlyList<LlmChatUsage> rows) =>
        new(rows.Sum(item => item.Requests), rows.Sum(item => item.Tokens), rows.Sum(item => item.KnownUsd), rows.Sum(item => item.Unpriced));

    private static string Format(LlmChatUsage usage) =>
        ChatUsageText.Summary(usage.Requests, usage.Tokens, usage.KnownUsd, usage.Unpriced);
}
