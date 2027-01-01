using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CanDoItAll.Modules.Collaboration;

internal sealed class PrivateVoicePreference {
    public Guid ListenerId { get; init; }
    public Guid SpeakerId { get; init; }
    public string VoiceId { get; set; } = string.Empty;
}

internal sealed class PrivateVoicePreferenceConfiguration : IEntityTypeConfiguration<PrivateVoicePreference> {
    public void Configure(EntityTypeBuilder<PrivateVoicePreference> builder) {
        builder.ToTable("Collaboration_VoicePreferences");
        builder.HasKey(row => new { row.ListenerId, row.SpeakerId });
        builder.Property(row => row.VoiceId).HasMaxLength(PrivateConversationService.VoiceIdLimit);
    }
}

public sealed partial class PrivateConversationService {
    public const int VoiceIdLimit = 128;

    private static Task<bool> CanDictateAsync(PrivateConversationDbContext db, Guid listener, ConversationMembershipKey key,
        CancellationToken token) =>
        Active(db, listener).AnyAsync(member => member.ConversationId == key.ConversationId &&
            member.Id == key.MembershipId && member.State == key.State, token);

    public Task<bool> CanDictateAsync(ConversationMembershipKey key, CancellationToken token) =>
        ReadAsync((db, listener) => CanDictateAsync(db, listener, key, token), token);

    public Task<Dictionary<Guid, string>> VoicePreferencesAsync(ConversationMembershipKey key, CancellationToken token) =>
        ReadAsync(async (db, listener) => {
            if (!await CanDictateAsync(db, listener, key, token)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            var speakers = CurrentMembers(db).Where(member => member.ConversationId == key.ConversationId &&
                member.State == ConversationMembership.Active).Select(member => member.UserId);
            return await db.Set<PrivateVoicePreference>().Where(row => row.ListenerId == listener && speakers.Contains(row.SpeakerId))
                .ToDictionaryAsync(row => row.SpeakerId, row => row.VoiceId, token);
        }, token);

    private static IQueryable<PrivateMembership> VoiceContacts(PrivateConversationDbContext db, Guid listener) =>
        from mine in Active(db, listener)
        join speaker in CurrentMembers(db) on mine.ConversationId equals speaker.ConversationId
        where speaker.UserId != listener && speaker.State == ConversationMembership.Active
        select speaker;

    public Task<(ConversationPerson[] People, Dictionary<Guid, string> Preferences, bool HasMore)> VoiceContactsAsync(
        Guid expectedListener, string query, int offset, CancellationToken token) =>
        ReadAsync(async (db, listener) => {
            if (listener != expectedListener) {
                throw new UnauthorizedAccessException();
            }
            if (offset < 0 || query.Length > CollaborationTextLimits.DisplayName) {
                throw new ConversationRejectedException("Check the name filter or reset the page.");
            }
            var filter = query.Trim().ToLowerInvariant();
            var contacts = VoiceContacts(db, listener)
                .GroupBy(member => member.UserId)
                .Select(group => new {
                    UserId = group.Key,
                    DisplayName = group.OrderByDescending(member => member.AcceptedAtUtc).ThenBy(member => member.Id)
                        .Select(member => member.DisplayName).First()
                });
            if (filter.Length > 0) {
                contacts = contacts.Where(contact => contact.DisplayName.ToLower().Contains(filter));
            }
            var page = await contacts.OrderBy(contact => contact.DisplayName).ThenBy(contact => contact.UserId)
                .Skip(offset).Take(PageSize + 1)
                .Select(contact => new ConversationPerson(contact.UserId, contact.DisplayName)).ToArrayAsync(token);
            var people = page.Take(PageSize).ToArray();
            var ids = people.Select(person => person.UserId).ToArray();
            var preferences = await db.Set<PrivateVoicePreference>().Where(row => row.ListenerId == listener && ids.Contains(row.SpeakerId))
                .ToDictionaryAsync(row => row.SpeakerId, row => row.VoiceId, token);
            return (people, preferences, page.Length > PageSize);
        }, token);

    public async Task SetContactVoiceAsync(Guid expectedListener, Guid speaker, string? voiceId, CancellationToken token) {
        var actor = await ActorAsync(token);
        if (actor.UserId != expectedListener) {
            throw new UnauthorizedAccessException();
        }
        await MutateAsync(actor, [$"private-voice:{expectedListener:D}:{speaker:D}"], async db => {
            if (!await VoiceContacts(db, actor.UserId).AnyAsync(person => person.UserId == speaker, token)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            await SaveVoiceAsync(db, actor.UserId, speaker, voiceId, token);
            return speaker;
        }, token);
    }

    public Task SetVoicePreferenceAsync(ConversationMembershipKey key, Guid speaker, string? voiceId, CancellationToken token) =>
        ChangeAsync(key.ConversationId, token, async (db, _, _, listener) => {
            if (speaker == listener.UserId || !await Active(db, speaker).AnyAsync(member => member.ConversationId == key.ConversationId, token)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            await SaveVoiceAsync(db, listener.UserId, speaker, voiceId, token);
        }, expected: key);

    private static async Task SaveVoiceAsync(PrivateConversationDbContext db, Guid listener, Guid speaker,
        string? voiceId, CancellationToken token) {
        if (voiceId is not null && (string.IsNullOrWhiteSpace(voiceId) || voiceId.Length > VoiceIdLimit || voiceId.Any(char.IsControl))) {
            throw new ConversationRejectedException("Choose a valid voice.");
        }
        var preferences = db.Set<PrivateVoicePreference>();
        var preference = await preferences.SingleOrDefaultAsync(row => row.ListenerId == listener && row.SpeakerId == speaker, token);
        if (voiceId is null) {
            if (preference is not null) {
                preferences.Remove(preference);
            }
        } else if (preference is null) {
            preferences.Add(new() { ListenerId = listener, SpeakerId = speaker, VoiceId = voiceId });
        } else {
            preference.VoiceId = voiceId;
        }
    }
}
