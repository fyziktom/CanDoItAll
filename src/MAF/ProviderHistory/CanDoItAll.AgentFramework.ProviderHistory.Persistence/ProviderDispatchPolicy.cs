using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Configuration;

namespace CanDoItAll.AgentFramework.ProviderHistory.Persistence;

internal sealed class ProviderDispatchPolicy {
    private const string Section = "ProviderDispatch";
    private readonly Dictionary<Guid, ProviderSharedResource> profiles = [];
    private readonly Dictionary<Guid, ProviderSpendingLimit> budgets = [];
    public string Hash { get; }
    public bool Shared => profiles.Count != 0;

    public ProviderDispatchPolicy(IConfiguration? configuration) {
        var settings = configuration?.GetSection(Section).Get<Settings>(options => options.ErrorOnUnknownConfiguration = true);
        if (settings is null) {
            Hash = string.Empty;
            return;
        }
        if (settings.Shared != (settings.Resources.Length > 0)) {
            throw new ProviderReservationRejectedException();
        }
        var ids = new HashSet<Guid>();
        foreach (var item in settings.Resources) {
            if (item.Id == Guid.Empty || !ids.Add(item.Id) || item.ProviderIds.Length == 0 ||
                item.Capacity is < 1 or > 1024 || item.PerAccount < 0 || item.PerAccount > item.Capacity ||
                item.MaximumBillableTokens is <= 0) {
                throw new ProviderReservationRejectedException();
            }
            if (item.Budget is { } budget) {
                if (budget.Id == Guid.Empty || budget.Limit < 0 || budget.Currency is not { Length: 3 } ||
                    !budget.Currency.All(char.IsAsciiLetterUpper) || budgets.TryGetValue(budget.Id, out var known) && known != budget) {
                    throw new ProviderReservationRejectedException();
                }
                budgets[budget.Id] = budget;
            }
            var resource = new ProviderSharedResource(item.Id, item.Capacity, item.PerAccount,
                item.Budget, item.MaximumBillableTokens);
            foreach (var id in item.ProviderIds) {
                if (id == Guid.Empty || !profiles.TryAdd(id, resource)) {
                    throw new ProviderReservationRejectedException();
                }
            }
        }
        Hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(profiles.OrderBy(item => item.Key))));
    }

    public ProviderSharedResource? Resolve(Guid providerId) => !Shared ? null :
        profiles.TryGetValue(providerId, out var resource) ? resource : throw new ProviderReservationRejectedException();

    public ProviderSpendingLimit Budget(Guid id) =>
        budgets.TryGetValue(id, out var limit) ? limit : throw new ProviderReservationRejectedException();

    private sealed class Settings {
        public bool Shared { get; set; }
        public Resource[] Resources { get; set; } = [];
    }

    private sealed class Resource {
        public Guid Id { get; set; }
        public Guid[] ProviderIds { get; set; } = [];
        public int Capacity { get; set; }
        public int PerAccount { get; set; }
        public int? MaximumBillableTokens { get; set; }
        public ProviderSpendingLimit? Budget { get; set; }
    }
}
