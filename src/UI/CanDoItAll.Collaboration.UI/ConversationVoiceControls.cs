using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Collaboration.UI;

public sealed record ConversationVoiceControls(Guid ComposerId, bool Busy, bool Active, bool Recording,
    Guid? Reading, string? Status, string? PartialText, EventCallback<ConversationEntry?> Begin,
    EventCallback Finish, EventCallback Cancel);
