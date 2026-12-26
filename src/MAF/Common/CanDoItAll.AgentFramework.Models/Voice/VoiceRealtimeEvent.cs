using System.ComponentModel;

namespace CanDoItAll.AgentFramework.Models;

[Description("One JSON line of live transcription. Only a final event commits the transcript. Treat a missing terminal event as failure.")]
public sealed record VoiceRealtimeEvent(
    [property: Description("Event kind: partial replaces the preview, final supplies the complete text, error discards the preview.")] string Type,
    [property: Description("Current preview or final transcript. Absent on errors.")] string? Text = null,
    [property: Description("Model ID on successful completion. Shared calls return the opaque published ID.")] string? Model = null,
    [property: Description("HTTP-equivalent failure status on an error event.")] int? Status = null) {
    public const string ContentType = "application/x-ndjson";
    public const string Partial = "partial";
    public const string Final = "final";
    public const string Error = "error";
}
