using CanDoItAll.Modules.Collaboration;
using Microsoft.AspNetCore.Components;

namespace CanDoItAll.Collaboration.UI;

public sealed record ConversationTagTools(int DefaultCount, RenderFragment<ConversationTagSelection> Assistant);

public sealed record ConversationTagSelection(ConversationMembershipKey Membership, ConversationEntry Last, int Count,
    bool Disabled, EventCallback<string> Apply, EventCallback<bool> BusyChanged);
