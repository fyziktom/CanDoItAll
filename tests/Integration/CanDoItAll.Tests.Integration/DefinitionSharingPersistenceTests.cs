using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.RemoteInstances;
using CanDoItAll.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CanDoItAll.Tests.Integration;

public sealed class DefinitionSharingPersistenceTests {
    private const RemoteTemplateKind Chat = RemoteTemplateKind.SimpleChat;

    [Fact]
    public async Task Concurrent_editors_preserve_the_accepted_settings_and_legacy_template_writes_preserve_api_access() {
        await using var application = await TestApplication.CreateAsync();
        await using var scope = application.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<RemoteTemplatePublicationStore>();
        var id = Guid.NewGuid();
        var original = DefinitionSharingSettings.Default;
        var onlyTemplate = new DefinitionSharingSettings(false, true);
        await store.SetSharingAsync(Chat, id, original, onlyTemplate, null, default);
        var accepted = onlyTemplate with { ApiAvailable = true };

        await Assert.ThrowsAsync<RemoteInstanceReadException>(() => store.SetSharingAsync(Chat, id, onlyTemplate, original,
            ct => new ValueTask(store.SetSharingAsync(Chat, id, onlyTemplate, accepted, null, ct)), default));
        Assert.Equal(accepted, await store.GetSharingAsync(Chat, id, default));
        await store.SetSharingAsync(Chat, id, accepted, onlyTemplate, null, default);
        await store.SetAsync(Chat, id, false, default);
        Assert.Equal(new DefinitionSharingSettings(false, false), await store.GetSharingAsync(Chat, id, default));
        await store.SetAsync(Chat, id, true, default);
        Assert.Equal(onlyTemplate, await store.GetSharingAsync(Chat, id, default));
    }
}
