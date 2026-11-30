using CanDoItAll.Installer.Contracts;
using CanDoItAll.Installer.Core;
using CanDoItAll.Installer.Ui;
using Xunit;

namespace CanDoItAll.Installer.Ui.Tests;

public sealed class StarterSelectionTests {
    [Theory]
    [InlineData(InstallerAction.Install, true)]
    [InlineData(InstallerAction.Install, false)]
    [InlineData(InstallerAction.Configure, true)]
    [InlineData(InstallerAction.Configure, false)]
    public void Empty_workspace_can_defer_ai_but_selected_templates_require_an_observed_model(InstallerAction action, bool preview) {
        var draft = new WizardDraft { Action = action, InstanceRoot = Path.GetTempPath() };
        var operation = Guid.NewGuid();
        var empty = draft.CreateRequest(preview, operation).Onboarding!;
        Assert.Empty(empty.TeamKeys);
        Assert.Null(empty.Provider);
        draft.TeamKeys.Add("dotnet-delivery");
        var missing = Assert.Throws<InvalidDataException>(() => draft.CreateRequest(preview, operation));
        Assert.Contains("Select OpenAI or Ollama", missing.Message, StringComparison.Ordinal);
        foreach (var kind in Enum.GetValues<ProductProviderKind>()) {
            draft.SelectProvider(kind);
            draft.Model = "unobserved";
            Assert.Throws<ArgumentException>(() => draft.CreateRequest(preview, operation));
        }
    }
}
