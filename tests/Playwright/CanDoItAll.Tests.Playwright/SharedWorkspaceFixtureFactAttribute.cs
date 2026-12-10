namespace CanDoItAll.Tests.Playwright;

internal sealed class SharedWorkspaceFixtureFactAttribute : FactAttribute {
    internal const string Keycloak = "CANDOITALL_TESTS_KEYCLOAK";
    internal const string PlaywrightMcp = "CANDOITALL_TESTS_PLAYWRIGHT_MCP_CLI";
    internal const string LiveModel = "CANDOITALL_TESTS_SHARED_LIVE_MODEL";

    public SharedWorkspaceFixtureFactAttribute(string variable, string? requiredValue = null) {
        var value = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(value) || requiredValue is not null && value != requiredValue) {
            Skip = requiredValue is null ? $"Set {variable} to run this fixture." : $"Set {variable}={requiredValue} to run this fixture.";
        }
    }
}
