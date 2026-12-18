using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.SharedProviders.Abstractions;
using Microsoft.Playwright;

namespace CanDoItAll.Tests.Playwright;

public sealed partial class SharedWorkspaceBrowserTests {
    [Fact]
    public async Task Team_publisher_requires_opt_in_and_separate_catalog_and_inference_credentials() {
        await using var host = new ApiAccessProductionHost();
        var password = ApiAccessProductionHost.Secret();
        var settings = SharedSettings(host);
        await host.StartAsync(password, overrides: settings, readinessPath: "/health");
        var admin = await ApiAccessSettingsBrowserTests.LoginAsync(host.Client, "admin", password);
        host.ProtectSecrets(admin.Token);
        var reader = await IssueAsync("catalog-reader", ApiAccessScopeNames.ReadSharedProviderCatalog);
        var caller = await IssueAsync("model-caller", ApiAccessScopeNames.InvokeSharedProviders);
        var general = await IssueAsync("general-client", ApiAccessScopeNames.Api);
        await ExpectAsync(SharedProviderRoutes.Catalog, reader, HttpStatusCode.NotFound);
        await ExpectAsync(SharedProviderRoutes.ChatCompletions, caller, HttpStatusCode.NotFound, post: true);

        var key = $"{WorkspaceHostingOptions.SectionName}:{nameof(WorkspaceHostingOptions.EnableSharedProviderApi)}";
        settings[key] = "true";
        await host.StartAsync(password, management: false, overrides: settings, readinessPath: "/health");
        using var playwright = await Microsoft.Playwright.Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync();
        await using var context = await browser.NewContextAsync(new() { IgnoreHTTPSErrors = true });
        await SignInAsync(context, host, "admin", password);
        Assert.Equal(401, (await context.APIRequest.GetAsync(host.HttpsUrl + SharedProviderRoutes.Catalog)).Status);
        await ExpectAsync("/api/projects", general, HttpStatusCode.NotFound);
        await ExpectAsync("/api/access/tokens", admin.Token, HttpStatusCode.NotFound);
        foreach (var route in new[] { SharedProviderRoutes.Catalog, SharedProviderRoutes.Models }) {
            await ExpectAsync(route, null, HttpStatusCode.Unauthorized);
            await ExpectAsync(route, general, HttpStatusCode.Forbidden);
            await ExpectAsync(route, caller, HttpStatusCode.Forbidden);
            await ExpectAsync(route, reader, HttpStatusCode.OK);
        }
        var catalog = await ExpectAsync(SharedProviderRoutes.Catalog, reader, HttpStatusCode.OK);
        Assert.NotEqual(Guid.Empty, SharedProviderProtocolJson.DeserializeCatalog(catalog).SourceInstanceId.Value);
        foreach (var route in new[] { SharedProviderRoutes.Responses, SharedProviderRoutes.ChatCompletions, SharedProviderRoutes.ImageGenerations }) {
            await ExpectAsync(route, null, HttpStatusCode.Unauthorized, post: true);
            await ExpectAsync(route, reader, HttpStatusCode.Forbidden, post: true);
            await ExpectAsync(route, general, HttpStatusCode.Forbidden, post: true);
            var error = await ExpectAsync(route, caller, HttpStatusCode.BadRequest, post: true, missingProject: true);
            Assert.Contains("shared_provider_access_context_invalid", error, StringComparison.Ordinal);
        }
        await context.CloseAsync();
        settings[key] = "false";
        await host.StartAsync(password, management: false, overrides: settings, readinessPath: "/health");
        await ExpectAsync(SharedProviderRoutes.Catalog, reader, HttpStatusCode.NotFound);
        await ExpectAsync(SharedProviderRoutes.Responses, caller, HttpStatusCode.NotFound, post: true);

        async Task<string> IssueAsync(string subject, string scope) {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/access/tokens") {
                Content = JsonContent.Create(new ApiTokenIssueRequest { Subject = subject, Scopes = [scope] })
            };
            request.Headers.Authorization = new("Bearer", admin.Token);
            using var response = await host.Client.SendAsync(request);
            response.EnsureSuccessStatusCode();
            var issued = Assert.IsType<ApiTokenIssueResult>(await response.Content.ReadFromJsonAsync<ApiTokenIssueResult>());
            host.ProtectSecrets(issued.Token);
            return issued.Token;
        }

        async Task<string> ExpectAsync(string path, string? bearer, HttpStatusCode status, bool post = false, bool missingProject = false) {
            using var request = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, path);
            if (bearer is not null) {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            }
            if (post) {
                request.Content = JsonContent.Create(new { });
            }
            if (missingProject) {
                request.Headers.Add(SharedProviderHeaders.AccessContextReferenceType, AccessContextReferenceTypes.Project.Value);
            }
            using var response = await host.Client.SendAsync(request);
            Assert.Equal(status, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }
    }
}
