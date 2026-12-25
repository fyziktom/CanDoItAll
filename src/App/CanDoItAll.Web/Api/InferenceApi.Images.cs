using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using CanDoItAll.AgentFramework.Core;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.ProviderHistory;
using Op = CanDoItAll.AgentFramework.Models.AgentProviderOperationKind;

namespace CanDoItAll.Web.Api;

internal static partial class InferenceApi {
    [Description("Response from the selected vision model.")]
    internal sealed record AnalysisResult(
        [property: Description("Model identifier used to analyze the supplied images.")] string Model,
        [property: Description("Text returned by the vision model.")] string Analysis);

    [Description("Image analysis or edit request with uploaded source images.")]
    private sealed record ImageEdit(
        [property: Description("Exact model ID.")] string Model,
        [property: Description("Instructions for editing the source.")] string Prompt,
        [property: Description("Source PNG, JPEG or WebP files, up to 16 MiB total.")] IFormFile[] Image);

    [Description("Request one generated image. The operation may incur a provider charge.")]
    private sealed record ImageBody(
        [property: Description("Exact model ID.")] string Model,
        [property: Description("Image prompt, at most 32000 characters.")] string Prompt,
        [property: Description("Image dimensions supported by the selected provider.")] string Size = "1024x1024",
        [property: Description("Quality supported by the selected model.")] string Quality = "auto",
        [property: JsonPropertyName("output_format"), Description("png, jpeg or webp.")] string Format = "png",
        [property: JsonPropertyName("output_compression"), Description("JPEG or WebP compression from 0 to 100.")] int? Compression = null,
        [property: Description("Only one image per request is supported.")] int N = 1);

    [Description("One generated image.")]
    internal sealed record ImageData([property: JsonPropertyName("b64_json"), Description("Base64-encoded image bytes.")] string Content);
    [Description("Images generated for this request.")]
    internal sealed record ImageResult([property: Description("Generated images in the requested output format.")] ImageData[] Data);

    private static readonly JsonSerializerOptions ImageJson = new(JsonSerializerDefaults.Web) {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static async Task<IResult> InvokeImageAsync(HttpContext context, ProviderProfile provider, Op operation,
        Func<string, CancellationToken, Task<VoiceTarget>> resolve, CancellationToken token) {
        var request = context.Request;
        var edit = operation is Op.EditImage or Op.AnalyzeImage;
        if (!edit && operation != Op.GenerateImage) {
            return Results.BadRequest();
        }
        if (request.ContentLength is <= 0 || request.ContentLength > (edit ? 17 * 1024 * 1024 : 256 * 1024)) {
            return Results.StatusCode(413);
        }
        var sources = new List<AgentImageGenerationSource>();
        ImageBody? body;
        if (edit) {
            if (!request.HasFormContentType) {
                return Results.StatusCode(415);
            }
            var form = await request.ReadFormAsync(token);
            if (form.Files.Count is < 1 or > 8 || form.Files.Sum(file => file.Length) > 16 * 1024 * 1024 ||
                form.Any(pair => pair.Value.Count != 1 || pair.Key is not ("model" or "prompt" or "output_format" or "size" or "quality" or "output_compression" or "n"))) {
                return Results.BadRequest();
            }
            string Field(string key, string defaultValue = "") => form.TryGetValue(key, out var value) ? value.ToString() : defaultValue;
            body = new(Field("model"), Field("prompt"), Field("size", "1024x1024"), Field("quality", "auto"), Field("output_format", "png"),
                form.ContainsKey("output_compression") ? int.Parse(Field("output_compression"), System.Globalization.NumberStyles.None) : null,
                Field("n", "1") == "1" ? 1 : 0);
            foreach (var file in form.Files) {
                if (file.Name is not ("image" or "image[]") || file.Length < 12) {
                    return Results.BadRequest();
                }
                var bytes = new byte[checked((int)file.Length)];
                await using var content = file.OpenReadStream();
                await content.ReadExactlyAsync(bytes, token);
                var extension = file.ContentType switch {
                    "image/png" when bytes.AsSpan().StartsWith(new byte[] {137, 80, 78, 71, 13, 10, 26, 10}) => "png",
                    "image/jpeg" when bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255 => "jpeg",
                    "image/webp" when bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) && bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8) => "webp",
                    _ => null
                };
                if (extension is null) {
                    return Results.BadRequest();
                }
                sources.Add(new($"source-{sources.Count}.{extension}", file.ContentType, bytes, "Uploaded image"));
            }
        } else {
            if (!request.HasJsonContentType()) {
                return Results.StatusCode(415);
            }
            body = await request.ReadFromJsonAsync<ImageBody>(ImageJson, token);
        }
        if (body is null || !DecisionModelPolicy.ValidModel(body.Model) || string.IsNullOrWhiteSpace(body.Prompt) ||
            body.Prompt.Length > 32000 || body.Size is not { Length: > 0 and <= 32 } || body.Quality is not { Length: > 0 and <= 32 } ||
            body.N != 1 || body.Compression is < 0 or > 100 || body.Compression is not null && body.Format == "png" ||
            body.Format is not ("png" or "jpeg" or "webp")) {
            return Results.BadRequest();
        }
        var initial = await resolve(body.Model, token);
        var (target, rejection) = await InspectMediaAsync(context, initial, body.Prompt, sources.Count > 0, token);
        if (rejection is not null) {
            return rejection;
        }
        var format = body.Format switch {
            "png" => AgentGeneratedImageFormat.Png,
            "jpeg" => AgentGeneratedImageFormat.Jpeg,
            _ => AgentGeneratedImageFormat.Webp
        };
        var history = HistoryInvocationContext.Create(caller: ProviderHistoryRequestContext.Caller(context), currentTurn: new(body.Prompt, 0));
        if (operation == Op.AnalyzeImage) {
            var analysis = context.RequestServices.GetRequiredService<IAgentImageAnalysisService>();
            var response = await analysis.AnalyzeAsync(new(provider, target.Model, body.Prompt,
                sources.Select(item => new AgentImageAnalysisSource(item.Name, item.ContentType, item.Bytes)).ToArray()) {
                History = history, RevalidateAsync = target.Revalidate
            }, token);
            await target.Revalidate(token);
            context.RequestServices.GetRequiredService<IInferenceAvailability>().ObserveSuccess(provider, operation, target.Model);
            return Results.Ok(new AnalysisResult(target.Model, response.Analysis));
        }
        var service = context.RequestServices.GetRequiredService<IAgentImageGenerationService>();
        await target.Revalidate(token);
        var result = await service.GenerateAsync(new(provider, target.Model, body.Prompt, body.Size, body.Quality, format, sources) {
            OutputCompression = body.Compression, History = history, RevalidateAsync = target.Revalidate
        }, token);
        await target.Revalidate(token);
        context.RequestServices.GetRequiredService<IInferenceAvailability>().ObserveSuccess(provider, operation, target.Model);
        return Results.Ok(new ImageResult(result.Images.Select(image => new ImageData(Convert.ToBase64String(image.Bytes))).ToArray()));
    }
}
