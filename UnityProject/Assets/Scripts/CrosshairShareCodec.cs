using System;
using UnityEngine;

/// <summary>
/// Compact project-specific sharing format. This is not a Valve or CS2 share
/// code. UI dimensions and response values are encoded to 0.01 unit; RGB and
/// opacity are encoded to 8 bits per channel. Import rejects invalid values
/// and never changes the active settings by itself.
/// </summary>
public static class CrosshairShareCodec
{
    public const string Prefix = "CS2VIEW-XH-2-";
    public const int MaximumCodeLength = 128;

    private const string FamilyPrefix = "CS2VIEW-XH-";
    private const byte BinaryVersion = 2;
    private const int DataLength = 31;
    private const int PayloadLength = DataLength + 4; // CRC-32
    private const int EncodedPayloadLength = 47; // 35 bytes, base64url without '='
    private const int KnownFlagMask = 0x03FF;

    /// <summary>Encode a normalized copy; the caller's object is untouched.</summary>
    public static string Encode(CrosshairSettings source)
    {
        CrosshairSettings settings = source == null
            ? CrosshairSettings.Defaults() : source.Clone();
        settings.Normalize();

        byte[] bytes = new byte[PayloadLength];
        bytes[0] = BinaryVersion;
        bytes[1] = (byte)settings.Mode;
        int flags = 0;
        if (settings.CenterDot) flags |= 1 << 0;
        if (settings.TShape) flags |= 1 << 1;
        if (settings.Outline) flags |= 1 << 2;
        if (settings.FollowRecoil) flags |= 1 << 3;
        if (settings.ShowWhenReloading) flags |= 1 << 4;
        if (settings.ShowWhenSprinting) flags |= 1 << 5;
        if (settings.ShotgunSpreadIndicator) flags |= 1 << 6;
        if (settings.ShowOnMelee) flags |= 1 << 7;
        if (settings.ShowOnUtility) flags |= 1 << 8;
        if (settings.HideWhenScoped) flags |= 1 << 9;
        WriteU16(bytes, 2, flags);
        WriteU16(bytes, 4, Quantize(settings.Length));
        WriteU16(bytes, 6, Quantize(settings.Thickness));
        WriteU16(bytes, 8, Quantize(settings.Gap));
        WriteU16(bytes, 10, Quantize(settings.DotSize));
        WriteU16(bytes, 12, Quantize(settings.OutlineThickness));
        bytes[14] = QuantizeColor(settings.Color.r);
        bytes[15] = QuantizeColor(settings.Color.g);
        bytes[16] = QuantizeColor(settings.Color.b);
        bytes[17] = QuantizeColor(settings.OutlineColor.r);
        bytes[18] = QuantizeColor(settings.OutlineColor.g);
        bytes[19] = QuantizeColor(settings.OutlineColor.b);
        bytes[20] = QuantizeColor(settings.Opacity);
        WriteU16(bytes, 21, Quantize(settings.DynamicResponseSpeed));
        WriteU16(bytes, 23, Quantize(settings.DynamicExpansionScale));
        WriteU16(bytes, 25, Quantize(settings.DynamicMaxExpansion));
        WriteU16(bytes, 27, Quantize(settings.HybridOuterLength));
        WriteU16(bytes, 29, Quantize(settings.HybridOuterThickness));
        WriteU32(bytes, DataLength, Crc32(bytes, DataLength));

        string payload = Convert.ToBase64String(bytes).TrimEnd('=')
            .Replace('+', '-').Replace('/', '_');
        return Prefix + payload;
    }

