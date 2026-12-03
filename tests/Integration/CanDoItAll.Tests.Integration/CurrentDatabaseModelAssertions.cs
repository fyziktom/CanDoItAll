using CanDoItAll.Modules.AgentFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CanDoItAll.Tests.Integration;

internal static class CurrentDatabaseModelAssertions {
    internal const int WorkflowEntityCount = 18;

    internal static void Canonical(IModel model) {
        Assert.Equal(188, model.GetEntityTypes().Count());
        var review = Assert.Single(model.GetEntityTypes(), entity => entity.GetTableName() == "process_staffing_reviews");
        Assert.Equal("IntentId", Assert.Single(review.FindPrimaryKey()!.Properties).Name);
        Assert.Equal("Workspace_RemoteTemplatePublications", model.FindEntityType(typeof(RemoteTemplatePublication))?.GetTableName());
    }
}
