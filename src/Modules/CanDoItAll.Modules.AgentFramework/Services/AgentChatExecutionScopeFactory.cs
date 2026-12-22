using CanDoItAll.AgentFramework.Core;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Modules.AgentFramework;

public record AgentChatAdmission(AgentChatOwnerId Owner);

public interface IAgentChatAdmissionProvider : IAgentChatOwnerProvider {
    ValueTask<AgentChatAdmission> AdmitAsync(CancellationToken cancellationToken);
}

public sealed class AgentChatAdmissionContext {
    public AgentChatAdmission? Current { get; internal set; }
}

public interface IAgentChatExecutionScope : IAsyncDisposable {
    IAgentChatOperationExecutor Executor { get; }
    AgentChatAdmissionContext Admission { get; }
}

public interface IAgentChatExecutionScopeFactory {
    ValueTask<IAgentChatExecutionScope> CreateAsync();
}

public sealed class AgentChatExecutionScopeFactory(IServiceScopeFactory scopes) : IAgentChatExecutionScopeFactory {
    public async ValueTask<IAgentChatExecutionScope> CreateAsync() {
        var scope = scopes.CreateAsyncScope();
        try {
            return new AgentChatExecutionScope(scope, scope.ServiceProvider.GetRequiredService<IAgentChatOperationExecutor>(),
                scope.ServiceProvider.GetRequiredService<AgentChatAdmissionContext>());
        } catch (Exception failure) {
            try {
                await scope.DisposeAsync().ConfigureAwait(false);
            } catch (Exception cleanup) {
                throw new AggregateException("Agent execution scope construction and cleanup failed.", failure, cleanup);
            }
            throw;
        }
    }
}

internal sealed class AgentChatExecutionScope(AsyncServiceScope scope, IAgentChatOperationExecutor executor,
    AgentChatAdmissionContext admission) : IAgentChatExecutionScope {
    public IAgentChatOperationExecutor Executor { get; } = executor;
    public AgentChatAdmissionContext Admission { get; } = admission;

    public ValueTask DisposeAsync() => scope.DisposeAsync();
}
