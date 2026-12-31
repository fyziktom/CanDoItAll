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

    public Task<Dictionary<Guid, string>> VoicePreferencesAsync(ConversationMembershipKey key, CancellationToken token) =>
        ReadAsync(async (db, listener) => {
            if (!await Active(db, listener).AnyAsync(member => member.ConversationId == key.ConversationId &&
                    member.Id == key.MembershipId && member.State == key.State, token)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            var speakers = CurrentMembers(db).Where(member => member.ConversationId == key.ConversationId &&
                member.State == ConversationMembership.Active).Select(member => member.UserId);
            return await db.Set<PrivateVoicePreference>().Where(row => row.ListenerId == listener && speakers.Contains(row.SpeakerId))
                .ToDictionaryAsync(row => row.SpeakerId, row => row.VoiceId, token);
        }, token);

    public Task SetVoicePreferenceAsync(ConversationMembershipKey key, Guid speaker, string? voiceId, CancellationToken token) =>
        ChangeAsync(key.ConversationId, token, async (db, _, _, listener) => {
            if (speaker == listener.UserId || !await Active(db, speaker).AnyAsync(member => member.ConversationId == key.ConversationId, token)) {
                throw new ConversationRejectedException(Unavailable, ConversationFailure.Unavailable);
            }
            if (voiceId is not null && (string.IsNullOrWhiteSpace(voiceId) || voiceId.Length > VoiceIdLimit || voiceId.Any(char.IsControl))) {
                throw new ConversationRejectedException("Choose a valid voice.");
            }
            var preferences = db.Set<PrivateVoicePreference>();
            var preference = await preferences.SingleOrDefaultAsync(row => row.ListenerId == listener.UserId && row.SpeakerId == speaker, token);
            if (voiceId is null) {
                if (preference is not null) {
                    preferences.Remove(preference);
                }
            } else if (preference is null) {
                preferences.Add(new() { ListenerId = listener.UserId, SpeakerId = speaker, VoiceId = voiceId });
            } else {
                preference.VoiceId = voiceId;
            }
        }, expected: key);
}
