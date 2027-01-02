using Bunit;
using CanDoItAll.Components.BaseLib;
using CanDoItAll.Infrastructure;
using CanDoItAll.Infrastructure.Configuration;
using CanDoItAll.Infrastructure.ControlPlane;
using CanDoItAll.Modules.Collaboration;
using CanDoItAll.Tests.Support;
using CanDoItAll.Web.Collaboration;
using CanDoItAll.Web.Components.Collaboration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace CanDoItAll.Tests.Components.Collaboration;

[Trait("Category", "HostPlatform")]
public sealed class ConversationSearchPolicyTests {
    [Fact]
    public async Task Save_and_reset_update_existing_readers_and_survive_restart_with_configured_limits() {
        await using var environment = CanDoItAllTestEnvironment.Create("search-settings");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            [$"{ConversationDefaults.SectionName}:TagSearch:LifetimeSeconds"] = "64",
            [$"{ConversationDefaults.SectionName}:TagSearch:MaxPages"] = "7"
        }).Build().GetSection(ConversationDefaults.SectionName).Get<ConversationDefaults>()!;
        var store = Open(environment, config);
        var initial = store.Current;
        Assert.Equal(64, initial.LifetimeSeconds);
        Assert.Equal(7, initial.MaxPages);
        await using var context = new BunitContext();
        context.Services.AddCanDoItAllBaseLib();
        context.Services.AddSingleton(new ConversationSearchAdministration(store, new Operator()));
        var panel = context.Render<ConversationSearchSettings>();
        const string reset = "[data-testid=conversation-search-reset]";
        Assert.True(panel.Find(reset).HasAttribute("disabled"));
        panel.Find("[data-testid=conversation-search-lifetime]").Change("35");
        panel.Find("[data-testid=conversation-search-pages]").Change("5");
        await panel.Find("form").SubmitAsync();
        Assert.Equal(new ConversationSearchPolicy { LifetimeSeconds = 35, MaxPages = 5 }, store.Current);
        Assert.Equal(store.Current, Open(environment, config).Current);
        Assert.False(panel.Find(reset).HasAttribute("disabled"));
        await panel.Find(reset).ClickAsync();
        Assert.Equal(initial, store.Current);
        Assert.NotSame(initial, store.Current);
        Assert.Equal(initial, Open(environment, config).Current);
        Assert.True(panel.Find(reset).HasAttribute("disabled"));
        Assert.Contains("restored", panel.Find("[role=status]").TextContent);
    }

    [Fact]
    public async Task Stale_edit_and_revocation_before_commit_preserve_the_last_saved_limits() {
        await using var environment = CanDoItAllTestEnvironment.Create("search-access");
        var store = Open(environment);
        var access = new Operator();
        var admin = new ConversationSearchAdministration(store, access);
        var original = await admin.ReadAsync(default);
        var edit = original.Effective with { MaxPages = 4 };
        var saved = await admin.SaveAsync(original, edit, default);
        Assert.NotNull(saved);
        Assert.Null(await admin.SaveAsync(original, null, default));
        access.RemainingChecks = 1;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.SaveAsync(saved, null, default));
        Assert.Same(saved.Effective, store.Current);
        Assert.Equal(edit, Open(environment).Current);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => admin.ReadAsync(default));
        var member = new ConversationSearchAdministration(store, new Operator { IsPersonal = false });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => member.SaveAsync(saved, null, default));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(301, 5)]
    [InlineData(90, 0)]
    [InlineData(30, 51)]
    public async Task Invalid_limits_cannot_overwrite_a_valid_configuration(int seconds, int pages) {
        await using var environment = CanDoItAllTestEnvironment.Create("search-validation");
        var store = Open(environment);
        var admin = new ConversationSearchAdministration(store, new Operator());
        var original = await admin.ReadAsync(default);
        var invalid = new ConversationSearchPolicy { LifetimeSeconds = seconds, MaxPages = pages };
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => admin.SaveAsync(original, invalid, default));
        Assert.Same(original.Effective, store.Current);
        Assert.Null(Open(environment).Snapshot.Override);
    }

    [Fact]
    public async Task Invalid_persisted_settings_are_not_silently_replaced_with_defaults() {
        await using var environment = CanDoItAllTestEnvironment.Create("search-file");
        var file = Path.Combine(environment.ControlPlaneRootPath, ConversationSearchPolicies.FileName);
        await File.WriteAllTextAsync(file, """{"version":1,"override":{"lifetimeSeconds":65}}""");
        Assert.Throws<InvalidDataException>(() => Open(environment));
    }

    private static ConversationSearchPolicies Open(CanDoItAllTestEnvironment environment, ConversationDefaults? config = null) {
        var paths = new PhysicalFileSystemPathPolicyFactory();
        var writer = new DurableFileWriter(paths);
        var control = new ControlPlanePathResolver(Options.Create(new ControlPlaneOptions { RootPath = environment.ControlPlaneRootPath }),
            environment.CreateHostEnvironment(nameof(ConversationSearchPolicyTests)), writer);
        return new(Options.Create(config ?? new ConversationDefaults()), control, writer, paths);
    }

    private sealed class Operator : IConversationAccounts {
        public bool IsPersonal { get; init; } = true;
        public int RemainingChecks { get; set; } = int.MaxValue;
        public Task<ConversationPerson> RequireCurrentAsync(CancellationToken token = default) => RemainingChecks-- > 0
            ? Task.FromResult(new ConversationPerson(Guid.NewGuid(), "Operator"))
            : throw new UnauthorizedAccessException();
        public Task<ConversationPerson?> FindAsync(Guid userId, CancellationToken token = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ConversationPerson>> SearchAsync(string query, CancellationToken token = default) => throw new NotSupportedException();
    }
}
