namespace CanDoItAll.SharedKernel;

public static class TextBounds {
    public static string Prefix(string value, int maxLength) {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        if (value.Length <= maxLength) {
            return value;
        }

        if (maxLength > 0 && char.IsHighSurrogate(value[maxLength - 1])) {
            maxLength--;
        }
        return value[..maxLength];
    }
}
