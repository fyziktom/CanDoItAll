namespace CanDoItAll.AgentFramework.Models;

public sealed record SharedMediaRoute(string Revision, IReadOnlyList<string> Models, bool AllowsLegacyImages) {
    public const string Route = "/api/shared-providers/v2";
    public const string Decisions = "/decisions";
    public DecisionProtocol? DecisionProtocol { get; init; }
    public const string RealtimeSpeech = "/audio/realtime-speech";
    public const string RealtimeTranscriptions = "/audio/realtime-transcriptions";
    public const string LanguageHeader = "CanDoItAll-Voice-Language";
    public const string ModelHeader = "CanDoItAll-Shared-Model";
    public const string RevisionHeader = "CanDoItAll-Shared-Revision";
}
