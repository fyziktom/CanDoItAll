using CanDoItAll.AgentFramework.ProviderHistory;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Models;

public static class PromptCredentialMapping {
    public static PromptCredential? ToPromptCredential(this HistoryCaller? caller) =>
        caller is { Kind: HistoryAuthenticationKind.ManagedCredential, CredentialId: { } id } && id.Value != Guid.Empty
            ? new PromptCredential(id.Value)
            : null;
}
