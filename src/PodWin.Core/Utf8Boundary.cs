namespace PodWin.Core;

internal static class Utf8Boundary
{
    // A truncation cut can land inside a multi-byte UTF-8 character, leaving a trailing
    // incomplete sequence. Returns the length with that partial tail dropped.
    // Genuinely invalid bytes are left for the decoder.
    internal static int TrimTrailingPartial(ReadOnlySpan<byte> bytes)
    {
        int length = bytes.Length;
        int i = length - 1;
        int steps = 0;
        // Walk back over continuation bytes (10xxxxxx) to the leading byte of the last character.
        while (i >= 0 && steps < 3 && (bytes[i] & 0xC0) == 0x80)
        {
            i--;
            steps++;
        }
        if (i < 0)
            return 0;
        byte lead = bytes[i];
        // Four or more trailing continuation bytes is malformed; leave it for the decoder.
        if ((lead & 0xC0) == 0x80)
            return length;
        int required;
        if (lead < 0x80) required = 1;
        else if (lead < 0xE0) required = 2;
        else if (lead < 0xF0) required = 3;
        else if (lead < 0xF8) required = 4;
        else return length; // 0xF8-0xFF is not a valid leading byte; leave for the decoder.
        int have = length - i;
        return have < required ? i : length;
    }

    // Returns the index of the first byte that is not one of up to 3 leading continuation bytes.
    internal static int SkipLeadingContinuation(ReadOnlySpan<byte> bytes)
    {
        int i = 0;
        while (i < bytes.Length && i < 3 && (bytes[i] & 0xC0) == 0x80)
            i++;
        return i;
    }
}
