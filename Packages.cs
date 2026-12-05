using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EVIX;

internal static class Packages
{
    private const int Format = 1;

    private const long PayloadLimit =
        64L * 1024 * 1024;

    private const int ManifestLimit = 8192;

    private const string ManifestName =
        "manifest.json";

    private const string PayloadName =
        "payload";

    internal sealed record Manifest(
        int Format,
        string Id,
        string Version,
        long Size,
        string Sha256);

    private static readonly JsonSerializerOptions
        JsonOptions = new()
        {
            WriteIndented = false
        };

    private static string Root()
    {
        string? configured =
            Environment.GetEnvironmentVariable(
                "EVIX_PACKAGE_ROOT");

        if (!string.IsNullOrWhiteSpace(configured))
            return Path.GetFullPath(configured);

        string home = Environment.GetFolderPath(
            Environment.SpecialFolder.UserProfile);

        if (string.IsNullOrEmpty(home))
            throw new InvalidOperationException(
                "Cannot determine EVIX package home.");

        return Path.Combine(
            home, ".evix", "packages");
    }

    private static void ValidateId(string? id)
    {
        if (id is null ||
            !Regex.IsMatch(
                id,
                @"\A[a-z0-9][a-z0-9_-]{0,47}\z"))
        {
            throw new ArgumentException(
                "Invalid package ID.");
        }
    }

    private static void ValidateVersion(
        string? version)
    {
        if (version is null ||
            !Regex.IsMatch(
                version,
                @"\A(0|[1-9][0-9]{0,5})\." +
                @"(0|[1-9][0-9]{0,5})\." +
                @"(0|[1-9][0-9]{0,5})\z"))
        {
            throw new ArgumentException(
                "Expected version MAJOR.MINOR.PATCH.");
        }
    }

    private static void ValidateManifest(
        Manifest manifest)
    {
        if (manifest.Format != Format)
            throw new InvalidDataException(
                "Unsupported EVP format.");

        ValidateId(manifest.Id);
        ValidateVersion(manifest.Version);

        if (manifest.Size < 0 ||
            manifest.Size > PayloadLimit)
        {
            throw new InvalidDataException(
                "Invalid payload size.");
        }

        if (manifest.Sha256 is null ||
            !Regex.IsMatch(
                manifest.Sha256,
                @"\A[0-9a-f]{64}\z"))
        {
            throw new InvalidDataException(
                "Invalid SHA-256 digest.");
        }
    }

    private static FileStream LockStore(
        string root)
    {
        Directory.CreateDirectory(root);

        return new FileStream(
            Path.Combine(root, ".lock"),
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None);
    }

    private static string PackagePath(
        string root, string id)
    {
        ValidateId(id);

        return Path.Combine(root, id);
    }

