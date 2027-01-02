namespace CanDoItAll.Modules.Collaboration;

public sealed record ConversationSearchPolicy {
    public const int DefaultLifetimeSeconds = 90;
    public const int DefaultMaxPages = 12;
    public const int MinimumLifetimeSeconds = 1;
    public const int MaximumLifetimeSeconds = 300;
    public const int MinimumPages = 1;
    public const int MaximumPages = 50;

    public int LifetimeSeconds { get; init; } = DefaultLifetimeSeconds;
    public int MaxPages { get; init; } = DefaultMaxPages;

    public bool IsValid => LifetimeSeconds is >= MinimumLifetimeSeconds and <= MaximumLifetimeSeconds &&
        MaxPages is >= MinimumPages and <= MaximumPages;
}

public interface IConversationSearchPolicy {
    ConversationSearchPolicy Current { get; }
}
