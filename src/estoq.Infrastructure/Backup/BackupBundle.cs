using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Estoq.Core.Products;

namespace Estoq.Infrastructure.Backup;

/// <summary>
/// The backup file with product pictures (docs/features/backup.md, "Product pictures"). A backup with no pictures stays the plain encrypted database
/// of format 1, so old backups and old readers keep working. With pictures the file is a bundle: a 28 byte header (magic, format version, two lengths),
/// then the encrypted database exactly as in format 1, then a zip of the <c>ProductImages</c> folder encrypted with AES-256-GCM in 1 MiB chunks under a key
/// derived from the backup key. Without the backup key neither part opens.
/// </summary>
public static class BackupBundle
{
    /// <summary>The newest format this build writes and reads. A file with a higher number comes from a newer estoq.</summary>
    public const ushort FormatVersion = 2;

    private const int HeaderLength = 28;
    private const int ChunkLength = 1024 * 1024;
    private const int TagLength = 16;
    private const int NonceLength = 12;
    private static readonly byte[] Magic = "ESTOQBAK"u8.ToArray();

    /// <summary>What the header of a bundle says.</summary>
    public sealed record Header(ushort Version, long DatabaseLength, long ImagesLength);

    /// <summary>The staged copy of a restore waits here until the next start; see <see cref="ApplyStagedImages"/>.</summary>
    public static string StagedPath(string imagesFolder) => imagesFolder + ".restore";

    public static string BeforeRestorePath(string imagesFolder) => imagesFolder + ".before-restore";

    /// <summary>True when the file starts with the bundle magic. A plain encrypted database never does.</summary>
    public static bool IsBundle(string path)
    {
        using var stream = File.OpenRead(path);
        var start = new byte[Magic.Length];
        return stream.Read(start, 0, start.Length) == start.Length && start.AsSpan().SequenceEqual(Magic);
    }

    /// <summary>Reads the header, or null when the file is not a bundle or the header is cut short.</summary>
    public static Header? ReadHeader(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadHeader(stream);
    }

    /// <summary>True when the folder holds at least one picture file worth backing up.</summary>
    public static bool HasImages(string? imagesFolder) =>
        imagesFolder is not null && Directory.Exists(imagesFolder) && Files(imagesFolder).Any();

