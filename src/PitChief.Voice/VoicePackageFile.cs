using System.Security.Cryptography;
using System.Text;

namespace PitChief.Voice;

/// <summary>
/// The <c>.pcvoice</c> container (spec 2026-12-04 voice package): <c>"PCVOICE" 1</c> · HMAC-SHA256 of the rest · AES IV ·
/// AES-256-CBC of a sequence of entries (name, int64 length, bytes). Encrypt-then-MAC; both keys come from one secret
/// built into PitChief. shortcut: the secret ships in the app, so a decompiled PitChief opens any package; this keeps
/// packages out of archive tools and refuses changed files, it is not DRM (a key server would be the upgrade).
/// </summary>
public static class VoicePackageFile
{
    public const string Extension = ".pcvoice";
    public const int MaxEntries = 20_000;
    public const long MaxBytes = 4L << 30;

    private static readonly byte[] Magic = [.. "PCVOICE"u8, 1];
    private const int MacLength = 32;
    private const int IvLength = 16;
    private const int Header = 8 + MacLength;

    private static readonly byte[] Secret = Convert.FromHexString("6B1F0C9A54E2D7381FA6C03B9E4D27F15A8C6E0B3D91F4726E5A0C8B1D3F9E24");
    private static readonly byte[] EncKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, Secret, 32, info: "pcvoice-enc"u8.ToArray());
    private static readonly byte[] MacKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, Secret, 32, info: "pcvoice-mac"u8.ToArray());

    /// <summary>Writes the entries (each stream is read to its end and disposed) to <paramref name="file"/>, through a temporary file.</summary>
    public static void Write(string file, IEnumerable<(string Name, Stream Data)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var temp = file + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite))
            {
                output.Write(Magic);
                output.Write(new byte[MacLength]);
                using var aes = Aes.Create();
                aes.Key = EncKey;
                aes.GenerateIV();
                output.Write(aes.IV);
                using (var crypto = new CryptoStream(output, aes.CreateEncryptor(), CryptoStreamMode.Write, leaveOpen: true))
                using (var writer = new BinaryWriter(crypto, Encoding.UTF8, leaveOpen: true))
                {
                    foreach (var (name, data) in entries)
                    {
                        using (data)
                        {
                            writer.Write(name);
                            writer.Write(data.Length);
                            writer.Flush();
                            data.CopyTo(crypto);
                        }
                    }
                }

                output.Position = Header;
                var mac = HMACSHA256.HashData(MacKey, output);
                output.Position = Magic.Length;
                output.Write(mac);
            }

            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// Checks the package and writes its entries into <paramref name="folder"/>; <paramref name="allowed"/> says which
    /// entry names may be there. Nothing is decrypted before the HMAC matches.
    /// </summary>
    /// <exception cref="InvalidDataException">Not a package, changed or damaged, or an entry that is not allowed.</exception>
    public static void Read(string file, string folder, Func<string, bool> allowed)
    {
        ArgumentNullException.ThrowIfNull(allowed);
        using var input = new FileStream(file, FileMode.Open, FileAccess.Read);
        var head = new byte[Header + IvLength];
        if (input.Length < head.Length + 16 || input.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) < head.Length
            || !head.AsSpan(0, Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("Not a PitChief voice package.");
        input.Position = Header;
        if (!CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(MacKey, input), head.AsSpan(Magic.Length, MacLength)))
            throw new InvalidDataException("The voice package was changed or is damaged.");

        input.Position = Header + IvLength;
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        using var aes = Aes.Create();
        aes.Key = EncKey;
        aes.IV = head[Header..];
        try
        {
            using var crypto = new CryptoStream(input, aes.CreateDecryptor(), CryptoStreamMode.Read);
            using var reader = new BinaryReader(crypto, Encoding.UTF8);
            long total = 0;
            for (var count = 0; ; count++)
            {
                string name;
                try
                {
                    name = reader.ReadString();
                }
                catch (EndOfStreamException)
                {
                    return;
                }

                var length = reader.ReadInt64();
                var path = Path.GetFullPath(Path.Combine(root, name));
                total += length;
                if (count >= MaxEntries || length < 0 || total > MaxBytes || !allowed(name) || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"The voice package has an entry it may not have: {name}");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                Copy(crypto, output, length);
            }
        }
        catch (CryptographicException e)
        {
            throw new InvalidDataException("The voice package is damaged.", e);
        }
    }

    private static void Copy(Stream from, Stream to, long length)
    {
        var buffer = new byte[81920];
        while (length > 0)
        {
            var read = from.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read == 0) throw new InvalidDataException("The voice package ends too early.");
            to.Write(buffer, 0, read);
            length -= read;
        }
    }
}
