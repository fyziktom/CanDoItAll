using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Collaboration.UI;

public sealed record ConversationDisplay(bool ShowCounts = true, bool ShowTimes = true, bool ShowSpeakers = true);
public sealed record ConversationSettingsSlot(Guid Listener, EventCallback<ConversationDisplay> Changed, EventCallback VoiceSaved);
