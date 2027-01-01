using CanDoItAll.Modules.Workspace.ApiAccess;

namespace CanDoItAll.Tests.Unit;

public sealed class ConversationApiScopeTests {
    [Theory]
    [InlineData(ApiAccessScopeNames.ReadConversations)]
    [InlineData(ApiAccessScopeNames.WriteConversations)]
    [InlineData(ApiAccessScopeNames.ManageConversationMembers)]
    public void Conversation_grants_are_distinct_sensitive_user_only_capabilities(string capability) {
        var entry = Assert.Single(ApiScopeCatalog.All, item => item.Name == capability);
        Assert.Equal("collaboration", entry.Section);
        Assert.True(entry.Sensitive);
        Assert.True(entry.UserSelectable);
        Assert.False(entry.MachineSelectable);
        Assert.Equal([capability], ApiScopeCatalog.ValidateGrants([capability], forUser: true));
        Assert.Throws<InvalidOperationException>(() => ApiScopeCatalog.ValidateGrants([capability], forUser: false));
        Assert.Throws<InvalidOperationException>(() => ApiScopeCatalog.ValidateGrants([ApiAccessScopeNames.Api, capability], forUser: false));
    }
}