    /// <summary>
    /// Decode into a separate object for import preview. A failed decode leaves
    /// settings null and cannot modify the current configuration.
    /// </summary>
    public static bool TryDecode(string code, out CrosshairSettings settings,
        out string error)
    {
        settings = null;
        if (string.IsNullOrEmpty(code))
        {
            error = "Paste a crosshair share string.";
            return false;
        }
        if (code.Length > MaximumCodeLength)
        {
            error = "The share string is too long.";
            return false;
        }

        string trimmed = code.Trim();
        if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal))
        {
            error = trimmed.StartsWith(FamilyPrefix, StringComparison.Ordinal)
                ? "Unsupported crosshair share version."
                : "This is not a CS2 Viewer crosshair share string.";
            return false;
        }

        string payload = trimmed.Substring(Prefix.Length);
        if (payload.Length != EncodedPayloadLength)
        {
            error = "Malformed crosshair share string.";
            return false;
        }
        for (int i = 0; i < payload.Length; i++)
        {
            char c = payload[i];
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                (c >= '0' && c <= '9') || c == '-' || c == '_') continue;
            error = "Malformed crosshair share string.";
            return false;
        }

        byte[] bytes;
        try
        {
            string base64 = payload.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight((base64.Length + 3) / 4 * 4, '=');
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            error = "Malformed crosshair share string.";
            return false;
        }
        if (bytes.Length != PayloadLength)
        {
            error = "The share string has an unexpected payload length.";
            return false;
        }
        if (bytes[0] != BinaryVersion)
        {
            error = "Unsupported crosshair share version.";
            return false;
        }
        if (ReadU32(bytes, DataLength) != Crc32(bytes, DataLength))
        {
            error = "The share string is damaged or mistyped.";
            return false;
        }

        int flags = ReadU16(bytes, 2);
        if ((flags & ~KnownFlagMask) != 0)
        {
            error = "The share string uses unsupported options.";
            return false;
        }

        CrosshairSettings decoded = CrosshairSettings.Defaults();
        decoded.Mode = (CrosshairMode)bytes[1];
        decoded.CenterDot = (flags & (1 << 0)) != 0;
        decoded.TShape = (flags & (1 << 1)) != 0;
        decoded.Outline = (flags & (1 << 2)) != 0;
        decoded.FollowRecoil = (flags & (1 << 3)) != 0;
        decoded.ShowWhenReloading = (flags & (1 << 4)) != 0;
        decoded.ShowWhenSprinting = (flags & (1 << 5)) != 0;
        decoded.ShotgunSpreadIndicator = (flags & (1 << 6)) != 0;
        decoded.ShowOnMelee = (flags & (1 << 7)) != 0;
        decoded.ShowOnUtility = (flags & (1 << 8)) != 0;
        decoded.HideWhenScoped = (flags & (1 << 9)) != 0;
        decoded.Length = ReadU16(bytes, 4) / 100f;
        decoded.Thickness = ReadU16(bytes, 6) / 100f;
        decoded.Gap = (short)ReadU16(bytes, 8) / 100f;
        decoded.DotSize = ReadU16(bytes, 10) / 100f;
        decoded.OutlineThickness = ReadU16(bytes, 12) / 100f;
        decoded.Color = new Color(bytes[14] / 255f, bytes[15] / 255f,
            bytes[16] / 255f, 1f);
        decoded.OutlineColor = new Color(bytes[17] / 255f, bytes[18] / 255f,
            bytes[19] / 255f, 1f);
        decoded.Opacity = bytes[20] / 255f;
        decoded.DynamicResponseSpeed = ReadU16(bytes, 21) / 100f;
        decoded.DynamicExpansionScale = ReadU16(bytes, 23) / 100f;
        decoded.DynamicMaxExpansion = ReadU16(bytes, 25) / 100f;
        decoded.HybridOuterLength = ReadU16(bytes, 27) / 100f;
        decoded.HybridOuterThickness = ReadU16(bytes, 29) / 100f;
        if (!decoded.IsValid(out error)) return false;

        settings = decoded;
        error = null;
        return true;
    }

    private static int Quantize(float value)
    {
        return Mathf.RoundToInt(value * 100f);
    }

    private static byte QuantizeColor(float value)
    {
        return (byte)Mathf.RoundToInt(value * 255f);
    }

    private static void WriteU16(byte[] bytes, int offset, int value)
    {
        bytes[offset] = (byte)value;
        bytes[offset + 1] = (byte)(value >> 8);
    }

    private static int ReadU16(byte[] bytes, int offset)
    {
        return bytes[offset] | (bytes[offset + 1] << 8);
    }

    private static void WriteU32(byte[] bytes, int offset, uint value)
    {
        bytes[offset] = (byte)value;
        bytes[offset + 1] = (byte)(value >> 8);
        bytes[offset + 2] = (byte)(value >> 16);
        bytes[offset + 3] = (byte)(value >> 24);
    }

    private static uint ReadU32(byte[] bytes, int offset)
    {
        return (uint)bytes[offset] | ((uint)bytes[offset + 1] << 8) |
            ((uint)bytes[offset + 2] << 16) | ((uint)bytes[offset + 3] << 24);
    }

    private static uint Crc32(byte[] bytes, int count)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = 0; i < count; i++)
        {
            crc ^= bytes[i];
            for (int bit = 0; bit < 8; bit++)
            {
                uint mask = (uint)-(int)(crc & 1u);
                crc = (crc >> 1) ^ (0xEDB88320u & mask);
            }
        }
        return ~crc;
    }
}
