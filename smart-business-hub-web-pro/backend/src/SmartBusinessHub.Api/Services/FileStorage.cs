using System.Security.Cryptography;

namespace SmartBusinessHub.Api.Services;

/// <summary>Validated uploads: size limit, extension allow-list, content signature check, random stored names.</summary>
public class FileStorage(AppPaths paths)
{
    public const long MaxImageBytes = 5 * 1024 * 1024;
    public const long MaxDocumentBytes = 25 * 1024 * 1024;

    private static readonly Dictionary<string, (string mime, byte[][] sigs)> Types = new()
    {
        [".jpg"] = ("image/jpeg", new[] { new byte[] { 0xFF, 0xD8, 0xFF } }),
        [".jpeg"] = ("image/jpeg", new[] { new byte[] { 0xFF, 0xD8, 0xFF } }),
        [".png"] = ("image/png", new[] { new byte[] { 0x89, 0x50, 0x4E, 0x47 } }),
        [".gif"] = ("image/gif", new[] { "GIF8"u8.ToArray() }),
        [".webp"] = ("image/webp", new[] { "RIFF"u8.ToArray() }),
        [".pdf"] = ("application/pdf", new[] { "%PDF"u8.ToArray() }),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } }),
        [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", new[] { new byte[] { 0x50, 0x4B, 0x03, 0x04 } }),
    };

    public static readonly string[] ImageExt = { ".jpg", ".jpeg", ".png", ".gif", ".webp" };
    public static readonly string[] DocumentExt = { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".pdf", ".docx", ".xlsx" };

    public record Stored(string StoredName, string FileName, string ContentType, long Size, string Sha256);

    public async Task<(byte[] bytes, string ext, string mime)> ReadValidatedAsync(IFormFile file, string[] allowed, long maxBytes)
    {
        if (file.Length == 0) throw new BusinessException("The file is empty.");
        if (file.Length > maxBytes) throw new BusinessException($"File is too large (max {maxBytes / 1024 / 1024} MB).");
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!allowed.Contains(ext) || !Types.TryGetValue(ext, out var t)) throw new BusinessException($"File type {ext} is not allowed.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (!t.sigs.Any(sig => bytes.Length >= sig.Length && bytes.AsSpan(0, sig.Length).SequenceEqual(sig)))
            throw new BusinessException("The file content does not match its type.");
        return (bytes, ext, t.mime);
    }

    public async Task<Stored> SaveAsync(IFormFile file, string folder, string[] allowed, long maxBytes)
    {
        var (bytes, ext, mime) = await ReadValidatedAsync(file, allowed, maxBytes);
        var name = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ext;
        await File.WriteAllBytesAsync(Path.Combine(folder, name), bytes);
        return new Stored(name, SafeName(file.FileName), mime, bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));
    }

    public static string SafeName(string name)
    {
        var n = Path.GetFileName(name);
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        return n.Length > 200 ? n[^200..] : n;
    }

    /// <summary>Resolves a stored name inside a folder, refusing any path traversal.</summary>
    public static string Resolve(string folder, string storedName)
    {
        if (storedName.Contains('/') || storedName.Contains('\\') || storedName.Contains("..")) throw new NotFoundException();
        var full = Path.GetFullPath(Path.Combine(folder, storedName));
        if (!full.StartsWith(Path.GetFullPath(folder))) throw new NotFoundException();
        return full;
    }

    // ------------------------------------------------------------ private locker (AES-GCM at rest)
    private byte[] LockerKey()
    {
        var f = Path.Combine(paths.Keys, "locker.key");
        if (!File.Exists(f)) File.WriteAllBytes(f, RandomNumberGenerator.GetBytes(32));
        return File.ReadAllBytes(f);
    }

    public byte[] Encrypt(byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length]; var tag = new byte[16];
        using var aes = new AesGcm(LockerKey(), 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return [.. nonce, .. tag, .. cipher];
    }

    public byte[] Decrypt(byte[] data)
    {
        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(LockerKey(), 16);
        aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
        return plain;
    }
}