    /// <summary>Writes a bundle of <paramref name="databasePath"/> (already encrypted with the backup key) and the pictures to <paramref name="outputPath"/>.</summary>
    public static void Create(string databasePath, string imagesFolder, string outputPath, string key)
    {
        var zipPath = outputPath + ".zip.tmp";
        try
        {
            using (var zip = new ZipArchive(File.Create(zipPath), ZipArchiveMode.Create))
            {
                foreach (var (full, relative) in Files(imagesFolder))
                {
                    try
                    {
                        using var input = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        var entry = zip.CreateEntry(relative, CompressionLevel.NoCompression);
                        using var target = entry.Open();
                        input.CopyTo(target);
                    }
                    catch (FileNotFoundException)
                    {
                        // A picture removed while the backup runs is simply not in it.
                    }
                }
            }

            using var output = File.Create(outputPath);
            output.Write(new byte[HeaderLength]);
            var databaseLength = new FileInfo(databasePath).Length;
            using (var database = File.OpenRead(databasePath))
            {
                database.CopyTo(output);
            }

            var imagesStart = output.Position;
            using (var zipInput = File.OpenRead(zipPath))
            {
                Encrypt(zipInput, output, ImageKey(key));
            }

            var imagesLength = output.Position - imagesStart;
            output.Position = 0;
            WriteHeader(output, new Header(FormatVersion, databaseLength, imagesLength));
        }
        catch
        {
            File.Delete(outputPath);
            throw;
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>Copies the database part of a bundle to <paramref name="destination"/>.</summary>
    public static void ExtractDatabase(string bundlePath, string destination)
    {
        using var stream = File.OpenRead(bundlePath);
        var header = ReadHeader(stream) ?? throw new InvalidDataException("Not a backup bundle.");
        Require(header, stream.Length);
        stream.Position = HeaderLength;
        using var output = File.Create(destination);
        CopyExactly(stream, output, header.DatabaseLength);
    }

    /// <summary>True when the pictures part decrypts end to end (a wrong key, a changed byte and a cut file all fail).</summary>
    public static bool VerifyImages(string bundlePath, string key)
    {
        try
        {
            using var stream = File.OpenRead(bundlePath);
            var header = ReadHeader(stream) ?? throw new InvalidDataException();
            Require(header, stream.Length);
            stream.Position = HeaderLength + header.DatabaseLength;
            Decrypt(stream, header.ImagesLength, Stream.Null, ImageKey(key));
            return true;
        }
        catch (Exception error) when (error is CryptographicException or InvalidDataException or IOException or EndOfStreamException)
        {
            return false;
        }
    }

    /// <summary>
    /// Prepares the pictures of a restore: unpacks them into <c>ProductImages.restore</c>. A plain database backup carries no pictures, so nothing is staged
    /// and the pictures in use stay (a backup made while the folder was empty must not wipe pictures the restored rows point to). Nothing live changes.
    /// A failure removes what was written and rethrows, so a partly unpacked folder is never staged.
    /// </summary>
    public static void StageImages(string backupPath, string key, string imagesFolder)
    {
        var staged = StagedPath(imagesFolder);
        if (!IsBundle(backupPath))
        {
            DeleteFolder(staged);
            return;
        }

        var temporary = staged + ".tmp";
        DeleteFolder(temporary);
        try
        {
            Directory.CreateDirectory(temporary);
            var zipPath = temporary + ".zip";
            try
            {
                using (var stream = File.OpenRead(backupPath))
                {
                    var header = ReadHeader(stream) ?? throw new InvalidDataException("Not a backup bundle.");
                    Require(header, stream.Length);
                    stream.Position = HeaderLength + header.DatabaseLength;
                    using var zipOutput = File.Create(zipPath);
                    Decrypt(stream, header.ImagesLength, zipOutput, ImageKey(key));
                }

                Unpack(zipPath, temporary);
            }
            finally
            {
                File.Delete(zipPath);
            }

            DeleteFolder(staged);
            Directory.Move(temporary, staged);
        }
        catch
        {
            DeleteFolder(temporary);
            throw;
        }
    }

    /// <summary>Removes a staged set of pictures (the database part of the restore failed, or the restore was dropped).</summary>
    public static void DiscardStagedImages(string imagesFolder) => DeleteFolder(StagedPath(imagesFolder));

    /// <summary>
    /// Swaps staged pictures in. Call it at start-up right after <c>EstoqDatabase.ApplyStagedRestore</c> returned true. The folder in use becomes
    /// <c>ProductImages.before-restore</c> (replacing an older one). If the swap cannot finish, the folder in use is put back and the staged one stays for the next start.
    /// Returns true when pictures were swapped in.
    /// </summary>
    public static bool ApplyStagedImages(string imagesFolder)
    {
        var staged = StagedPath(imagesFolder);
        if (!Directory.Exists(staged))
        {
            return false;
        }

        var previous = BeforeRestorePath(imagesFolder);
        var movedLive = false;
        try
        {
            DeleteFolder(previous);
            if (Directory.Exists(imagesFolder))
            {
                Directory.Move(imagesFolder, previous);
                movedLive = true;
            }

            Directory.Move(staged, imagesFolder);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (movedLive && !Directory.Exists(imagesFolder) && Directory.Exists(previous))
            {
                Directory.Move(previous, imagesFolder);
            }

            return false;
        }
    }

    private static IEnumerable<(string Full, string Relative)> Files(string imagesFolder)
    {
        foreach (var folder in Directory.EnumerateDirectories(imagesFolder).Where(d => int.TryParse(Path.GetFileName(d), out _)))
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*" + ProductImageRules.Extension))
            {
                yield return (file, $"{Path.GetFileName(folder)}/{Path.GetFileName(file)}");
            }
        }
    }

    private static void Unpack(string zipPath, string destination)
    {
        using var zip = new ZipArchive(File.OpenRead(zipPath), ZipArchiveMode.Read);
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/'))
            {
                continue;
            }

            // A damaged or hostile bundle must not write outside the folder.
            if (!ProductImageRules.IsSafeRelative(entry.FullName))
            {
                throw new InvalidDataException("The backup holds an unsafe file name.");
            }

            var target = Path.GetFullPath(Path.Combine(destination, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("The backup holds an unsafe file name.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static byte[] ImageKey(string key) => SHA256.HashData(Encoding.UTF8.GetBytes("estoq-backup-images-v1:" + key));

    private static void Encrypt(Stream input, Stream output, byte[] key)
    {
        using var aes = new AesGcm(key, TagLength);
        var plain = new byte[ChunkLength];
        var next = new byte[ChunkLength];
        var read = ReadFull(input, plain);
        long index = 0;
        do
        {
            var following = ReadFull(input, next);
            var isLast = following == 0;
            var cipher = new byte[read];
            var tag = new byte[TagLength];
            aes.Encrypt(Nonce(index), plain.AsSpan(0, read), cipher, tag, [(byte)(isLast ? 1 : 0)]);
            output.Write(BitConverter.GetBytes(read));
            output.Write(tag);
            output.Write(cipher);
            (plain, next) = (next, plain);
            read = following;
            index++;
        }
        while (read > 0);
    }

    private static void Decrypt(Stream input, long length, Stream output, byte[] key)
    {
        using var aes = new AesGcm(key, TagLength);
        var end = input.Position + length;
        long index = 0;
        var header = new byte[4 + TagLength];
        if (length < header.Length)
        {
            throw new InvalidDataException("The pictures part is cut short.");
        }

        while (input.Position < end)
        {
            if (end - input.Position < header.Length)
            {
                throw new InvalidDataException("The pictures part is cut short.");
            }

            input.ReadExactly(header);
            var size = BitConverter.ToInt32(header, 0);
            if (size < 0 || size > ChunkLength || input.Position + size > end)
            {
                throw new InvalidDataException("The pictures part is damaged.");
            }

            var cipher = new byte[size];
            input.ReadExactly(cipher);
            var plain = new byte[size];
            var isLast = input.Position == end;
            aes.Decrypt(Nonce(index), cipher, header.AsSpan(4, TagLength), plain, [(byte)(isLast ? 1 : 0)]);
            output.Write(plain);
            index++;
        }
    }

    private static byte[] Nonce(long index)
    {
        var nonce = new byte[NonceLength];
        BitConverter.GetBytes(index).CopyTo(nonce, 4);
        return nonce;
    }

    private static int ReadFull(Stream input, byte[] buffer)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = input.Read(buffer, total, buffer.Length - total);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static void CopyExactly(Stream input, Stream output, long length)
    {
        var buffer = new byte[81920];
        while (length > 0)
        {
            var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (read == 0)
            {
                throw new EndOfStreamException();
            }

            output.Write(buffer, 0, read);
            length -= read;
        }
    }

    private static void WriteHeader(Stream stream, Header header)
    {
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true);
        writer.Write(Magic);
        writer.Write(header.Version);
        writer.Write((ushort)0);
        writer.Write(header.DatabaseLength);
        writer.Write(header.ImagesLength);
    }

    private static Header? ReadHeader(Stream stream)
    {
        var bytes = new byte[HeaderLength];
        if (ReadFull(stream, bytes) < HeaderLength || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic))
        {
            return null;
        }

        return new Header(BitConverter.ToUInt16(bytes, 8), BitConverter.ToInt64(bytes, 12), BitConverter.ToInt64(bytes, 20));
    }

    private static void Require(Header header, long fileLength)
    {
        if (header.Version > FormatVersion || header.DatabaseLength < 0 || header.ImagesLength < 0 || HeaderLength + header.DatabaseLength + header.ImagesLength != fileLength)
        {
            throw new InvalidDataException("The backup file is damaged.");
        }
    }

    private static void DeleteFolder(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}