    private static (long Size, string Digest)
        CopyPayload(Stream input, Stream output)
    {
        using IncrementalHash hash =
            IncrementalHash.CreateHash(
                HashAlgorithmName.SHA256);

        byte[] buffer = new byte[65536];

        long total = 0;

        int received;

        while ((received =
            input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += received;

            if (total > PayloadLimit)
                throw new InvalidDataException(
                    "Payload exceeds 64 MiB.");

            hash.AppendData(
                buffer, 0, received);

            output.Write(
                buffer, 0, received);
        }

        string digest = Convert.ToHexString(
            hash.GetHashAndReset())
            .ToLowerInvariant();

        return (total, digest);
    }

    private static Manifest ReadManifest(
        Stream source)
    {
        byte[] buffer =
            new byte[ManifestLimit + 1];

        int total = 0;

        while (total < buffer.Length)
        {
            int received = source.Read(
                buffer,
                total,
                buffer.Length - total);

            if (received == 0)
                break;

            total += received;
        }

        if (total == 0 ||
            total > ManifestLimit)
        {
            throw new InvalidDataException(
                "Invalid manifest length.");
        }

        Manifest manifest =
            JsonSerializer.Deserialize<Manifest>(
                buffer.AsSpan(0, total),
                JsonOptions)
            ?? throw new InvalidDataException(
                "Missing manifest.");

        ValidateManifest(manifest);

        return manifest;
    }

    private static Manifest InstalledManifest(
        string directory, string id)
    {
        using FileStream file = File.OpenRead(
            Path.Combine(
                directory, ManifestName));

        Manifest manifest = ReadManifest(file);

        if (manifest.Id != id)
            throw new InvalidDataException(
                "Package identity mismatch.");

        return manifest;
    }

    private static void RequireIntegrity(
        Manifest manifest,
        (long Size, string Digest) actual)
    {
        if (actual.Size != manifest.Size ||
            actual.Digest != manifest.Sha256)
        {
            throw new InvalidDataException(
                "Package integrity mismatch.");
        }
    }

    private static void Describe(
        Manifest manifest, TextWriter output)
    {
        output.WriteLine(
            $"PACKAGE={manifest.Id} " +
            $"VERSION={manifest.Version} " +
            $"SIZE={manifest.Size}");

        output.WriteLine(
            $"SHA256={manifest.Sha256}");
    }

    private static void Pack(
        string id,
        string version,
        string sourcePath,
        string archivePath,
        TextWriter output)
    {
        ValidateId(id);
        ValidateVersion(version);

        string target =
            Path.GetFullPath(archivePath);

        if (File.Exists(target) ||
            Directory.Exists(target))
        {
            throw new IOException(
                "Package archive already exists.");
        }

        string temporary =
            target + "." +
            Guid.NewGuid().ToString("N") +
            ".tmp";

        bool created = false;

        try
        {
            Manifest manifest;

            using (FileStream source =
                File.OpenRead(sourcePath))
            using (FileStream file = new(
                temporary, FileMode.CreateNew,
                FileAccess.Write, FileShare.None))
            {
                created = true;

                using ZipArchive archive = new(
                    file, ZipArchiveMode.Create);

                ZipArchiveEntry payload =
                    archive.CreateEntry(
                        PayloadName,
                        CompressionLevel.Optimal);

                (long Size, string Digest) actual;

                using (Stream destination =
                    payload.Open())
                {
                    actual = CopyPayload(
                        source, destination);
                }

                manifest = new Manifest(
                    Format,
                    id,
                    version,
                    actual.Size,
                    actual.Digest);

                ZipArchiveEntry metadata =
                    archive.CreateEntry(
                        ManifestName,
                        CompressionLevel.Optimal);

                using Stream metadataStream =
                    metadata.Open();

                JsonSerializer.Serialize(
                    metadataStream,
                    manifest,
                    JsonOptions);
            }

            File.Move(temporary, target);

            created = false;

            Describe(manifest, output);

            output.WriteLine(
                $"PACKED={target}");
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }

    private static void Install(
        string root,
        string archivePath,
        TextWriter output)
    {
        using FileStream file =
            File.OpenRead(archivePath);

        using ZipArchive archive = new(
            file, ZipArchiveMode.Read);

        if (archive.Entries.Count != 2)
            throw new InvalidDataException(
                "EVP must contain exactly two entries.");

        ZipArchiveEntry metadata =
            archive.GetEntry(ManifestName)
            ?? throw new InvalidDataException(
                "Missing EVP manifest.");

        ZipArchiveEntry payload =
            archive.GetEntry(PayloadName)
            ?? throw new InvalidDataException(
                "Missing EVP payload.");

        if (metadata.Length > ManifestLimit ||
            payload.Length > PayloadLimit)
        {
            throw new InvalidDataException(
                "EVP entry exceeds its size limit.");
        }

        Manifest manifest;

        using (Stream metadataStream =
            metadata.Open())
        {
            manifest = ReadManifest(
                metadataStream);
        }

        if (payload.Length != manifest.Size)
            throw new InvalidDataException(
                "EVP payload length mismatch.");

        string target = PackagePath(
            root, manifest.Id);

        if (Directory.Exists(target) ||
            File.Exists(target))
        {
            throw new IOException(
                "Package already installed.");
        }

        string stage = Path.Combine(
            root,
            ".stage-" +
            Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(stage);

        try
        {
            using (Stream source =
                payload.Open())
            using (FileStream destination =
                new(
                    Path.Combine(stage, PayloadName),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None))
            {
                var actual = CopyPayload(
                    source, destination);

                RequireIntegrity(
                    manifest, actual);

                destination.Flush(true);
            }

            using (FileStream manifestFile =
                new(
                    Path.Combine(stage, ManifestName),
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None))
            {
                JsonSerializer.Serialize(
                    manifestFile,
                    manifest,
                    JsonOptions);

                manifestFile.Flush(true);
            }

            Directory.Move(stage, target);
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, true);
        }

        Describe(manifest, output);

        output.WriteLine(
            $"INSTALLED={manifest.Id}");
    }

    private static Manifest Verify(
        string directory, string id)
    {
        Manifest manifest =
            InstalledManifest(directory, id);

        using FileStream source =
            File.OpenRead(
                Path.Combine(
                    directory, PayloadName));

        RequireIntegrity(
            manifest,
            CopyPayload(source, Stream.Null));

        return manifest;
    }

    private static void List(
        string root, TextWriter output)
    {
        int count = 0;

        foreach (string directory in
            Directory.EnumerateDirectories(root)
                .OrderBy(
                    value => value,
                    StringComparer.Ordinal))
        {
            string id = Path.GetFileName(
                directory);

            if (id.StartsWith('.'))
                continue;

            Manifest manifest =
                InstalledManifest(directory, id);

            Describe(manifest, output);

            count++;
        }

        output.WriteLine(
            $"PACKAGES={count}");
    }

    private static void RequireArguments(
        string[] args, int expected)
    {
        if (args.Length != expected)
            throw new ArgumentException(
                "Invalid epkg arguments.");
    }

    private static void Help(TextWriter output)
    {
        output.WriteLine(
            "epkg pack ID VERSION SOURCE ARCHIVE");

        output.WriteLine(
            "epkg install ARCHIVE");

        output.WriteLine("epkg list");
        output.WriteLine("epkg info ID");
        output.WriteLine("epkg verify ID");
        output.WriteLine("epkg path ID");
        output.WriteLine("epkg remove ID");
    }

    public static int Execute(
        string[] args, TextWriter output)
    {
        if (args.Length == 1 ||
            args[1] == "help")
        {
            Help(output);
            return 0;
        }

        if (args[1] == "pack")
        {
            RequireArguments(args, 6);

            Pack(
                args[2], args[3],
                args[4], args[5],
                output);

            return 0;
        }

        string root = Root();

        using FileStream storeLock =
            LockStore(root);

        switch (args[1])
        {
            case "install":
                RequireArguments(args, 3);

                Install(
                    root, args[2], output);

                return 0;

            case "list":
                RequireArguments(args, 2);

                List(root, output);

                return 0;

            case "info":
            {
                RequireArguments(args, 3);

                string id = args[2];

                Describe(
                    InstalledManifest(
                        PackagePath(root, id), id),
                    output);

                return 0;
            }

            case "verify":
            {
                RequireArguments(args, 3);

                string id = args[2];

                Manifest manifest = Verify(
                    PackagePath(root, id), id);

                Describe(manifest, output);

                output.WriteLine(
                    $"VERIFIED={id}");

                return 0;
            }

            case "path":
            {
                RequireArguments(args, 3);

                string id = args[2];

                string directory =
                    PackagePath(root, id);

                Verify(directory, id);

                output.WriteLine(
                    Path.Combine(
                        directory, PayloadName));

                return 0;
            }

            case "remove":
            {
                RequireArguments(args, 3);

                string id = args[2];

                string directory =
                    PackagePath(root, id);

                if (!Directory.Exists(directory))
                    throw new DirectoryNotFoundException(
                        "Package not installed.");

                Directory.Delete(
                    directory, true);

                output.WriteLine(
                    $"REMOVED={id}");

                return 0;
            }

            default:
                throw new ArgumentException(
                    "Unknown epkg command.");
        }
    }
}
