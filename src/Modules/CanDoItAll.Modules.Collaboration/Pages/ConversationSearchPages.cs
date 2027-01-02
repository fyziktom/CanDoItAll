using CanDoItAll.Collaboration.UI;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Cryptography;

namespace CanDoItAll.Modules.Collaboration.Pages;

public sealed record ConversationSearchScope(IDataProtectionProvider Protection);

internal sealed class ConversationSearchPages(IPrivateConversations owner, IDataProtectionProvider protection,
    IConversationSearchPolicy? settings, TimeProvider clock) {
    private readonly record struct Key(Guid Actor, string Tags, ConversationTagMatch Match, ConversationResultTab Tab, int Offset);
    private sealed record Entry(Page Page, long Created, long LastUsed);
    internal sealed record Page(ConversationHitPage? Messages, ConversationChatHitPage? Chats, Guid Position) {
        public IReadOnlyList<Guid> Memberships => Messages?.MembershipIds ?? Chats!.MembershipIds;
        public bool HasProof => !Memberships.Contains(Guid.Empty) && Memberships.Distinct().Count() == Memberships.Count &&
            Memberships.Count == (Messages is { } messages
            ? messages.Hits.Select(hit => hit.ConversationId).Distinct().Count() : Chats!.Hits.Count);
    }

    private readonly Dictionary<Key, Entry> pages = [];
    private ConversationSearchPolicy policy = settings?.Current ?? new();
    private const char Separator = '\n';
    public int Capacity => policy.MaxPages;

    private IDataProtector For(Guid actor) =>
        protection.CreateProtector("CanDoItAll.Collaboration.TagFilter.v1", actor.ToString("N"));

    public string Protect(Guid actor, IReadOnlyList<string> tags) =>
        For(actor).Protect(string.Join(Separator, tags));

    public string[]? Restore(Guid actor, string filter) {
        try {
            var tags = For(actor).Unprotect(filter).Split(Separator);
            return tags.Length is >= 1 and <= ConversationLimits.TagBatch &&
                tags.All(tag => tag.Length is >= 1 and <= ConversationLimits.Tag && !tag.Any(char.IsControl)) ? tags : null;
        } catch (CryptographicException) {
            return null;
        }
    }

    public void Clear() => pages.Clear();

    public async Task<Page> ReadAsync(Guid actor, IReadOnlyList<string> tags, ConversationTagMatch match,
        ConversationResultTab tab, int offset, CancellationToken token) {
        if (settings?.Current is { } current && !ReferenceEquals(current, policy)) {
            policy = current;
            Clear();
        }
        var labels = string.Join(Separator, tags.Select(tag => tag.ToUpperInvariant()).Order(StringComparer.Ordinal));
        var key = new Key(actor, labels, match, tab, offset);
        pages.TryGetValue(key, out var saved);
        if (saved is not null && clock.GetElapsedTime(saved.Created) < TimeSpan.FromSeconds(policy.LifetimeSeconds)) {
            var allowed = await owner.CanReadSearchPageAsync(saved.Page.Memberships, token);
            token.ThrowIfCancellationRequested();
            if (allowed && clock.GetElapsedTime(saved.Created) < TimeSpan.FromSeconds(policy.LifetimeSeconds)) {
                pages[key] = saved with { LastUsed = clock.GetTimestamp() };
                return saved.Page;
            }
            Clear();
        }

        var position = saved?.Page.Position ?? Guid.NewGuid();
        var page = tab switch {
            ConversationResultTab.Messages => new Page(await owner.SearchTagsPageAsync(tags, match, offset, token), null, position),
            ConversationResultTab.Chats => new Page(null, await owner.SearchTaggedChatsPageAsync(tags, match, offset, token), position),
            _ => throw new ArgumentOutOfRangeException(nameof(tab))
        };
        token.ThrowIfCancellationRequested();
        if (!page.HasProof) {
            throw new InvalidOperationException("A private search page is missing membership information.");
        }
        if (pages.Count >= policy.MaxPages && !pages.ContainsKey(key)) {
            pages.Remove(pages.MinBy(pair => pair.Value.LastUsed).Key);
        }
        var now = clock.GetTimestamp();
        pages[key] = new(page, now, now);
        return page;
    }
}
