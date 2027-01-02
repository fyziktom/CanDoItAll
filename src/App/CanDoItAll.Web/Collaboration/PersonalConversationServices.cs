using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Workbench;

namespace CanDoItAll.Web.Collaboration;

internal static class PersonalConversationServices {
    public static IServiceCollection AddPersonalConversationServices(this IServiceCollection services) {
        services.AddConversationFileInspection();
        services.AddScoped<PersonalConversationAccounts>();
        services.AddScoped<IConversationAccounts>(scope => scope.GetRequiredService<PersonalConversationAccounts>());
        services.AddScoped<PersonalConversationAgents>();
        services.AddScoped<PersonalFloatingChatHistory>();
        services.AddScoped<PersonalSimpleChats>();
        services.AddScoped<IConversationAgentRuntime>(scope => scope.GetRequiredService<PersonalConversationAgents>());
        services.AddScoped<ReadConversationVoiceAccess>(scope => scope.GetRequiredService<PersonalConversationAgents>().VoiceAccessAsync);
        services.AddScoped<ReadConversationVoiceCaller>(scope => {
            var accounts = scope.GetRequiredService<PersonalConversationAccounts>();
            return async token => {
                var person = await accounts.RequireCurrentAsync(token);
                return (person.UserId, PersonalConversationAgents.Caller);
            };
        });
        services.AddScoped<IPrivateConversationVoicePolicy, PrivateConversationVoicePolicy>();
        services.AddScoped<ConversationAgentActions>();
        services.AddScoped<ConversationWorkflowRunner>();
        services.AddScoped<IConversationWorkLinks, PersonalWorkLinks>();

        // A global shared session would change the authority used by unrelated dashboard and API services.
        services.AddScoped(CreateProjects);
        services.AddScoped<IConversationLinks>(scope => {
            var project = scope.GetRequiredService<ConversationProjects>();
            return ActivatorUtilities.CreateInstance<ConversationLinks>(scope, project.Portfolio, project.Structure);
        });
        services.AddScoped(scope => {
            var project = scope.GetRequiredService<ConversationProjects>();
            return ActivatorUtilities.CreateInstance<ConversationProjectFiles>(scope, project.Portfolio, project.Uploads, project.Files);
        });
        services.AddScoped<IConversationTaskActions>(scope => {
            var project = scope.GetRequiredService<ConversationProjects>();
            return ActivatorUtilities.CreateInstance<ConversationTaskService>(scope, project.Session, project.Portfolio, project.Structure);
        });
        services.AddScoped(scope => {
            var project = scope.GetRequiredService<ConversationProjects>();
            CanGenerateConversationSummary canGenerate = project.Session.IsActiveAccountAsync;
            return ActivatorUtilities.CreateInstance<ConversationSummaryService>(scope,
                project.Session, project.Portfolio, project.Structure, canGenerate);
        });
        return services;
    }

    private static ConversationProjects CreateProjects(IServiceProvider scope) {
        var session = scope.GetRequiredService<PersonalConversationAccounts>();
        var portfolio = ActivatorUtilities.CreateInstance<SharedProjectPortfolio>(scope, session);
        var scanner = scope.GetRequiredService<ISharedTransferScanner>();
        ScanSharedAttachment scan = (bytes, token) => SharedProjectUploads.ScanAsync(scanner, bytes, token);
        var attachments = ActivatorUtilities.CreateInstance<SharedProjectAttachments>(scope);
        var files = ActivatorUtilities.CreateInstance<SharedProjectFileAccess>(scope, session, attachments, scan);
        var structure = ActivatorUtilities.CreateInstance<SharedProjectStructure>(scope, portfolio, files);
        var uploads = ActivatorUtilities.CreateInstance<SharedProjectUploads>(scope, portfolio, scanner);
        return new(session, portfolio, structure, uploads, files);
    }

    private sealed record ConversationProjects(ISharedProjectSession Session, SharedProjectPortfolio Portfolio,
        SharedProjectStructure Structure, SharedProjectUploads Uploads, SharedProjectFileAccess Files);
}
