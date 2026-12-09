using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Tests.Playwright;

internal static class SharedAssigneeDisclosureScenarios {
    public static async Task VerifyAsync(ApiAccessProductionHost host, Guid account, string token) {
        var connection = host.OwnedDatabaseProfile.ConnectionString;
        await using var projects = new ProjectsDbContext(new DbContextOptionsBuilder<ProjectsDbContext>().UseNpgsql(connection).Options);
        await using var work = new WorkbenchDbContext(new DbContextOptionsBuilder<WorkbenchDbContext>().UseNpgsql(connection).Options);
        await using var crm = new CrmHrDbContext(new DbContextOptionsBuilder<CrmHrDbContext>().UseNpgsql(connection).Options);
        var party = new Party { DisplayName = "Casey Matrix", PartyType = PartyType.Person };
        crm.Add(party);
        var cases = from member in new[] { false, true }
                    from assigned in new[] { false, true }
                    from consent in new[] { false, true }
                    select new { Member = member, Assigned = assigned, Consent = consent,
                        Project = new Project { Name = $"Assignment {member} {assigned} {consent}", Slug = Guid.NewGuid().ToString("N") } };
        var scenarios = cases.ToArray();
        foreach (var item in scenarios) {
            var project = item.Project;
            projects.Add(project);
            if (item.Member) {
                projects.Add(new ProjectMembership { ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = account, Role = ProjectMemberRole.Reader });
            }
            work.Add(new ProjectObjectRecord { ProjectId = project.Id, NodeKey = "check", ObjectType = ProjectObjectType.WorkItem,
                ObjectSubtype = ProjectObjectSubtypePolicy.Task, Title = "Review" });
            if (item.Assigned) {
                work.Add(new ProjectWorkAssignmentRecord { ProjectId = project.Id, ProjectLifetimeId = project.LifetimeId, NodeKey = "check", PartyId = party.Id });
            }
            if (item.Consent) {
                crm.Add(new ProjectAssigneeNameGrant { ProjectId = project.Id, LifetimeId = project.LifetimeId, AccountId = account, PartyId = party.Id });
            }
        }
        await projects.SaveChangesAsync();
        await crm.SaveChangesAsync();
        await work.SaveChangesAsync();
        host.Client.DefaultRequestHeaders.Authorization = null;
        foreach (var item in scenarios) {
            foreach (var signedIn in new[] { false, true }) {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/team/projects/{item.Project.Id:D}/{item.Project.LifetimeId:D}/tasks");
                if (signedIn) {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }
                using var response = await host.Client.SendAsync(request);
                if (!signedIn || !item.Member) {
                    Assert.Equal(signedIn ? HttpStatusCode.NotFound : HttpStatusCode.Unauthorized, response.StatusCode);
                    Assert.DoesNotContain(party.DisplayName, await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                var page = await response.Content.ReadFromJsonAsync<SharedProjectTaskPage>();
                var task = Assert.Single(page!.Assignments);
                Assert.Equal(item.Assigned, task.Assigned);
                Assert.Equal(item.Assigned && item.Consent ? party.DisplayName : null, task.Assignee);
            }
        }
        var allowed = scenarios.Where(item => item.Member).Select(item => item.Project.Id).Take(3).ToArray();
        await projects.Set<ProjectMembership>().Where(row => row.AccountId == account && !allowed.Contains(row.ProjectId)).ExecuteDeleteAsync();
        var currentCount = await projects.Set<Project>().CountAsync();
        projects.AddRange(Enumerable.Range(currentCount, 1000 - currentCount).Select(index =>
            new Project { Name = $"Separated project {index}", Slug = $"separate-{index}" }));
        await projects.SaveChangesAsync();
        using var list = new HttpRequestMessage(HttpMethod.Get, "/api/team/projects/");
        list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var visible = await host.Client.SendAsync(list);
        visible.EnsureSuccessStatusCode();
        var portfolio = await visible.Content.ReadFromJsonAsync<SharedProjectSummary[]>();
        Assert.Equal(allowed.Order(), portfolio!.Select(row => row.Id).Order());
    }
}
