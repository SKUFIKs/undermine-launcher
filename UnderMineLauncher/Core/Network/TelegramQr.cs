using System;
using QRCoder;

namespace UnderMine.Core.Network;

/// <summary>Client-side Telegram QR payload. The link is never written to logs.</summary>
public sealed class TelegramQrCode
{
    private readonly bool[] _modules;

    public TelegramQrCode(byte[] png, int size, bool[] modules)
    {
        if (png == null || png.Length == 0)
            throw new ArgumentException("PNG payload must not be empty", nameof(png));
        if (size <= 0 || modules == null || (long)size * size != modules.Length)
            throw new ArgumentException("QR matrix dimensions are invalid", nameof(modules));

        Png = png;
        Size = size;
        _modules = (bool[])modules.Clone();
    }

    public byte[] Png { get; }

    public int Size { get; }

    public bool Dark(int x, int y)
    {
        return x >= 0 && y >= 0 && x < Size && y < Size && _modules[y * Size + x];
    }
}

public static class TelegramQr
{
    public const int MaxPayloadLength = 1024;

    private const int PixelsPerModule = 8;

    /// <summary>Builds a QR for a verified HTTPS Telegram bot link.</summary>
    public static bool TryCreate(string? botLink, out TelegramQrCode? code)
    {
        code = null;
        var safeLink = TelegramLink.GetSafeWebLink(botLink);
        return safeLink != null && TryEncode(safeLink, out code);
    }

    /// <summary>
    /// Encodes a raw payload. Invalid input and payloads that exceed the QR capacity
    /// are rejected without throwing.
    /// </summary>
    public static bool TryEncode(string? payload, out TelegramQrCode? code)
    {
        code = null;
        if (!IsValidPayload(payload))
            return false;

        try
        {
            using var data = QRCodeGenerator.GenerateQrCode(
                payload!,
                QRCodeGenerator.ECCLevel.M,
                forceUtf8: true);

            var size = data.ModuleMatrix.Count;
            if (size <= 0)
                return false;

            var modules = new bool[size * size];
            for (var y = 0; y < size; y++)
            {
                var row = data.ModuleMatrix[y];
                if (row.Length != size)
                    return false;

                for (var x = 0; x < size; x++)
                    modules[y * size + x] = row[x];
            }

            byte[] png = new PngByteQRCode(data).GetGraphic(PixelsPerModule);
            code = new TelegramQrCode(png, size, modules);
            return true;
        }
        catch (Exception)
        {
            // QRCoder throws for unsupported payloads; callers show a fallback hint.
            code = null;
            return false;
        }
    }

    private static bool IsValidPayload(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload) || payload.Length > MaxPayloadLength)
            return false;

        foreach (var c in payload)
        {
            if (char.IsControl(c))
                return false;
        }

        return true;
    }
}
