using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CanDoItAll.Tests.Integration;

internal static class CurrentDatabaseModelAssertions {
    internal const int WorkflowEntityCount = 18;
    internal const int ProjectsEntityCount = 11;
    internal const int PromptsEntityCount = 22;
    internal const int WorkbenchEntityCount = 18;
    internal const int CrmHrEntityCount = 31;

    internal static void Canonical(IModel model) {
        Assert.Equal(230, model.GetEntityTypes().Count());
        var share = Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == "Collaboration_ThreadShares");
        Assert.Equal("Collaboration_Memberships", Assert.Single(share.GetForeignKeys()).PrincipalEntityType.GetTableName());
        Assert.Contains(share.GetIndexes(), index => index.Properties.Select(property => property.Name).SequenceEqual(["RecipientId", "ExpiresAtUtc"]));
        var file = Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == "Collaboration_Attachments");
        Assert.Equal("MessageId", Assert.Single(file.FindPrimaryKey()!.Properties).Name);
        Assert.Equal("Collaboration_PrivateMessages", Assert.Single(file.GetForeignKeys()).PrincipalEntityType.GetTableName());
        var voice = Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == "Collaboration_VoicePreferences");
        Assert.Equal(["ListenerId", "SpeakerId"], voice.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        var chatAgent = Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == "Collaboration_ChatAgents");
        Assert.Equal(["MembershipId", "AgentId"], chatAgent.FindPrimaryKey()!.Properties.Select(property => property.Name).ToArray());
        Assert.Equal("Collaboration_Memberships", Assert.Single(chatAgent.GetForeignKeys()).PrincipalEntityType.GetTableName());
        var dispatch = model.GetEntityTypes().Where(entity =>
            entity.GetTableName()?.StartsWith("ProviderHistory_Dispatch", StringComparison.Ordinal) == true);
        Assert.Equal(["ProviderHistory_DispatchAttempts", "ProviderHistory_DispatchBudgets",
            "ProviderHistory_DispatchResources", "ProviderHistory_DispatchTransfers"],
            dispatch.Select(entity => entity.GetTableName()!).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("Prompts_PolicyAuthority", model.FindEntityType(typeof(PromptPolicyAuthority))?.GetTableName());
        Assert.Equal("Prompts_PolicyHosts", model.FindEntityType(typeof(PromptPolicyHostRecord))?.GetTableName());
        Assert.Equal("Prompts_Effects", model.FindEntityType(typeof(PromptEffectRecord))?.GetTableName());
        Assert.Equal("Prompts_InferenceAdmissions", model.FindEntityType(typeof(InferenceAdmission))?.GetTableName());
        Assert.Equal("Prompts_Changes", model.FindEntityType(typeof(PromptChangeRecord))?.GetTableName());
        Assert.Equal("Prompts_TestSuites", model.FindEntityType(typeof(PromptTestSuiteRecord))?.GetTableName());
        Assert.Equal("Prompts_TestSuiteVersions", model.FindEntityType(typeof(PromptTestSuiteVersionRecord))?.GetTableName());
        Assert.Equal("AgentFramework_AccountUsage", model.FindEntityType(typeof(AccountAgentUsage))?.GetTableName());
        Assert.Equal("AgentFramework_AccountConversations", model.FindEntityType(typeof(AccountAgentConversation))?.GetTableName());
        Assert.Equal("Infrastructure_WorkspaceHosting", model.FindEntityType(typeof(WorkspaceHostingRegistration))?.GetTableName());
        Assert.Equal("Projects_Memberships", model.FindEntityType(typeof(ProjectMembership))?.GetTableName());
        Assert.Equal("CrmHr_ProjectAssigneeNameGrants", model.FindEntityType(typeof(ProjectAssigneeNameGrant))?.GetTableName());
        Assert.Equal("Projects_MemberFileGrants", model.FindEntityType(typeof(ProjectMemberFileGrant))?.GetTableName());
        Assert.Equal("Workbench_SharedTransferInbox", model.FindEntityType(typeof(SharedTransferRequest))?.GetTableName());
        var charge = model.FindEntityType(typeof(TransferredProjectCharge))!;
        Assert.Equal("Workbench_TransferredProjectCharges", charge.GetTableName());
        Assert.Equal(nameof(TransferredProjectCharge.InvocationId), Assert.Single(charge.FindPrimaryKey()!.Properties).Name);
        var review = Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == "process_staffing_reviews");
        Assert.Equal("IntentId", Assert.Single(review.FindPrimaryKey()!.Properties).Name);
        Assert.Equal("Workspace_RemoteTemplatePublications", model.FindEntityType(typeof(RemoteTemplatePublication))?.GetTableName());
    }
}
