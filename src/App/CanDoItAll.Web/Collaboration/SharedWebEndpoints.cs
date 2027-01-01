using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Workspace.ApiAccess;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;
using CanDoItAll.Web.Api;
using CanDoItAll.Web.Components;
using CanDoItAll.Web.Components.Collaboration;
using CanDoItAll.Web.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CanDoItAll.Web.Collaboration;

internal static class SharedWebEndpoints {
    internal const string AttachmentsPath = "/team/attachments";
    internal static string AttachmentUrl(Guid project, Guid lifetime, Guid node) => $"{AttachmentsPath}/{project:D}/{lifetime:D}/{node:D}";
    internal sealed class PublishedAsset { }
    private sealed class AdministratorFileResource { }
    private sealed class ProviderEndpoint { }
    internal static bool IsProviderRequest(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<ProviderEndpoint>() is not null;
    internal sealed record FileDownloadSession(System.Security.Claims.ClaimsPrincipal Principal);
    internal static async Task AdmitAsync(HttpContext context, RequestDelegate next) {
        var path = context.Request.Path;
        if (path == "/health" || context.GetEndpoint()?.Metadata.GetMetadata<PublishedAsset>() is not null ||
                path.StartsWithSegments("/_framework")) {
            await next(context);
            return;
        }
        context.Response.Headers.CacheControl = "no-store";
        if (!context.Request.IsHttps) {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        if (path.StartsWithSegments("/api/access") || path.StartsWithSegments("/api/team") || IsProviderRequest(context) ||
            context.GetEndpoint()?.Metadata.GetMetadata<ConversationApi.Endpoint>() is not null) {
            await next(context);
            return;
        }
        if (path == SharedWebAuthentication.LoginPath || path == SharedWebAuthentication.RecoveryPath ||
                path == SharedWebAuthentication.ExternalLoginPath || path == SharedWebAuthentication.ExternalRecoveryPath || path == "/team/oidc-callback") {
            await next(context);
            return;
        }
        var fileDownload = path.StartsWithSegments(AttachmentsPath);
        var adminFile = context.GetEndpoint()?.Metadata.GetMetadata<AdministratorFileResource>() is not null;
        var page = context.GetEndpoint()?.Metadata.GetMetadata<ComponentTypeMetadata>() is not null;
        var legacy = path == SharedWorkspaceNavigation.LegacyPath || path == SharedWorkspaceNavigation.LegacyPath + "/";
        if (!page && !legacy && path != SharedWebAuthentication.LogoutPath && !path.StartsWithSegments("/_blazor") && !fileDownload && !adminFile) {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var authentication = await context.AuthenticateAsync(SharedWebAuthentication.Cookie);
        if (!authentication.Succeeded) {
            if (page || legacy) {
                context.Response.Redirect(SharedThreadRoute.SignIn(SharedWebAuthentication.LoginPath, SharedThreadRoute.FromRequest(context.Request)));
            } else {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            return;
        }
        context.User = authentication.Principal!;
        if (adminFile && context.Features.Get<ApiSessionIdentity>() is not { IsAdministrator: true }) {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (legacy) {
            context.Response.Redirect(SharedWorkspaceNavigation.HomePath);
            return;
        }
        if (page && (context.Features.Get<ApiSessionIdentity>() is not { } account ||
                SharedWorkspaceNavigation.Resolve(path.Value!, account, context.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<SharedTransferOptions>>().Value.Enabled) == SharedWorkspacePage.Unavailable)) {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (fileDownload) {
            context.Features.Set(new FileDownloadSession(context.User));
        }
        await next(context);
    }

    internal static void MapSharedWeb(this WebApplication app, bool enableSharedProviderApi) {
        app.MapGroup("").WithMetadata(new AdministratorFileResource()).RequireAuthorization(policy => policy
            .AddAuthenticationSchemes(SharedWebAuthentication.Cookie).RequireRole(SharedWebAuthentication.AdminRole)).MapCanDoItAllManagedFiles();
        app.MapGet(AttachmentsPath + "/{project:guid}/{lifetime:guid}/{node:guid}", async (Guid project, Guid lifetime, Guid node,
            HttpContext context, SharedProjectFileAccess files, CancellationToken token) => {
            context.Response.Headers.XContentTypeOptions = "nosniff";
            try {
                var content = await files.DownloadAsync(project, lifetime, node, token);
                return Results.File(content.Content, "application/octet-stream", content.File.Name);
            } catch (Exception error) when (error is UnauthorizedAccessException or IOException or InvalidOperationException) {
                return Results.NotFound();
            }
        });
        var apiOptions = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ApiAccessOptions>>().Value;
        if (enableSharedProviderApi) {
            if (!apiOptions.Enabled || !apiOptions.Authorization.Enabled) {
                throw new InvalidOperationException("The shared provider API requires Api:Enabled and Api:Authorization:Enabled.");
            }
            ProviderRoutes(ApiAccessScopeNames.ReadSharedProviderCatalog).MapSharedProviderCatalogApi();
            ProviderRoutes(ApiAccessScopeNames.InvokeSharedProviders).MapSharedProviderInferenceApi();
            ProviderRoutes(ApiAccessScopeNames.ReadSharedProviderCatalog).MapSharedMediaCatalog();
            ProviderRoutes(ApiAccessScopeNames.InvokeSharedProviderServices).MapSharedMediaInference();

            RouteGroupBuilder ProviderRoutes(string scope) => app.MapGroup("")
                .WithMetadata(new ProviderEndpoint())
                .RequireAuthorization(policy => policy.RequireAuthenticatedUser()
                    .RequireAssertion(context => ApiAuthorizationPolicies.HasScope(context.User, scope)));
        }
        if (apiOptions.Enabled && apiOptions.Authorization.Enabled) {
            app.MapGroup("/api").MapAccess(apiOptions);
            if (apiOptions.UserAuthentication.Enabled) {
                app.MapConversationApi(apiOptions.OpenApiEnabled);
            }
            var projects = app.MapGroup("/api/team/projects").RequireAuthorization(ApiAuthorizationPolicies.UserSession);
            projects.AddEndpointFilter(async (invocation, next) => {
                try {
                    return await next(invocation);
                } catch (UnauthorizedAccessException) {
                    return Results.NotFound();
                }
            });
            projects.MapGet("/", (SharedProjectPortfolio portfolio, CancellationToken token) => portfolio.ListAsync(token))
                .RequireAuthorization(ApiAccessScopeNames.ReadProjects);
            projects.MapGet("/{id:guid}/{lifetime:guid}", (Guid id, Guid lifetime, SharedProjectPortfolio portfolio, CancellationToken token) =>
                portfolio.OpenAsync(id, lifetime, token)).RequireAuthorization(ApiAccessScopeNames.ReadProjects);
            projects.MapGet("/{id:guid}/{lifetime:guid}/tasks", (Guid id, Guid lifetime, int? offset, SharedProjectPortfolio portfolio, CancellationToken token) =>
                offset is < 0 ? Task.FromResult<IResult>(Results.BadRequest()) : ReadTasksAsync(id, lifetime, offset ?? 0, portfolio, token))
                .RequireAuthorization(ApiAccessScopeNames.ReadProjects);
            projects.MapGet("/{id:guid}/{lifetime:guid}/automations", async Task<IResult> (Guid id, Guid lifetime, int? offset, SharedProjectPortfolio portfolio, CancellationToken token) =>
                offset is < 0 ? Results.BadRequest() : Results.Ok(await portfolio.ReadAutomationsAsync(id, lifetime, offset ?? 0, token)))
                .RequireAuthorization(ApiAccessScopeNames.ReadProjects);
            projects.MapPost("/{id:guid}/{lifetime:guid}/assistants/{agent:guid}", async Task<IResult> (Guid id, Guid lifetime, Guid agent,
                SharedAssistantQuestion request, SharedProjectAssistant assistant, CancellationToken token) => {
                if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > 4000) {
                    return Results.BadRequest();
                }
                try {
                    return Results.Ok(new SharedAssistantAnswer(await assistant.AskAsync(agent, id, lifetime, request.Question, token)));
                } catch (SharedProjectAssistant.PromptRejectedException) {
                    return Results.UnprocessableEntity();
                }
            })
                .RequireAuthorization(ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.ReadAgents, ApiAccessScopeNames.ExecuteAgents);
            projects.MapPut("/{id:guid}/{lifetime:guid}/definition", (Guid id, Guid lifetime, SharedProjectEdit edit,
                SharedProjectPortfolio portfolio, CancellationToken token) => id != edit.Expected.Project.ProjectId ||
                lifetime != edit.Expected.Project.LifetimeId || edit.OperationId == Guid.Empty
                ? Task.FromResult<IResult>(Results.BadRequest()) : SaveAsync(edit, portfolio, token))
                .RequireAuthorization(ApiAccessScopeNames.ReadProjects, ApiAccessScopeNames.WriteProjects);
        }
        app.MapGet(SharedWebAuthentication.LoginPath, (HttpRequest request) =>
            new RazorComponentResult<SharedSignIn>(new { Destination = SharedThreadRoute.FromRequest(request) }));
        app.MapPost(SharedWebAuthentication.LoginPath, SignInAsync);
        app.MapGet(SharedWebAuthentication.RecoveryPath, () => new RazorComponentResult<SharedSignIn>(new { Recovery = true }));
        app.MapPost(SharedWebAuthentication.RecoveryPath, RequestRecoveryAsync);
        app.MapPost(SharedWebAuthentication.LogoutPath, SignOutAsync);
        if (app.Configuration.GetSection(WorkspaceHostingOptions.SectionName + ":OpenIdConnect").Exists()) {
            app.MapGet(SharedWebAuthentication.ExternalRecoveryPath, () => Results.Challenge(
                new Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectChallengeProperties {
                    Prompt = "login", RedirectUri = SharedWorkspaceNavigation.HomePath
                }, [SharedWebAuthentication.Federation]));
            app.MapGet(SharedWebAuthentication.ExternalLoginPath, (HttpRequest request) => Results.Challenge(
                new AuthenticationProperties { RedirectUri = SharedThreadRoute.AfterSignIn(request) }, [SharedWebAuthentication.Federation]));
        }
        app.MapRazorComponents<App>().AddAdditionalAssemblies(Composition.ModuleAssemblies.All).AddInteractiveServerRenderMode();
    }

    internal sealed record SharedProjectEdit(Guid OperationId, ProjectDefinitionExpectation Expected, ProjectDefinitionScalars Scalars);

    private static async Task<IResult> RequestRecoveryAsync(HttpContext context, IAntiforgery antiforgery,
        [FromKeyedServices(SharedWebAuthentication.RecoveryPath)] ApiLoginThrottle throttle, SharedPasswordRecovery recovery) {
        if (!await antiforgery.IsRequestValidAsync(context)) {
            return Results.BadRequest();
        }
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var username = form["username"].ToString();
        try {
            if (!throttle.TryAcquire(context, username)) {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            await recovery.RequestAsync(username, context.RequestAborted);
        } catch (ArgumentException) {
            // Malformed account names receive the same public receipt as absent accounts.
        }
        return new RazorComponentResult<SharedSignIn>(new { Recovery = true, Requested = true });
    }

    private static async Task<IResult> ReadTasksAsync(Guid id, Guid lifetime, int offset, SharedProjectPortfolio portfolio, CancellationToken token) =>
        Results.Ok(await portfolio.ReadTasksAsync(id, lifetime, offset, token));

    private static async Task<IResult> SaveAsync(SharedProjectEdit edit, SharedProjectPortfolio portfolio, CancellationToken token) {
        var result = await portfolio.UpdateAsync(edit.Expected, edit.Scalars, edit.OperationId, token);
        return result switch {
            ProjectDefinitionOutcome<ProjectDefinitionScalarsAcknowledgement>.Accepted accepted => Results.Ok(accepted.Result.Acknowledgement),
            ProjectDefinitionOutcome<ProjectDefinitionScalarsAcknowledgement>.Unconfirmed => Results.StatusCode(StatusCodes.Status503ServiceUnavailable),
            _ => Results.Conflict()
        };
    }

    private static async Task<IResult> SignInAsync(HttpContext context, IAntiforgery antiforgery, ApiLoginThrottle throttle, ApiSessionService sessions) {
        if (!await antiforgery.IsRequestValidAsync(context)) {
            return Results.BadRequest();
        }
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var credentials = new ApiLoginRequest(form["username"].ToString(), form["password"].ToString());
        try {
            if (!throttle.TryAcquire(context, credentials.UserName)) {
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }
            var session = await sessions.OpenPasswordSessionAsync(credentials, context.RequestAborted);
            if (session is null) {
                return Denied(context.Request);
            }
            await context.SignInAsync(SharedWebAuthentication.Cookie, SharedWebAuthentication.SessionTicket(session.Id),
                new AuthenticationProperties { ExpiresUtc = session.ExpiresAtUtc, AllowRefresh = false });
            return Results.LocalRedirect(SharedThreadRoute.AfterSignIn(context.Request));
        } catch (ArgumentException) {
            return Denied(context.Request);
        } catch (ApiLoginBusyException) {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }
    }

    private static IResult Denied(HttpRequest request) =>
        new RazorComponentResult<SharedSignIn>(new { Failed = true, Destination = SharedThreadRoute.FromRequest(request) }) {
            StatusCode = StatusCodes.Status401Unauthorized
        };

    private static async Task<IResult> SignOutAsync(HttpContext context, IAntiforgery antiforgery, IApiTokenRegistry registry, TimeProvider clock) {
        if (!await antiforgery.IsRequestValidAsync(context)) {
            return Results.BadRequest();
        }
        if (!Guid.TryParse(context.User.FindFirst(SharedWebAuthentication.SessionClaim)?.Value, out var id)) {
            return Results.Unauthorized();
        }
        await registry.RevokeAsync(id, clock.GetUtcNow(), context.RequestAborted);
        await context.SignOutAsync(SharedWebAuthentication.Cookie);
        return Results.LocalRedirect(SharedWebAuthentication.LoginPath);
    }
}
