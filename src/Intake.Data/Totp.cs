using System.Security.Cryptography;

namespace Intake.Data;

public static class Totp
{
    public static string Code(byte[] secret, DateTimeOffset now, int stepSeconds = 30, int digits = 6)
    {
        var counter = now.ToUnixTimeSeconds() / stepSeconds;
        Span<byte> message = stackalloc byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(message, counter);
        var hash = HMACSHA1.HashData(secret, message);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24)
            | (hash[offset + 1] << 16)
            | (hash[offset + 2] << 8)
            | hash[offset + 3];
        var mod = (int)Math.Pow(10, digits);
        return (binary % mod).ToString(new string('0', digits));
    }

    public static bool Verify(byte[] secret, string code, DateTimeOffset now)
    {
        var trimmed = code.Trim().Replace(" ", "");
        for (var drift = -1; drift <= 1; drift++)
        {
            if (Code(secret, now.AddSeconds(drift * 30)) == trimmed)
                return true;
        }
        return false;
    }

    public static byte[] DecodeBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var cleaned = text.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var output = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var ch in cleaned)
        {
            var index = alphabet.IndexOf(ch);
            if (index < 0)
                throw new ArgumentException("The authenticator secret is not base32.", nameof(text));
            buffer = (buffer << 5) | index;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                output.Add((byte)((buffer >> bits) & 0xff));
            }
        }
        return output.ToArray();
    }
}
