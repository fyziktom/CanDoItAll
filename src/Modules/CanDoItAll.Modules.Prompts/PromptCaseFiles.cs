using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CanDoItAll.Modules.Prompts;

public static class PromptCaseFiles {
    private const int MaximumPixels = 16_777_216;

    public static PromptCaseAttachment Prepare(PromptCaseAttachment attachment) {
        if (attachment.Data is not { Length: > 0 and <= PromptTestSuiteLimits.MaximumFileBytes }) {
            throw Invalid("Choose a nonempty file up to 1 MiB.");
        }
        var data = attachment.Data.ToArray();
        var valid = attachment.MediaType switch {
            "image/png" => ValidPng(data),
            "image/jpeg" => ValidJpeg(data),
            "text/plain" => ValidText(data),
            _ => false
        };
        if (!valid) {
            throw Invalid("Choose a PNG or JPEG image up to 16 megapixels, or plain UTF-8 text.");
        }
        var digest = Convert.ToHexStringLower(SHA256.HashData(data));
        if (attachment.Sha256 is { } expected && digest != expected) {
            throw Invalid("The attachment content does not match its digest.");
        }
        return attachment with { Data = data, Sha256 = digest };
    }

    private static bool ValidText(ReadOnlySpan<byte> data) {
        try {
            return !data.Contains((byte)0) && new UTF8Encoding(false, true).GetCharCount(data) > 0;
        } catch (DecoderFallbackException) {
            return false;
        }
    }

    private static bool ValidPng(ReadOnlySpan<byte> data) {
        if (data.Length < 57 || data[0] != 0x89 || !data[1..].StartsWith("PNG"u8) ||
            !data[4..].StartsWith("\r\n\x1a\n"u8) || BinaryPrimitives.ReadUInt32BigEndian(data[8..]) != 13 ||
            !data[12..].StartsWith("IHDR"u8) ||
            !Dimensions(BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]))) {
            return false;
        }
        var imageData = false;
        for (var chunk = data[33..]; chunk.Length >= 12;) {
            var size = BinaryPrimitives.ReadInt32BigEndian(chunk);
            if (size < 0 || size > chunk.Length - 12) {
                return false;
            }
            var type = chunk.Slice(4, 4);
            if (type.SequenceEqual("IEND"u8)) {
                return imageData && size == 0 && chunk.Length == 12;
            }
            imageData |= size > 0 && type.SequenceEqual("IDAT"u8);
            chunk = chunk[(12 + size)..];
        }
        return false;
    }

    private static bool ValidJpeg(ReadOnlySpan<byte> data) {
        if (data.Length < 20 || data[0] != 0xff || data[1] != 0xd8 || data[^2] != 0xff || data[^1] != 0xd9) {
            return false;
        }
        var hasFrame = false;
        for (var segment = data[2..]; segment.Length >= 4;) {
            if (segment[0] != 0xff) {
                return false;
            }
            if (segment[1] == 0xff) {
                segment = segment[1..];
                continue;
            }
            var size = BinaryPrimitives.ReadUInt16BigEndian(segment[2..]);
            if (size < 2 || size + 2 > segment.Length) {
                return false;
            }
            if (segment[1] is 0xc0 or 0xc1 or 0xc2) {
                if (size < 8 || !Dimensions(BinaryPrimitives.ReadUInt16BigEndian(segment[7..]),
                    BinaryPrimitives.ReadUInt16BigEndian(segment[5..]))) {
                    return false;
                }
                hasFrame = true;
            }
            if (segment[1] == 0xda) {
                return hasFrame && size + 4 < segment.Length;
            }
            segment = segment[(size + 2)..];
        }
        return false;
    }

    private static bool Dimensions(int width, int height) =>
        width > 0 && height > 0 && (long)width * height <= MaximumPixels;

    private static PromptTestSuiteException Invalid(string message) => new(PromptTestSuiteFailure.Invalid, message);
}
