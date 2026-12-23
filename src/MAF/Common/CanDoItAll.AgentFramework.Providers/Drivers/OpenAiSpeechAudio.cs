using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Text;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Providers;

internal static class OpenAiSpeechAudio {
    public static string RequestFormat(string format) {
        var requested = string.IsNullOrWhiteSpace(format) ? AgentVoiceDefaults.ResponseFormat : format.Trim().ToLowerInvariant();
        return AgentVoiceDefaults.ResponseFormats.Contains(requested, StringComparer.Ordinal)
            ? requested
            : throw new InvalidOperationException("Unsupported OpenAI speech format.");
    }

    public static ProviderTextToSpeechResult ForPlayback(ProviderTextToSpeechRequest request, string format,
        HttpContentHeaders headers, byte[] bytes) {
        var media = headers.ContentType?.MediaType?.ToLowerInvariant();
        if (bytes.Length == 0 || headers.NonValidated.TryGetValues("Content-Type", out var values) &&
            (values.Count != 1 || media is null)) {
            throw InvalidAudio();
        }

        var binary = media is null or "application/octet-stream";
        var contentType = format switch {
            "mp3" when (binary || media is "audio/mpeg" or "audio/mp3") && IsMp3(bytes) => "audio/mpeg",
            "wav" when (binary || media is "audio/wav" or "audio/x-wav" or "audio/wave") && IsWave(bytes) => "audio/wav",
            "flac" when (binary || media is "audio/flac" or "audio/x-flac") && IsFlac(bytes) => "audio/flac",
            "opus" when (binary || media is "audio/ogg" or "audio/opus") && IsOggOpus(bytes) => "audio/ogg; codecs=opus",
            "aac" when (binary || media is "audio/aac" or "audio/x-aac") && IsAdts(bytes) => "audio/aac",
            "pcm" when (binary || media is "audio/pcm" or "audio/x-pcm") && IsRawPcm(bytes) => "audio/wav",
            _ => throw InvalidAudio()
        };
        return new(request.Model, request.VoiceId, format, contentType, format == "pcm" ? WrapPcmAsWav(bytes) : bytes);
    }

    private static InvalidOperationException InvalidAudio() =>
        new("OpenAI speech returned an invalid audio payload or an incompatible media type.");

    private static bool IsMp3(ReadOnlySpan<byte> bytes) {
        if (bytes.Length >= 10 && bytes.StartsWith("ID3"u8)) {
            var tagLength = 0;
            foreach (var part in bytes[6..10]) {
                if (part > 127) {
                    return false;
                }
                tagLength = tagLength * 128 + part;
            }
            var start = 10 + tagLength + (bytes[3] == 4 && (bytes[5] & 0x10) != 0 ? 10 : 0);
            if (start >= bytes.Length) {
                return false;
            }
            bytes = bytes[start..];
        }
        return bytes.Length > 4 && bytes[0] == 0xff && (bytes[1] & 0xe6) == 0xe2 &&
            (bytes[1] & 0x18) != 8 && (bytes[2] >> 4) is > 0 and < 15 && (bytes[2] & 12) != 12;
    }

    private static bool IsOggOpus(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 47 && bytes.StartsWith("OggS"u8) && bytes[4] == 0 && bytes[26] != 0 &&
        bytes.Length >= 27 + bytes[26] + 19 && bytes[(27 + bytes[26])..].StartsWith("OpusHead"u8);

    private static bool IsAdts(ReadOnlySpan<byte> bytes) {
        if (bytes.Length <= 7 || bytes[0] != 0xff || (bytes[1] & 0xf6) != 0xf0) {
            return false;
        }
        var length = ((bytes[3] & 3) << 11) | (bytes[4] << 3) | (bytes[5] >> 5);
        return length > 7 && length <= bytes.Length;
    }

    private static bool IsFlac(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 42 && bytes.StartsWith("fLaC"u8) && (BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]) & 0x7fffffff) == 34;

    private static bool IsWave(ReadOnlySpan<byte> bytes) {
        if (bytes.Length <= 44 || !bytes.StartsWith("RIFF"u8) || !bytes[8..].StartsWith("WAVE"u8)) {
            return false;
        }
        var size = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        if (size != uint.MaxValue && size != bytes.Length - 8) {
            return false;
        }
        var chunks = bytes[12..];
        var hasFormat = false;
        while (chunks.Length >= 8) {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(chunks[4..]);
            if (chunks.StartsWith("data"u8)) {
                return hasFormat && length != 0 && chunks.Length > 8 &&
                    (length <= chunks.Length - 8 || length == uint.MaxValue && size == uint.MaxValue);
            }
            if (length > chunks.Length - 8) {
                return false;
            }
            hasFormat |= chunks.StartsWith("fmt "u8) && length >= 16;
            var next = 8 + (int)length + (int)(length & 1);
            if (next > chunks.Length) {
                return false;
            }
            chunks = chunks[next..];
        }
        return false;
    }

    private static bool IsRawPcm(ReadOnlySpan<byte> bytes) {
        if ((bytes.Length & 1) != 0 || IsWave(bytes) || IsOggOpus(bytes) || IsFlac(bytes) || IsMp3(bytes) || IsAdts(bytes)) {
            return false;
        }
        var start = bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;
        start = start.TrimStart(" \r\n\t"u8);
        return start.IsEmpty || start[0] is not ((byte)'{' or (byte)'[' or (byte)'<') || start.Contains((byte)0);
    }

    private static byte[] WrapPcmAsWav(byte[] pcmBytes) {
        const short channelCount = 1;
        const int sampleRate = 24000;
        const short bitsPerSample = 16;
        const short audioFormatPcm = 1;
        const int headerLength = 44;

        var wavBytes = new byte[headerLength + pcmBytes.Length];
        "RIFF"u8.CopyTo(wavBytes.AsSpan(0));
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(4, 4), 36 + pcmBytes.Length);
        "WAVE"u8.CopyTo(wavBytes.AsSpan(8));
        "fmt "u8.CopyTo(wavBytes.AsSpan(12));
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(16, 4), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(20, 2), audioFormatPcm);
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(22, 2), channelCount);
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(24, 4), sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(28, 4), sampleRate * channelCount * bitsPerSample / 8);
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(32, 2), (short)(channelCount * bitsPerSample / 8));
        BinaryPrimitives.WriteInt16LittleEndian(wavBytes.AsSpan(34, 2), bitsPerSample);
        "data"u8.CopyTo(wavBytes.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wavBytes.AsSpan(40, 4), pcmBytes.Length);
        Buffer.BlockCopy(pcmBytes, 0, wavBytes, headerLength, pcmBytes.Length);
        return wavBytes;
    }
}
