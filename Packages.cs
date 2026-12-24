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

    private const int ManifestLimit = 131072;

    private const string ManifestName =
        "manifest.json";

    private const string PayloadName =
        "payload";

    internal sealed record Manifest(
        int Format,
        string Id,
        string Version,
        long Size,
        string Sha256,
        Dictionary<string, string>? Dependencies = null,
        FileRecord[]? Files = null);

    internal sealed record FileRecord(
        string Path,
        long Size,
        string Sha256);

    private const int TreeFormat = 2;

    private const int FileLimit = 256;

    private const string TreeName = "files";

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

    private const int DependencyLimit = 32;

    private static void ValidateDependencies(
        string id,
        Dictionary<string, string>? dependencies)
    {
        if (dependencies is null)
            return;

        if (dependencies.Count > DependencyLimit)
            throw new InvalidDataException(
                "Too many package dependencies.");

        foreach (var dependency in dependencies)
        {
            ValidateId(dependency.Key);
            ValidateVersion(dependency.Value);

            if (dependency.Key == id)
                throw new InvalidDataException(
                    "Self dependency is forbidden.");
        }
    }

    private static Dictionary<string, string>?
        ParseDependencies(string[] args)
    {
        if (args.Length == 6)
            return null;

        if (args.Length - 6 > DependencyLimit)
            throw new ArgumentException(
                "Too many package dependencies.");

        Dictionary<string, string> dependencies =
            new(StringComparer.Ordinal);

        for (int i = 6; i < args.Length; i++)
        {
            string item = args[i];

            int separator = item.IndexOf('=');

            if (separator <= 0 ||
                separator == item.Length - 1 ||
                separator != item.LastIndexOf('='))
            {
                throw new ArgumentException(
                    "Expected dependency ID=VERSION.");
            }

            string id = item[..separator];

            string version = item[(separator + 1)..];

            ValidateId(id);
            ValidateVersion(version);

            if (!dependencies.TryAdd(id, version))
                throw new ArgumentException(
                    $"Duplicate dependency: {id}");
        }

        return dependencies;
    }

    private static void ValidateManifest(
        Manifest manifest)
    {
        if (manifest.Format != Format && manifest.Format != TreeFormat)
            throw new InvalidDataException(
                "Unsupported EVP format.");

        ValidateId(manifest.Id);
        ValidateVersion(manifest.Version);

        ValidateFileInventory(manifest);

        ValidateDependencies(
            manifest.Id, manifest.Dependencies);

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

    private const int DefaultStoreLockTimeout = 5000;
    private const int MaximumStoreLockTimeout = 60000;

    private static int StoreLockTimeout()
    {
        string? value = Environment.GetEnvironmentVariable(
            "EVIX_STORE_LOCK_TIMEOUT_MS");

        if (value is null)
            return DefaultStoreLockTimeout;

        if (!int.TryParse(
                value,
                System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,
                out int timeout) ||
            timeout < 0 ||
            timeout > MaximumStoreLockTimeout)
        {
            throw new ArgumentException(
                "Invalid EVIX_STORE_LOCK_TIMEOUT_MS.");
        }

        return timeout;
    }

    private static bool IsStoreLockContention(IOException error)
    {
        int code = error.HResult & 0xffff;

        // EAGAIN/EWOULDBLOCK and sharing/lock violations.
        // Other I/O errors must propagate immediately.
        return code is 11 or 32 or 33;
    }

    private static FileStream LockStore(
        string root)
    {
        int timeout = StoreLockTimeout();

        Directory.CreateDirectory(root);
        RejectLink(root);

        string path = Path.Combine(root, ".lock");

        var elapsed =
            System.Diagnostics.Stopwatch.StartNew();

        while (true)
        {
            if (TransactionEntryExists(path))
            {
                RejectLink(path);

                if (Directory.Exists(path))
                    throw new InvalidDataException(
                        "Invalid store lock path.");
            }

            try
            {
                return new FileStream(
                    path,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (IOException error)
                when (IsStoreLockContention(error))
            {
                long remaining =
                    timeout - elapsed.ElapsedMilliseconds;

                if (remaining <= 0)
                    throw new InvalidOperationException(
                        $"Store lock timeout: {timeout} ms.",
                        error);

                System.Threading.Thread.Sleep(
                    (int)Math.Min(50L, remaining));
            }
        }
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

        if (manifest.Format == TreeFormat)
            output.WriteLine(
                $"FORMAT=2 FILE_COUNT={manifest.Files!.Length}");

        if (manifest.Dependencies is not null)
        {
            foreach (var dependency in
                manifest.Dependencies.OrderBy(
                    item => item.Key,
                    StringComparer.Ordinal))
            {
                output.WriteLine(
                    $"REQUIRES={dependency.Key} " +
                    $"VERSION={dependency.Value}");
            }
        }
    }

    private static void ValidateRelativePath(string path)
    {
        if (string.IsNullOrEmpty(path) ||
            path.Length > 240 ||
            path.Contains('\\') ||
            path.Contains(':') ||
            path.StartsWith('/'))
        {
            throw new InvalidDataException(
                "Invalid package file path.");
        }

        string[] parts = path.Split('/');

        if (parts.Length > 16)
            throw new InvalidDataException(
                "Package path is too deep.");

        foreach (string part in parts)
        {
            if (part.Length == 0 ||
                part is "." or ".." ||
                part.Any(char.IsControl))
            {
                throw new InvalidDataException(
                    $"Invalid package path: {path}");
            }
        }
    }

    private static string TreePath(
        string root, string relative)
    {
        ValidateRelativePath(relative);

        string fullRoot =
            Path.GetFullPath(root);

        string result = Path.GetFullPath(
            Path.Combine(fullRoot, relative));

        if (!result.StartsWith(
            fullRoot.TrimEnd('/') + "/",
            StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                "Package path escapes its root.");
        }

        return result;
    }

    private static string InventoryDigest(
        FileRecord[] files)
    {
        byte[] data =
            JsonSerializer.SerializeToUtf8Bytes(
                files, JsonOptions);

        return Convert.ToHexString(
            SHA256.HashData(data))
            .ToLowerInvariant();
    }

    private static void ValidateFileInventory(
        Manifest manifest)
    {
        if (manifest.Format == Format)
        {
            if (manifest.Files is not null)
                throw new InvalidDataException(
                    "Unexpected file inventory.");

            return;
        }

        FileRecord[] files = manifest.Files
            ?? throw new InvalidDataException(
                "Missing file inventory.");

        if (files.Length == 0 ||
            files.Length > FileLimit)
        {
            throw new InvalidDataException(
                "Invalid package file count.");
        }

        HashSet<string> paths =
            new(StringComparer.Ordinal);

        long total = 0;

        string? previous = null;

        foreach (FileRecord entry in files)
        {
            if (entry is null)
                throw new InvalidDataException(
                    "Invalid file record.");

            ValidateRelativePath(entry.Path);

            if (entry.Size < 0 ||
                entry.Size > PayloadLimit ||
                entry.Sha256 is null ||
                !Regex.IsMatch(
                    entry.Sha256,
                    @"\A[0-9a-f]{64}\z"))
            {
                throw new InvalidDataException(
                    "Invalid file record.");
            }

            if (previous is not null &&
                StringComparer.Ordinal.Compare(
                    previous, entry.Path) >= 0)
            {
                throw new InvalidDataException(
                    "Unsorted or duplicate file path.");
            }

            previous = entry.Path;

            paths.Add(entry.Path);

            total += entry.Size;

            if (total > PayloadLimit)
                throw new InvalidDataException(
                    "Package exceeds total size limit.");
        }

        foreach (string path in paths)
        {
            int slash = path.LastIndexOf('/');

            while (slash >= 0)
            {
                if (paths.Contains(path[..slash]))
                    throw new InvalidDataException(
                        "File and directory collision.");

                slash = path.LastIndexOf(
                    '/', slash - 1 < 0 ? 0 : slash - 1);

                if (slash == 0)
                    break;
            }
        }

        if (total != manifest.Size ||
            InventoryDigest(files) != manifest.Sha256)
        {
            throw new InvalidDataException(
                "File inventory integrity mismatch.");
        }
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) &
            FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException(
                $"Symbolic links are not supported: {path}");
        }
    }

    private static List<string> EnumerateTree(
        string root)
    {
        RejectLink(root);

        List<string> files = new();

        int visited = 0;

        void Visit(string directory, int depth)
        {
            if (depth > 16)
                throw new InvalidDataException(
                    "Directory tree is too deep.");

            foreach (string path in
                Directory.EnumerateFileSystemEntries(
                    directory))
            {
                if (++visited > 4096)
                    throw new InvalidDataException(
                        "Too many directory entries.");

                RejectLink(path);

                if (Directory.Exists(path))
                {
                    Visit(path, depth + 1);
                    continue;
                }

                if (!File.Exists(path))
                    throw new InvalidDataException(
                        "Unsupported filesystem entry.");

                string relative =
                    Path.GetRelativePath(root, path);

                ValidateRelativePath(relative);

                files.Add(relative);

                if (files.Count > FileLimit)
                    throw new InvalidDataException(
                        "Too many package files.");
            }
        }

        Visit(root, 0);

        files.Sort(StringComparer.Ordinal);

        return files;
    }

    private static void PackDirectory(
        string id,
        string version,
        Dictionary<string, string>? dependencies,
        string sourcePath,
        string archivePath,
        TextWriter output)
    {
        ValidateId(id);
        ValidateVersion(version);
        ValidateDependencies(id, dependencies);

        string sourceRoot =
            Path.GetFullPath(sourcePath);

        string target =
            Path.GetFullPath(archivePath);

        if (!Directory.Exists(sourceRoot))
            throw new DirectoryNotFoundException(
                sourceRoot);

        if (target.StartsWith(
            sourceRoot.TrimEnd('/') + "/",
            StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Archive cannot be inside source tree.");
        }

        if (File.Exists(target) ||
            Directory.Exists(target))
        {
            throw new IOException(
                "Package archive already exists.");
        }

        List<string> paths =
            EnumerateTree(sourceRoot);

        if (paths.Count == 0)
            throw new InvalidDataException(
                "Package source tree is empty.");

        string temporary =
            target + "." +
            Guid.NewGuid().ToString("N") +
            ".tmp";

        bool created = false;

        try
        {
            Manifest manifest;

            using (FileStream file = new(
                temporary, FileMode.CreateNew,
                FileAccess.Write, FileShare.None))
            {
                created = true;

                using ZipArchive archive = new(
                    file, ZipArchiveMode.Create);

                List<FileRecord> inventory = new();

                long total = 0;

                foreach (string relative in paths)
                {
                    string path =
                        TreePath(sourceRoot, relative);

                    RejectLink(path);

                    using FileStream source =
                        File.OpenRead(path);

                    if (source.Length >
                        PayloadLimit - total)
                    {
                        throw new InvalidDataException(
                            "Package exceeds 64 MiB.");
                    }

                    ZipArchiveEntry entry =
                        archive.CreateEntry(
                            TreeName + "/" + relative,
                            CompressionLevel.Optimal);

                    using Stream destination =
                        entry.Open();

                    var actual = CopyPayload(
                        source, destination);

                    total += actual.Size;

                    if (total > PayloadLimit)
                        throw new InvalidDataException(
                            "Package exceeds 64 MiB.");

                    inventory.Add(new FileRecord(
                        relative,
                        actual.Size,
                        actual.Digest));
                }

                FileRecord[] files =
                    inventory.ToArray();

                manifest = new Manifest(
                    TreeFormat,
                    id,
                    version,
                    total,
                    InventoryDigest(files),
                    dependencies,
                    files);

                ValidateManifest(manifest);

                byte[] metadata =
                    JsonSerializer.SerializeToUtf8Bytes(
                        manifest, JsonOptions);

                if (metadata.Length > ManifestLimit)
                    throw new InvalidDataException(
                        "Manifest exceeds limit.");

                using Stream destinationManifest =
                    archive.CreateEntry(
                        ManifestName,
                        CompressionLevel.Optimal)
                    .Open();

                destinationManifest.Write(metadata);
            }

            File.Move(temporary, target);

            created = false;

            Describe(manifest, output);

            output.WriteLine($"FILES={paths.Count}");

            output.WriteLine($"PACKED={target}");
        }
        finally
        {
            if (created)
                File.Delete(temporary);
        }
    }

    private static void InstallDirectory(
        string root,
        ZipArchive archive,
        Manifest manifest,
        TextWriter output,
        Action<string>? prepareStage = null,
        Action<string, string>? publishStage = null)
    {
        FileRecord[] files = manifest.Files!;

        if (archive.Entries.Count != files.Length + 1)
            throw new InvalidDataException(
                "Unexpected archive entries.");

        Dictionary<string, ZipArchiveEntry> entries =
            new(StringComparer.Ordinal);

        foreach (ZipArchiveEntry entry in
            archive.Entries)
        {
            if (!entries.TryAdd(
                entry.FullName, entry))
            {
                throw new InvalidDataException(
                    "Duplicate archive entry.");
            }
        }

        foreach (FileRecord record in files)
        {
            if (!entries.TryGetValue(
                TreeName + "/" + record.Path,
                out ZipArchiveEntry? entry) ||
                entry.Length != record.Size)
            {
                throw new InvalidDataException(
                    $"Missing or invalid file: {record.Path}");
            }
        }

        VerifyDependencies(root, manifest);

        string target =
            PackagePath(root, manifest.Id);

        if (publishStage is null &&
            TransactionEntryExists(target))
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
            string tree =
                Path.Combine(stage, TreeName);

            Directory.CreateDirectory(tree);

            foreach (FileRecord record in files)
            {
                string path =
                    TreePath(tree, record.Path);

                Directory.CreateDirectory(
                    Path.GetDirectoryName(path)!);

                using Stream source =
                    entries[
                        TreeName + "/" + record.Path]
                    .Open();

                using FileStream destination =
                    new(path, FileMode.CreateNew,
                        FileAccess.Write,
                        FileShare.None);

                var actual = CopyPayload(
                    source, destination);

                if (actual.Size != record.Size ||
                    actual.Digest != record.Sha256)
                {
                    throw new InvalidDataException(
                        $"File integrity mismatch: {record.Path}");
                }

                destination.Flush(true);
            }

            using (FileStream metadata = new(
                Path.Combine(stage, ManifestName),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                JsonSerializer.Serialize(
                    metadata, manifest, JsonOptions);

                metadata.Flush(true);
            }

            prepareStage?.Invoke(stage);

            if (publishStage is null)
                Directory.Move(stage, target);
            else
                publishStage(stage, target);
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, true);
        }

        Describe(manifest, output);

        output.WriteLine($"FILES={files.Length}");

        output.WriteLine(
            $"INSTALLED={manifest.Id}");
    }

    private static void VerifyDirectory(
        string directory, Manifest manifest)
    {
        string tree =
            Path.Combine(directory, TreeName);

        List<string> actualPaths =
            EnumerateTree(tree);

        FileRecord[] expected = manifest.Files!;

        if (actualPaths.Count != expected.Length)
            throw new InvalidDataException(
                "Installed file count mismatch.");

        for (int i = 0; i < expected.Length; i++)
        {
            FileRecord record = expected[i];

            if (actualPaths[i] != record.Path)
                throw new InvalidDataException(
                    "Installed file inventory mismatch.");

            string path =
                TreePath(tree, record.Path);

            RejectLink(path);

            using FileStream source =
                File.OpenRead(path);

            if (source.Length != record.Size)
                throw new InvalidDataException(
                    $"File size mismatch: {record.Path}");

            var actual =
                CopyPayload(source, Stream.Null);

            if (actual.Size != record.Size ||
                actual.Digest != record.Sha256)
            {
                throw new InvalidDataException(
                    $"File integrity mismatch: {record.Path}");
            }
        }
    }

    private static void Pack(
        string id,
        string version,
        Dictionary<string, string>? dependencies,
        string sourcePath,
        string archivePath,
        TextWriter output)
    {
        ValidateId(id);
        ValidateVersion(version);

        ValidateDependencies(id, dependencies);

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
                    actual.Digest,
                    dependencies);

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

        InstallArchive(root, file, output);
    }

    private static void InstallArchive(
        string root,
        Stream file,
        TextWriter output,
        Action<string>? prepareStage = null,
        Action<string, string>? publishStage = null)
    {
        using ZipArchive archive = new(
            file, ZipArchiveMode.Read);

        ZipArchiveEntry initialMetadata =
            archive.GetEntry(ManifestName)
            ?? throw new InvalidDataException(
                "Missing EVP manifest.");

        Manifest initialManifest;

        using (Stream metadataStream =
            initialMetadata.Open())
        {
            initialManifest =
                ReadManifest(metadataStream);
        }

        if (initialManifest.Format == TreeFormat)
        {
            InstallDirectory(
                root, archive,
                initialManifest, output,
                prepareStage, publishStage);

            return;
        }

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

        VerifyDependencies(root, manifest);

        string target = PackagePath(
            root, manifest.Id);

        if (publishStage is null &&
            TransactionEntryExists(target))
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

            prepareStage?.Invoke(stage);

            if (publishStage is null)
                Directory.Move(stage, target);
            else
                publishStage(stage, target);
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

    private static void VerifyDependencies(
        string root, Manifest manifest)
    {
        HashSet<string> active =
            new(StringComparer.Ordinal);

        Dictionary<string, Manifest> checkedPackages =
            new(StringComparer.Ordinal);

        int inspected = 0;

        void Visit(Manifest current, int depth)
        {
            if (depth > 64)
                throw new InvalidDataException(
                    "Dependency graph is too deep.");

            if (!active.Add(current.Id))
                throw new InvalidDataException(
                    $"Dependency cycle: {current.Id}");

            try
            {
                if (current.Dependencies is null)
                    return;

                foreach (var requirement in
                    current.Dependencies)
                {
                    string id = requirement.Key;

                    if (active.Contains(id))
                        throw new InvalidDataException(
                            $"Dependency cycle: {id}");

                    if (checkedPackages.TryGetValue(
                        id, out Manifest? known))
                    {
                        if (known.Version != requirement.Value)
                        {
                            throw new InvalidDataException(
                                $"Dependency version mismatch: {id}; " +
                                $"required={requirement.Value}; " +
                                $"installed={known.Version}");
                        }

                        continue;
                    }

                    if (++inspected > 1024)
                        throw new InvalidDataException(
                            "Dependency graph exceeds its limit.");

                    string directory =
                        PackagePath(root, id);

                    if (!Directory.Exists(directory))
                        throw new InvalidDataException(
                            $"Missing dependency: {id} " +
                            $"{requirement.Value}");

                    Manifest installed =
                        InstalledManifest(directory, id);

                    if (installed.Version != requirement.Value)
                    {
                        throw new InvalidDataException(
                            $"Dependency version mismatch: {id}; " +
                            $"required={requirement.Value}; " +
                            $"installed={installed.Version}");
                    }

                    installed = VerifyPayload(
                        directory, id);

                    Visit(installed, depth + 1);

                    checkedPackages.Add(id, installed);
                }
            }
            finally
            {
                active.Remove(current.Id);
            }
        }

        Visit(manifest, 0);
    }

    private static void RequireRemovable(
        string root, string id)
    {
        foreach (string directory in
            Directory.EnumerateDirectories(root))
        {
            string otherId =
                Path.GetFileName(directory);

            if (otherId == id ||
                otherId.StartsWith('.'))
            {
                continue;
            }

            Manifest other =
                InstalledManifest(directory, otherId);

            if (other.Dependencies?.ContainsKey(id)
                == true)
            {
                throw new InvalidOperationException(
                    $"Package {id} is required by " +
                    $"{other.Id} {other.Version}.");
            }
        }
    }

    private static Manifest Verify(
        string directory, string id)
    {
        Manifest manifest =
            VerifyPayload(directory, id);

        string root =
            Path.GetDirectoryName(directory)
            ?? throw new InvalidOperationException(
                "Invalid package directory.");

        VerifyDependencies(root, manifest);

        return manifest;
    }

    private static Manifest VerifyPayload(
        string directory, string id)
    {
        RejectLink(directory);

        Manifest manifest =
            InstalledManifest(directory, id);

        if (manifest.Format == TreeFormat)
        {
            VerifyDirectory(directory, manifest);

            return manifest;
        }

        RejectLink(
            Path.Combine(directory, PayloadName));

        return VerifySinglePayload(directory, id);
    }

    private static Manifest VerifySinglePayload(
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

    private static (
        Manifest Manifest,
        string Root,
        string File)
        ResolveComponent(
            string store,
            string id,
            string relative)
    {
        ValidateId(id);
        ValidateRelativePath(relative);

        string directory =
            PackagePath(store, id);

        Manifest manifest =
            Verify(directory, id);

        if (manifest.Format != TreeFormat)
        {
            throw new InvalidOperationException(
                "Component execution requires EVP format 2.");
        }

        bool registered =
            manifest.Files!.Any(
                item => item.Path == relative);

        if (!registered)
            throw new FileNotFoundException(
                "File is not registered in the component.",
                relative);

        string tree =
            Path.Combine(directory, TreeName);

        string path =
            TreePath(tree, relative);

        RejectLink(path);

        if (!File.Exists(path))
            throw new FileNotFoundException(
                "Component file is missing.", path);

        return (manifest, tree, path);
    }

    internal static (
        Manifest Manifest,
        string Root,
        string File)
        ResolveRuntimeExtension(
            string store,
            string id,
            string relative)
    {
        return ResolveComponent(
            store, id, relative);
    }

    private static string ManagedHost(
        Manifest manifest,
        string componentRoot,
        string componentFile)
    {
        string relative = Path.GetRelativePath(
            componentRoot, componentFile);

        string configuration =
            Path.ChangeExtension(
                relative, ".runtimeconfig.json");

        if (!manifest.Files!.Any(
            entry => entry.Path == configuration))
        {
            throw new InvalidDataException(
                "Managed component requires a registered " +
                ".runtimeconfig.json file.");
        }

        string configurationPath =
            TreePath(componentRoot, configuration);

        RejectLink(configurationPath);

        if (!File.Exists(configurationPath))
            throw new FileNotFoundException(
                "Runtime configuration is missing.",
                configurationPath);

        string? directHost =
            Environment.GetEnvironmentVariable(
                "EVIX_DIRECT_HOST");

        string? directRuntime =
            Environment.GetEnvironmentVariable(
                "EVIX_DIRECT_RUNTIME");

        if (directHost is not null ||
            directRuntime is not null)
        {
            if (string.IsNullOrWhiteSpace(directHost) ||
                string.IsNullOrWhiteSpace(directRuntime) ||
                !Path.IsPathFullyQualified(directHost) ||
                !Path.IsPathFullyQualified(directRuntime) ||
                Path.GetFileName(directHost) !=
                    "libevix_clr.so" ||
                !File.Exists(directHost) ||
                !File.Exists(Path.Combine(
                    directRuntime, "libcoreclr.so")) ||
                !File.Exists(Path.Combine(
                    directRuntime,
                    "System.Private.CoreLib.dll")))
            {
                throw new InvalidOperationException(
                    "Invalid EVIX Direct Host configuration.");
            }

            return directHost;
        }

        string? host = Environment.ProcessPath;

        if (string.IsNullOrEmpty(host) ||
            !string.Equals(
                Path.GetFileName(host),
                "dotnet",
                StringComparison.Ordinal) ||
            !File.Exists(host))
        {
            throw new InvalidOperationException(
                "Current EVIX process does not provide " +
                "a reusable managed host.");
        }

        return host;
    }

    private static string ManagedHostArgument(
        string interpreter)
    {
        if (Path.GetFileName(interpreter) == "dotnet")
            return "exec";

        if (Path.GetFileName(interpreter) ==
            "libevix_clr.so")
        {
            return Environment.GetEnvironmentVariable(
                "EVIX_DIRECT_RUNTIME")
                ?? throw new InvalidOperationException(
                    "Direct Runtime unavailable.");
        }

        throw new InvalidOperationException(
            "Unsupported managed host.");
    }

    private static RuntimeExtensions.LaunchExtension[]
        SelectRuntimeExtension(
            string store,
            bool managed,
            string interpreter)
    {
        if (!managed ||
            Path.GetFileName(interpreter) !=
                "libevix_clr.so")
        {
            return Array.Empty<
                RuntimeExtensions.LaunchExtension>();
        }

        // Preserve the qualified base profile
        // before any new managed execution.
        if (RuntimeInventory.Execute(
                new[] { "runtime", "verify" },
                TextWriter.Null) != 0)
        {
            throw new InvalidDataException(
                "Base Runtime integrity " +
                "verification failed.");
        }

        return RuntimeExtensions.ResolveLaunch(
            store);
    }

    private static string ReadEntryPoint(
        string store, string id)
    {
        var entry = ResolveComponent(
            store, id, "entrypoint.txt");

        if (new FileInfo(entry.File).Length > 1024)
            throw new InvalidDataException(
                "Component entry point is too large.");

        string relative =
            File.ReadAllText(entry.File)
                .TrimEnd('\r', '\n');

        ValidateRelativePath(relative);

        if (relative.Contains('\r') ||
            relative.Contains('\n'))
        {
            throw new InvalidDataException(
                "Expected one component entry point.");
        }

        return relative;
    }

    private static string[] EntryArguments(
        string store,
        string[] args)
    {
        if (args.Length < 3)
            throw new ArgumentException(
                "Expected component ID.");

        string relative =
            ReadEntryPoint(store, args[2]);

        string[] expanded =
            new string[args.Length + 1];

        expanded[0] = "epkg";
        expanded[1] = "exec";
        expanded[2] = args[2];
        expanded[3] = relative;

        Array.Copy(
            args, 3,
            expanded, 4,
            args.Length - 3);

        return expanded;
    }

    private static int ExecuteComponent(
        string store,
        string[] args,
        TextWriter output,
        FileStream storeLock)
    {
        if (args.Length < 4)
            throw new ArgumentException(
                "Usage: epkg exec ID FILE [ARGS ...]");

        var component = ResolveComponent(
            store, args[2], args[3]);

        string extension =
            Path.GetExtension(component.File);

        bool managed = extension == ".dll";

        string interpreter;

        if (extension == ".sh")
        {
            interpreter = "/system/bin/sh";
        }
        else if (managed)
        {
            interpreter = ManagedHost(
                component.Manifest,
                component.Root,
                component.File);
        }
        else
        {
            throw new InvalidOperationException(
                "Only .sh and managed .dll " +
                "components are supported.");
        }

        if (!File.Exists(interpreter))
            throw new FileNotFoundException(
                "Component host unavailable.",
                interpreter);

        var runtimeExtension =
            SelectRuntimeExtension(
                store, managed, interpreter);

        System.Diagnostics.ProcessStartInfo start =
            new()
            {
                FileName = interpreter,
                WorkingDirectory = component.Root,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = false,
                RedirectStandardInput = false
            };

        if (managed)
        {
            start.ArgumentList.Add(
                ManagedHostArgument(interpreter));

            foreach (var item in runtimeExtension)
            {
                start.ArgumentList.Add("--extension");
                start.ArgumentList.Add(item.File);
            }
        }

        start.ArgumentList.Add(
            component.File);

        for (int i = 4; i < args.Length; i++)
            start.ArgumentList.Add(args[i]);

        start.Environment["EVIX_COMPONENT_KIND"] =
            managed ? "managed" : "shell";

        start.Environment["EVIX_COMPONENT_ID"] =
            component.Manifest.Id;

        start.Environment["EVIX_COMPONENT_VERSION"] =
            component.Manifest.Version;

        start.Environment["EVIX_COMPONENT_ROOT"] =
            component.Root;

        start.Environment["EVIX_PACKAGE_ROOT"] =
            store;

        // Acquire every transitive lease while the
        // global store lock still protects resolution.
        using ComponentLease executionLease =
            AcquireComponentLease(
                store,
                component.Manifest,
                runtimeExtension.Select(x => x.Manifest));

        // Component leases now protect execution.
        // Independent package operations may proceed.
        string nativeHost = Path.Combine(
            AppContext.BaseDirectory, "evix-pty");

        if (!File.Exists(nativeHost))
            throw new FileNotFoundException(
                "Native execution supervisor unavailable.",
                nativeHost);

        string[] componentArguments =
            start.ArgumentList.ToArray();

        start.FileName = nativeHost;
        start.ArgumentList.Clear();

        start.ArgumentList.Add("--lease-run");
        start.ArgumentList.Add(
            Environment.ProcessId.ToString(
                System.Globalization.CultureInfo.InvariantCulture));

        foreach (string path in executionLease.Paths)
            start.ArgumentList.Add(path);

        start.ArgumentList.Add("--");
        start.ArgumentList.Add(interpreter);

        foreach (string argument in componentArguments)
            start.ArgumentList.Add(argument);

        using System.Diagnostics.Process child =
            System.Diagnostics.Process.Start(start)
            ?? throw new InvalidOperationException(
                "Cannot start component.");

        try
        {
            // Consume only the supervisor protocol line.
            // Component stdout is forwarded unchanged.
            if (child.StandardOutput.ReadLine() !=
                "EVIX-LEASE-READY")
            {
                throw new InvalidOperationException(
                    "Native execution supervisor not ready.");
            }

            // Native ownership is now established.
            storeLock.Dispose();
            executionLease.Dispose();

            char[] buffer = new char[4096];

            int received;

            while ((received =
                child.StandardOutput.Read(
                    buffer, 0, buffer.Length)) > 0)
            {
                output.Write(
                    buffer, 0, received);

                output.Flush();
            }

            child.WaitForExit();

            return child.ExitCode;
        }
        finally
        {
            if (!child.HasExited)
            {
                try
                {
                    child.Kill();
                }
                catch (InvalidOperationException)
                    when (child.HasExited)
                {
                }

                child.WaitForExit();
            }
        }
    }

    private static string LeasePath(
        string root, string id)
    {
        ValidateId(id);

        return Path.Combine(
            root, ".lease-" + id);
    }

    private static FileStream OpenLease(
        string root, string id,
        bool exclusive)
    {
        string path = LeasePath(root, id);

        // The package store lock is held
        // while creating or acquiring leases.
        if (!File.Exists(path))
        {
            using FileStream created = new(
                path,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None);
        }

        RejectLink(path);

        try
        {
            return new FileStream(
                path,
                FileMode.Open,
                exclusive
                    ? FileAccess.ReadWrite
                    : FileAccess.Read,
                exclusive
                    ? FileShare.None
                    : FileShare.Read);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException(
                $"Component lease unavailable: {id}",
                ex);
        }
    }

    private sealed class ComponentLease :
        IDisposable
    {
        private readonly List<FileStream>
            handles = new();

        public IEnumerable<string> Paths =>
            handles.Select(handle => handle.Name);

        public void Add(FileStream handle)
        {
            handles.Add(handle);
        }

        public void Dispose()
        {
            foreach (FileStream handle in handles)
                handle.Dispose();

            handles.Clear();
        }
    }

    private static ComponentLease AcquireComponentLease(
        string root,
        Manifest manifest,
        IEnumerable<Manifest> runtimeManifests)
    {
        ComponentLease lease = new();

        HashSet<string> visited =
            new(StringComparer.Ordinal);

        void Visit(Manifest current)
        {
            if (!visited.Add(current.Id))
                return;

            if (visited.Count > 1025)
                throw new InvalidDataException(
                    "Component lease graph exceeds limit.");

            lease.Add(
                OpenLease(root, current.Id, false));

            if (current.Dependencies is null)
                return;

            foreach (var requirement in
                current.Dependencies)
            {
                Manifest dependency =
                    InstalledManifest(
                        PackagePath(root, requirement.Key),
                        requirement.Key);

                if (dependency.Version != requirement.Value)
                    throw new InvalidDataException(
                        "Dependency version changed.");

                Visit(dependency);
            }
        }

        try
        {
            Visit(manifest);

            foreach (Manifest runtimeManifest
                     in runtimeManifests)
            {
                Visit(runtimeManifest);
            }

            return lease;
        }
        catch
        {
            lease.Dispose();

            throw;
        }
    }

    private static int OpenComponentSession(
        string store,
        string[] args,
        TextWriter output)
    {
        if (args.Length < 4)
            throw new ArgumentException(
                "Usage: epkg session ID FILE [ARGS ...]");

        var component = ResolveComponent(
            store, args[2], args[3]);

        string extension =
            Path.GetExtension(component.File);

        bool managed = extension == ".dll";

        string interpreter;

        if (extension == ".sh")
        {
            interpreter = "/system/bin/sh";
        }
        else if (managed)
        {
            interpreter = ManagedHost(
                component.Manifest,
                component.Root,
                component.File);
        }
        else
        {
            throw new InvalidOperationException(
                "Only .sh and managed .dll " +
                "components are supported.");
        }

        if (!File.Exists(interpreter))
            throw new FileNotFoundException(
                "Component host unavailable.",
                interpreter);

        var runtimeExtension =
            SelectRuntimeExtension(
                store, managed, interpreter);

        List<string> command = new()
        {
            "tsnew",
            interpreter
        };

        if (managed)
        {
            command.Add(
                ManagedHostArgument(interpreter));

            foreach (var item in runtimeExtension)
            {
                command.Add("--extension");
                command.Add(item.File);
            }
        }

        command.Add(component.File);

        for (int i = 4; i < args.Length; i++)
            command.Add(args[i]);

        Dictionary<string, string> environment = new()
        {
            ["EVIX_COMPONENT_ID"] =
                component.Manifest.Id,

            ["EVIX_COMPONENT_VERSION"] =
                component.Manifest.Version,

            ["EVIX_COMPONENT_ROOT"] =
                component.Root,

            ["EVIX_PACKAGE_ROOT"] =
                store,

            ["EVIX_COMPONENT_KIND"] =
                managed ? "managed" : "shell"
        };

        Dictionary<string, string?> previous =
            new(StringComparer.Ordinal);

        foreach (var item in environment)
        {
            previous[item.Key] =
                Environment.GetEnvironmentVariable(
                    item.Key);
        }

        string previousDirectory =
            Environment.CurrentDirectory;

        try
        {
            foreach (var item in environment)
            {
                Environment.SetEnvironmentVariable(
                    item.Key, item.Value);
            }

            Environment.CurrentDirectory =
                component.Root;

            string nativeHost = Path.Combine(
                AppContext.BaseDirectory, "evix-pty");

            if (!File.Exists(nativeHost))
                throw new FileNotFoundException(
                    "Native terminal supervisor unavailable.",
                    nativeHost);

            ComponentLease lease =
                AcquireComponentLease(
                    store,
                    component.Manifest,
                    runtimeExtension.Select(x => x.Manifest));

            try
            {
                List<string> supervised = new()
                {
                    "tsnew",
                    nativeHost,
                    "--lease-tty",
                    Environment.ProcessId.ToString(
                        System.Globalization.CultureInfo.InvariantCulture)
                };

                supervised.AddRange(lease.Paths);
                supervised.Add("--");
                supervised.AddRange(command.Skip(1));

                return Terminal.OpenLeasedSession(
                    supervised.ToArray(),
                    output, lease);
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }
        finally
        {
            Environment.CurrentDirectory =
                previousDirectory;

            foreach (var item in previous)
            {
                Environment.SetEnvironmentVariable(
                    item.Key, item.Value);
            }
        }
    }

    private const int SignatureSize = 64;

    private const long SignedArchiveLimit =
        70L * 1024 * 1024;

    private const string CurveOid =
        "1.2.840.10045.3.1.7";

    private const DSASignatureFormat SignatureFormat =
        DSASignatureFormat.IeeeP1363FixedFieldConcatenation;

    private static byte[] ReadBoundedFile(
        string path, int limit)
    {
        using FileStream source =
            File.OpenRead(path);

        byte[] buffer = new byte[limit + 1];

        int total = 0;

        while (total < buffer.Length)
        {
            int received = source.Read(
                buffer, total,
                buffer.Length - total);

            if (received == 0)
                break;

            total += received;
        }

        if (total == 0 || total > limit)
            throw new InvalidDataException(
                "Invalid authentication file size.");

        return buffer.AsSpan(0, total).ToArray();
    }

    private static string KeyFingerprint(
        ECDsa key)
    {
        return Convert.ToHexString(
            SHA256.HashData(
                key.ExportSubjectPublicKeyInfo()))
            .ToLowerInvariant();
    }

    private static ECDsa ReadSigningKey(
        string path, bool requirePrivate)
    {
        byte[] encoded =
            ReadBoundedFile(path, 8192);

        ECDsa key = ECDsa.Create();

        try
        {
            string pem =
                System.Text.Encoding.UTF8
                    .GetString(encoded);

            if (requirePrivate)
            {
                if (!pem.Contains(
                    "-----BEGIN PRIVATE KEY-----",
                    StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "Expected a PKCS#8 private key.");
                }
            }
            else
            {
                if (!pem.Contains(
                    "-----BEGIN PUBLIC KEY-----",
                    StringComparison.Ordinal) ||
                    pem.Contains(
                        "PRIVATE KEY",
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "Expected a public key.");
                }
            }

            key.ImportFromPem(pem);

            if (key.ExportParameters(false)
                    .Curve.Oid.Value != CurveOid)
            {
                throw new InvalidDataException(
                    "Expected the P-256 signing curve.");
            }

            if (requirePrivate)
            {
                byte[]? secret =
                    key.ExportParameters(true).D;

                if (secret is null)
                    throw new InvalidDataException(
                        "Private signing key required.");

                CryptographicOperations.ZeroMemory(
                    secret);
            }

            return key;
        }
        catch
        {
            key.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(
                encoded);
        }
    }

    private static void WriteNewFile(
        string path,
        ReadOnlySpan<byte> data,
        bool secret = false)
    {
        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None
        };

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsAndroid())
        {
            options.UnixCreateMode =
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite;
        }

        bool created = false;

        try
        {
            using FileStream file =
                new(path, options);

            created = true;

            file.Write(data);
            file.Flush(true);
        }
        catch
        {
            if (created)
                File.Delete(path);

            throw;
        }
    }

    private static void GenerateKeys(
        string privatePath,
        string publicPath,
        TextWriter output)
    {
        privatePath = Path.GetFullPath(privatePath);
        publicPath = Path.GetFullPath(publicPath);

        if (privatePath == publicPath)
            throw new ArgumentException(
                "Key paths must be different.");

        if (File.Exists(privatePath) ||
            File.Exists(publicPath) ||
            Directory.Exists(privatePath) ||
            Directory.Exists(publicPath))
        {
            throw new IOException(
                "Key destination already exists.");
        }

        using ECDsa key =
            ECDsa.Create(
                ECCurve.NamedCurves.nistP256);

        byte[] privateData =
            System.Text.Encoding.UTF8.GetBytes(
                key.ExportPkcs8PrivateKeyPem());

        byte[] publicData =
            System.Text.Encoding.UTF8.GetBytes(
                key.ExportSubjectPublicKeyInfoPem());

        bool privateCreated = false;

        try
        {
            WriteNewFile(
                privatePath, privateData, true);

            privateCreated = true;

            WriteNewFile(publicPath, publicData);
        }
        catch
        {
            if (privateCreated)
                File.Delete(privatePath);

            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(
                privateData);
        }

        output.WriteLine(
            $"KEY_ID={KeyFingerprint(key)}");

        output.WriteLine("KEY_GENERATION=PASS");
    }

    private static FileStream OpenSignedArchive(
        string path)
    {
        FileStream file = new(
            path, FileMode.Open,
            FileAccess.Read, FileShare.Read);

        try
        {
            if (file.Length == 0 ||
                file.Length > SignedArchiveLimit)
            {
                throw new InvalidDataException(
                    "Invalid signed archive size.");
            }

            return file;
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private static void SignArchive(
        string archivePath,
        string privatePath,
        string signaturePath,
        TextWriter output)
    {
        using ECDsa key =
            ReadSigningKey(privatePath, true);

        using FileStream archive =
            OpenSignedArchive(archivePath);

        byte[] signature = key.SignData(
            archive,
            HashAlgorithmName.SHA256,
            SignatureFormat);

        if (signature.Length != SignatureSize)
            throw new CryptographicException(
                "Unexpected signature size.");

        WriteNewFile(signaturePath, signature);

        output.WriteLine(
            $"KEY_ID={KeyFingerprint(key)}");

        output.WriteLine(
            $"SIGNATURE_SIZE={signature.Length}");

        output.WriteLine("SIGNED=PASS");
    }

    private static string AuthenticateArchive(
        Stream archive,
        string publicPath,
        string signaturePath)
    {
        using ECDsa key =
            ReadSigningKey(publicPath, false);

        byte[] signature =
            ReadBoundedFile(
                signaturePath, SignatureSize);

        if (signature.Length != SignatureSize)
            throw new InvalidDataException(
                "Expected a 64-byte EVP signature.");

        archive.Position = 0;

        if (!key.VerifyData(
            archive,
            signature,
            HashAlgorithmName.SHA256,
            SignatureFormat))
        {
            throw new CryptographicException(
                "EVP signature verification failed.");
        }

        archive.Position = 0;

        return KeyFingerprint(key);
    }

    private static int AuthenticationCommand(
        string[] args, TextWriter output)
    {
        switch (args[1])
        {
            case "keygen":
                RequireArguments(args, 4);

                GenerateKeys(
                    args[2], args[3], output);

                return 0;

            case "sign":
                RequireArguments(args, 5);

                SignArchive(
                    args[2], args[3],
                    args[4], output);

                return 0;

            case "authenticate":
            {
                RequireArguments(args, 5);

                using FileStream archive =
                    OpenSignedArchive(args[2]);

                string fingerprint =
                    AuthenticateArchive(
                        archive, args[3], args[4]);

                output.WriteLine(
                    $"KEY_ID={fingerprint}");

                output.WriteLine(
                    "AUTHENTICATED=PASS");

                return 0;
            }

            default:
                throw new ArgumentException(
                    "Unknown authentication command.");
        }
    }

    private const int PublisherLimit = 1024;

    private static void ValidateKeyId(
        string id)
    {
        if (!Regex.IsMatch(
            id, @"\A[0-9a-f]{64}\z"))
        {
            throw new ArgumentException(
                "Invalid publisher key ID.");
        }
    }

    private static string PublisherDirectory(
        string root)
    {
        RejectLink(root);

        string directory =
            Path.Combine(root, ".publishers");

        if (Directory.Exists(directory) ||
            File.Exists(directory))
        {
            RejectLink(directory);

            if (!Directory.Exists(directory))
                throw new InvalidDataException(
                    "Invalid publisher registry.");
        }
        else
        {
            Directory.CreateDirectory(directory);

            RejectLink(directory);
        }

        return directory;
    }

    private static string PublisherPath(
        string root, string id)
    {
        ValidateKeyId(id);

        return Path.Combine(
            PublisherDirectory(root),
            id + ".pem");
    }

    private static ECDsa TrustedKey(
        string root, string id)
    {
        string path = PublisherPath(root, id);

        if (!File.Exists(path))
            throw new InvalidOperationException(
                $"Publisher is not trusted: {id}");

        RejectLink(path);

        ECDsa key = ReadSigningKey(path, false);

        try
        {
            if (KeyFingerprint(key) != id)
                throw new InvalidDataException(
                    "Publisher key identity mismatch.");

            return key;
        }
        catch
        {
            key.Dispose();

            throw;
        }
    }

    private static void AddPublisher(
        string root,
        string publicPath,
        TextWriter output)
    {
        using ECDsa key =
            ReadSigningKey(publicPath, false);

        string id = KeyFingerprint(key);

        string path = PublisherPath(root, id);

        if (File.Exists(path) ||
            Directory.Exists(path))
        {
            throw new IOException(
                "Publisher is already registered.");
        }

        int count = Directory
            .EnumerateFileSystemEntries(
                PublisherDirectory(root))
            .Take(PublisherLimit + 1)
            .Count();

        if (count >= PublisherLimit)
            throw new InvalidOperationException(
                "Publisher registry limit reached.");

        byte[] encoded =
            System.Text.Encoding.UTF8.GetBytes(
                key.ExportSubjectPublicKeyInfoPem());

        WriteNewFile(path, encoded);

        output.WriteLine($"KEY_ID={id}");

        output.WriteLine(
            $"TRUST_ADDED={id}");
    }

    private static void ListPublishers(
        string root, TextWriter output)
    {
        string directory =
            PublisherDirectory(root);

        string[] entries = Directory
            .EnumerateFileSystemEntries(directory)
            .Take(PublisherLimit + 1)
            .OrderBy(
                item => item,
                StringComparer.Ordinal)
            .ToArray();

        if (entries.Length > PublisherLimit)
            throw new InvalidDataException(
                "Publisher registry exceeds limit.");

        foreach (string entry in entries)
        {
            if (Directory.Exists(entry) ||
                Path.GetExtension(entry) != ".pem")
            {
                throw new InvalidDataException(
                    "Invalid publisher registry entry.");
            }

            string id = Path.GetFileNameWithoutExtension(
                entry);

            using ECDsa key =
                TrustedKey(root, id);

            output.WriteLine(
                $"TRUSTED={id} ALGORITHM=ECDSA-P256");
        }

        output.WriteLine(
            $"PUBLISHERS={entries.Length}");
    }

    private static int TrustCommand(
        string root,
        string[] args,
        TextWriter output)
    {
        if (args.Length < 3)
            throw new ArgumentException(
                "Usage: epkg trust add|list|remove");

        switch (args[2])
        {
            case "add":
                RequireArguments(args, 4);

                AddPublisher(
                    root, args[3], output);

                return 0;

            case "list":
                RequireArguments(args, 3);

                ListPublishers(root, output);

                return 0;

            case "remove":
            {
                RequireArguments(args, 4);

                string id = args[3];

                string path =
                    PublisherPath(root, id);

                if (!File.Exists(path))
                    throw new InvalidOperationException(
                        $"Publisher is not registered: {id}");

                RejectLink(path);

                File.Delete(path);

                output.WriteLine(
                    $"TRUST_REMOVED={id}");

                return 0;
            }

            default:
                throw new ArgumentException(
                    "Unknown publisher command.");
        }
    }

    private static void InstallTrusted(
        string root,
        string archivePath,
        string publisherId,
        string signaturePath,
        TextWriter output)
    {
        using ECDsa key =
            TrustedKey(root, publisherId);

        using FileStream archive =
            OpenSignedArchive(archivePath);

        byte[] signature = ReadBoundedFile(
            signaturePath, SignatureSize);

        if (signature.Length != SignatureSize)
            throw new InvalidDataException(
                "Expected a 64-byte EVP signature.");

        if (!key.VerifyData(
            archive,
            signature,
            HashAlgorithmName.SHA256,
            SignatureFormat))
        {
            throw new CryptographicException(
                "EVP signature verification failed.");
        }

        archive.Position = 0;

        InstallArchive(
            root, archive, output);

        output.WriteLine(
            $"KEY_ID={publisherId}");

        output.WriteLine(
            "TRUSTED_INSTALLATION=PASS");
    }

    private const int RepositoryLimit = 256;

    private const int RepositoryIndexLimit =
        1024 * 1024;

    private const string RepositoryFormat =
        "EVIX-INDEX-1";

    private const string RevisionRepositoryFormat =
        "EVIX-INDEX-2";

    internal sealed record RepositoryEntry(
        string Id,
        string Version,
        string Archive,
        long Size,
        string Sha256,
        Dictionary<string, string>? Dependencies);

    internal sealed record RepositoryIndex(
        string Format,
        string Publisher,
        RepositoryEntry[] Packages,
        [property: System.Text.Json.Serialization.JsonIgnore(
            Condition = System.Text.Json.Serialization
                .JsonIgnoreCondition.WhenWritingNull)]
        string? Repository = null,
        [property: System.Text.Json.Serialization.JsonIgnore(
            Condition = System.Text.Json.Serialization
                .JsonIgnoreCondition.WhenWritingNull)]
        long? Revision = null);

    private static string ArchiveName(
        string id, string version)
    {
        ValidateId(id);
        ValidateVersion(version);

        return $"{id}-{version}.evp";
    }

    private static void ValidateRepositoryIndex(
        RepositoryIndex index)
    {
        if (index.Format != RepositoryFormat &&
            index.Format != RevisionRepositoryFormat)
            throw new InvalidDataException(
                "Unsupported repository index format.");

        if (index.Format == RevisionRepositoryFormat)
        {
            ValidateId(index.Repository);

            if (index.Revision is null ||
                index.Revision.Value <= 0)
            {
                throw new InvalidDataException(
                    "Invalid repository revision.");
            }
        }
        else if (index.Repository is not null ||
                 index.Revision is not null)
        {
            throw new InvalidDataException(
                "Legacy index contains revision metadata.");
        }

        ValidateKeyId(index.Publisher);

        if (index.Packages is null ||
            index.Packages.Length == 0 ||
            index.Packages.Length > RepositoryLimit)
        {
            throw new InvalidDataException(
                "Invalid repository package count.");
        }

        HashSet<string> identities =
            new(StringComparer.Ordinal);

        foreach (RepositoryEntry entry in
            index.Packages)
        {
            if (entry is null)
                throw new InvalidDataException(
                    "Invalid repository entry.");

            ValidateId(entry.Id);
            ValidateVersion(entry.Version);

            ValidateDependencies(
                entry.Id, entry.Dependencies);

            string name =
                ArchiveName(
                    entry.Id, entry.Version);

            if (entry.Archive != name)
                throw new InvalidDataException(
                    "Invalid repository archive name.");

            if (entry.Size <= 0 ||
                entry.Size > SignedArchiveLimit)
            {
                throw new InvalidDataException(
                    "Invalid repository archive size.");
            }

            if (entry.Sha256 is null ||
                !Regex.IsMatch(
                    entry.Sha256,
                    @"\A[0-9a-f]{64}\z"))
            {
                throw new InvalidDataException(
                    "Invalid repository archive digest.");
            }

            if (!identities.Add(name))
                throw new InvalidDataException(
                    $"Duplicate repository entry: {name}");
        }
    }

    private static RepositoryEntry InspectArchive(
        string archivePath)
    {
        RejectLink(archivePath);

        using FileStream file =
            OpenSignedArchive(archivePath);

        long size = file.Length;

        Manifest manifest;

        using (ZipArchive archive = new(
            file, ZipArchiveMode.Read,
            leaveOpen: true))
        {
            if (archive.Entries.Count >
                FileLimit + 1)
            {
                throw new InvalidDataException(
                    "Too many archive entries.");
            }

            ZipArchiveEntry metadata =
                archive.GetEntry(ManifestName)
                ?? throw new InvalidDataException(
                    "Missing EVP manifest.");

            using Stream source =
                metadata.Open();

            manifest = ReadManifest(source);
        }

        string name = ArchiveName(
            manifest.Id, manifest.Version);

        if (Path.GetFileName(archivePath) != name)
            throw new InvalidDataException(
                $"Expected archive name: {name}");

        file.Position = 0;

        string digest = Convert.ToHexString(
            SHA256.HashData(file))
            .ToLowerInvariant();

        if (file.Length != size)
            throw new InvalidDataException(
                "Archive size changed during inspection.");

        return new RepositoryEntry(
            manifest.Id,
            manifest.Version,
            name,
            size,
            digest,
            manifest.Dependencies);
    }

    private static void BuildRepositoryIndex(
        string[] args,
        TextWriter output)
    {
        bool revised = args[2] == "build-v2";

        int firstArchive = revised ? 7 : 5;

        if (args.Length <= firstArchive ||
            args.Length - firstArchive > RepositoryLimit)
        {
            throw new ArgumentException(
                revised
                    ? "Usage: epkg repo build-v2 INDEX KEY_ID " +
                      "REPOSITORY REVISION ARCHIVE [ARCHIVE ...]"
                    : "Usage: epkg repo build INDEX " +
                      "KEY_ID ARCHIVE [ARCHIVE ...]");
        }

        string? repository = null;
        long? revision = null;

        if (revised)
        {
            repository = args[5];
            ValidateId(repository);

            if (!long.TryParse(
                    args[6],
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out long number) ||
                number <= 0)
            {
                throw new ArgumentException(
                    "Invalid repository revision.");
            }

            revision = number;
        }

        string target =
            Path.GetFullPath(args[3]);

        string publisher = args[4];

        ValidateKeyId(publisher);

        if (File.Exists(target) ||
            Directory.Exists(target))
        {
            throw new IOException(
                "Repository index already exists.");
        }

        List<RepositoryEntry> entries = new();

        for (int i = firstArchive; i < args.Length; i++)
            entries.Add(
                InspectArchive(args[i]));

        RepositoryIndex index = new(
            revised
                ? RevisionRepositoryFormat
                : RepositoryFormat,
            publisher,
            entries
                .OrderBy(
                    entry => entry.Id,
                    StringComparer.Ordinal)
                .ThenBy(
                    entry => System.Version.Parse(
                        entry.Version))
                .ToArray(),
            repository,
            revision);

        ValidateRepositoryIndex(index);

        byte[] encoded =
            JsonSerializer.SerializeToUtf8Bytes(
                index, JsonOptions);

        if (encoded.Length >
            RepositoryIndexLimit)
        {
            throw new InvalidDataException(
                "Repository index exceeds limit.");
        }

        WriteNewFile(target, encoded);

        output.WriteLine(
            $"REPOSITORY_PACKAGES={entries.Count}");

        output.WriteLine(
            $"INDEX_SIZE={encoded.Length}");

        output.WriteLine(
            $"INDEX_CREATED={target}");
    }

    private static RepositoryIndex ReadRepositoryIndex(
        string root,
        string indexPath,
        string publisherId,
        string signaturePath)
    {
        using ECDsa key =
            TrustedKey(root, publisherId);

        RejectLink(indexPath);
        RejectLink(signaturePath);

        byte[] data = ReadBoundedFile(
            indexPath, RepositoryIndexLimit);

        byte[] signature = ReadBoundedFile(
            signaturePath, SignatureSize);

        if (signature.Length != SignatureSize)
            throw new InvalidDataException(
                "Invalid repository signature size.");

        if (!key.VerifyData(
            data,
            signature,
            HashAlgorithmName.SHA256,
            SignatureFormat))
        {
            throw new CryptographicException(
                "Repository signature verification failed.");
        }

        RepositoryIndex index =
            JsonSerializer.Deserialize<RepositoryIndex>(
                data, JsonOptions)
            ?? throw new InvalidDataException(
                "Missing repository index.");

        ValidateRepositoryIndex(index);

        if (index.Publisher != publisherId)
            throw new InvalidDataException(
                "Repository publisher identity mismatch.");

        AcceptRepositoryRevision(root, index, data);

        return index;
    }

    private static void DescribeRepositoryEntry(
        RepositoryEntry entry,
        TextWriter output)
    {
        output.WriteLine(
            $"AVAILABLE={entry.Id} " +
            $"VERSION={entry.Version} " +
            $"SIZE={entry.Size}");

        output.WriteLine(
            $"ARCHIVE={entry.Archive}");

        output.WriteLine(
            $"SHA256={entry.Sha256}");

        if (entry.Dependencies is not null)
        {
            foreach (var dependency in
                entry.Dependencies.OrderBy(
                    item => item.Key,
                    StringComparer.Ordinal))
            {
                output.WriteLine(
                    $"REQUIRES={dependency.Key} " +
                    $"VERSION={dependency.Value}");
            }
        }
    }

    private static int RepositoryCommand(
        string root,
        string[] args,
        TextWriter output)
    {
        if (args.Length < 3)
            throw new ArgumentException(
                "Usage: epkg repo build|list|find");

        if (args[2] is "build" or "build-v2")
        {
            BuildRepositoryIndex(args, output);

            return 0;
        }

        if (args[2] == "install")
        {
            InstallRepositoryComponent(
                root, args, output);

            return 0;
        }

        if (args[2] is "remote-list" or
            "remote-find" or "remote-install" or
            "remote-plan" or "remote-install-tree" or
            "remote-install-tree-proof")
        {
            return RemoteRepositoryCommand(
                root, args, output);
        }

        if (args[2] == "plan")
        {
            PlanRepositoryComponent(
                root, args, output);

            return 0;
        }

        if (args[2] == "install-tree")
        {
            InstallRepositoryTree(
                root, args, output);

            return 0;
        }

        if (args[2] == "verify-tree")
        {
            VerifyRepositoryTree(root, args, output);
            return 0;
        }

        if (args[2] == "install-tree-proof")
        {
            InstallRepositoryProofTree(
                root, args, output);
            return 0;
        }

        bool find = args[2] == "find";

        if (!find && args[2] != "list")
            throw new ArgumentException(
                "Unknown repository command.");

        RequireArguments(
            args, find ? 7 : 6);

        string? id = find ? args[6] : null;

        if (id is not null)
            ValidateId(id);

        RepositoryIndex index =
            ReadRepositoryIndex(
                root,
                args[3],
                args[4],
                args[5]);

        output.WriteLine(
            $"REPOSITORY_PUBLISHER={index.Publisher}");

        int count = 0;

        foreach (RepositoryEntry entry in
            index.Packages)
        {
            if (id is not null &&
                entry.Id != id)
            {
                continue;
            }

            DescribeRepositoryEntry(
                entry, output);

            count++;
        }

        output.WriteLine(
            $"REPOSITORY_PACKAGES={count}");

        output.WriteLine(
            "INDEX_AUTHENTICATED=PASS");

        return 0;
    }

    private static RepositoryEntry SelectRepositoryEntry(
        RepositoryIndex index,
        string id,
        string version)
    {
        ValidateId(id);
        ValidateVersion(version);

        foreach (RepositoryEntry entry in
            index.Packages)
        {
            if (entry.Id == id &&
                entry.Version == version)
            {
                return entry;
            }
        }

        throw new InvalidOperationException(
            $"Repository component not found: " +
            $"{id} {version}");
    }

    private static bool SameDependencies(
        Dictionary<string, string>? first,
        Dictionary<string, string>? second)
    {
        int firstCount = first?.Count ?? 0;
        int secondCount = second?.Count ?? 0;

        if (firstCount != secondCount)
            return false;

        if (firstCount == 0)
            return true;

        foreach (var item in first!)
        {
            if (!second!.TryGetValue(
                item.Key, out string? version) ||
                version != item.Value)
            {
                return false;
            }
        }

        return true;
    }

    private static void MatchRepositoryManifest(
        Stream source,
        RepositoryEntry entry)
    {
        source.Position = 0;

        using (ZipArchive archive = new(
            source,
            ZipArchiveMode.Read,
            leaveOpen: true))
        {
            if (archive.Entries.Count >
                FileLimit + 1)
            {
                throw new InvalidDataException(
                    "Too many archive entries.");
            }

            ZipArchiveEntry metadata =
                archive.GetEntry(ManifestName)
                ?? throw new InvalidDataException(
                    "Missing EVP manifest.");

            using Stream content =
                metadata.Open();

            Manifest manifest =
                ReadManifest(content);

            if (manifest.Id != entry.Id ||
                manifest.Version != entry.Version)
            {
                throw new InvalidDataException(
                    "Repository package identity mismatch.");
            }

            if (!SameDependencies(
                manifest.Dependencies,
                entry.Dependencies))
            {
                throw new InvalidDataException(
                    "Repository dependency mismatch.");
            }
        }

        source.Position = 0;
    }

    private static void VerifyRepositoryArchive(
        Stream source,
        RepositoryEntry entry,
        ECDsa key,
        byte[] signature)
    {
        if (source.Length != entry.Size)
            throw new InvalidDataException(
                "Repository archive size mismatch.");

        source.Position = 0;

        string digest = Convert.ToHexString(
            SHA256.HashData(source))
            .ToLowerInvariant();

        if (digest != entry.Sha256)
            throw new InvalidDataException(
                "Repository archive digest mismatch.");

        if (signature.Length != SignatureSize)
            throw new InvalidDataException(
                "Invalid repository package signature size.");

        source.Position = 0;

        if (!key.VerifyData(
            source,
            signature,
            HashAlgorithmName.SHA256,
            SignatureFormat))
        {
            throw new CryptographicException(
                "Repository package signature verification failed.");
        }

        MatchRepositoryManifest(
            source, entry);

        source.Position = 0;
    }

    private static void CopyRepositoryArchive(
        Stream source,
        Stream destination,
        long expected)
    {
        byte[] buffer = new byte[65536];

        long total = 0;

        int received;

        while ((received = source.Read(
            buffer, 0, buffer.Length)) > 0)
        {
            total += received;

            if (total > expected ||
                total > SignedArchiveLimit)
            {
                throw new InvalidDataException(
                    "Repository archive exceeds expected size.");
            }

            destination.Write(
                buffer, 0, received);
        }

        if (total != expected)
            throw new InvalidDataException(
                "Incomplete repository archive.");

        destination.Flush();
        destination.Position = 0;
    }

    private static void InstallRepositoryComponent(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 8);

        string indexPath =
            Path.GetFullPath(args[3]);

        string publisherId = args[4];

        RepositoryIndex index =
            ReadRepositoryIndex(
                root,
                indexPath,
                publisherId,
                args[5]);

        RepositoryEntry entry =
            SelectRepositoryEntry(
                index, args[6], args[7]);

        string directory =
            Path.GetDirectoryName(indexPath)
            ?? throw new InvalidDataException(
                "Missing repository directory.");

        RejectLink(directory);

        string archivePath =
            Path.Combine(
                directory, entry.Archive);

        string signaturePath =
            archivePath + ".sig";

        RejectLink(archivePath);
        RejectLink(signaturePath);

        using ECDsa key =
            TrustedKey(root, publisherId);

        byte[] signature =
            ReadBoundedFile(
                signaturePath, SignatureSize);

        string temporary =
            Path.Combine(
                root,
                ".acquire-" +
                Guid.NewGuid().ToString("N"));

        bool created = false;

        try
        {
            FileStreamOptions options = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.DeleteOnClose
            };

            if (OperatingSystem.IsLinux() ||
                OperatingSystem.IsAndroid())
            {
                options.UnixCreateMode =
                    UnixFileMode.UserRead |
                    UnixFileMode.UserWrite;
            }

            using FileStream snapshot =
                new(temporary, options);

            created = true;

            using (FileStream source =
                OpenSignedArchive(archivePath))
            {
                if (source.Length != entry.Size)
                    throw new InvalidDataException(
                        "Repository archive size mismatch.");

                CopyRepositoryArchive(
                    source, snapshot, entry.Size);
            }

            VerifyRepositoryArchive(
                snapshot,
                entry,
                key,
                signature);

            output.WriteLine(
                "REPOSITORY_ARCHIVE_VERIFIED=PASS");

            InstallArchive(
                root, snapshot, output);

            output.WriteLine(
                $"REPOSITORY_PUBLISHER={publisherId}");

            output.WriteLine(
                $"ACQUIRED={entry.Id} " +
                $"VERSION={entry.Version}");

            output.WriteLine(
                "REPOSITORY_INSTALLATION=PASS");
        }
        finally
        {
            if (created &&
                File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static Uri RepositoryUri(string value)
    {
        if (!Uri.TryCreate(
            value,
            UriKind.Absolute,
            out Uri? uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new ArgumentException(
                "Expected an absolute HTTPS repository URL.");
        }

        if (!uri.AbsolutePath.EndsWith(
            "/", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "Repository URL must end with '/'.");
        }

        return uri;
    }

    private static System.Net.Http.HttpClient
        CreateRepositoryClient()
    {
        System.Net.Http.HttpClientHandler handler =
            new()
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                AutomaticDecompression =
                    System.Net.DecompressionMethods.None
            };

        return new System.Net.Http.HttpClient(
            handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
    }

    private static void DownloadRepositoryFile(
        System.Net.Http.HttpClient client,
        Uri repository,
        string name,
        Stream destination,
        long limit,
        long? expected,
        TextWriter output)
    {
        if (name.Length == 0 ||
            name.Contains('/') ||
            name.Contains('\\') ||
            name.Contains('?') ||
            name.Contains('#') ||
            name.Contains(':') ||
            name.Contains('%') ||
            name == "." ||
            name == "..")
        {
            throw new ArgumentException(
                "Invalid repository file name.");
        }

        if (limit <= 0 ||
            limit > SignedArchiveLimit)
        {
            throw new ArgumentException(
                "Invalid download limit.");
        }

        Uri uri = new(repository, name);

        using CancellationTokenSource cancellation =
            new(TimeSpan.FromSeconds(60));

        using System.Net.Http.HttpRequestMessage request =
            new(System.Net.Http.HttpMethod.Get, uri);

        using System.Net.Http.HttpResponseMessage response =
            client.Send(
                request,
                System.Net.Http.HttpCompletionOption
                    .ResponseHeadersRead,
                cancellation.Token);

        if (response.StatusCode !=
            System.Net.HttpStatusCode.OK)
        {
            throw new IOException(
                $"Repository HTTP status: " +
                $"{(int)response.StatusCode}");
        }

        if (response.Content.Headers
            .ContentEncoding.Count != 0)
        {
            throw new InvalidDataException(
                "Unexpected HTTP content encoding.");
        }

        long? declared =
            response.Content.Headers.ContentLength;

        if (declared.HasValue &&
            (declared.Value <= 0 ||
             declared.Value > limit ||
             (expected.HasValue &&
              declared.Value != expected.Value)))
        {
            throw new InvalidDataException(
                "Repository HTTP content length mismatch.");
        }

        using Stream source =
            response.Content.ReadAsStream(
                cancellation.Token);

        byte[] buffer = new byte[65536];

        long total = 0;

        while (true)
        {
            int received = source.ReadAsync(
                buffer.AsMemory(),
                cancellation.Token)
                .GetAwaiter()
                .GetResult();

            if (received == 0)
                break;

            total += received;

            if (total > limit ||
                (expected.HasValue &&
                 total > expected.Value))
            {
                throw new InvalidDataException(
                    "Repository download exceeds limit.");
            }

            destination.Write(
                buffer, 0, received);
        }

        if (total == 0 ||
            (expected.HasValue &&
             total != expected.Value) ||
            (declared.HasValue &&
             total != declared.Value))
        {
            throw new InvalidDataException(
                "Incomplete repository download.");
        }

        destination.Flush();
        destination.Position = 0;

        output.WriteLine(
            $"DOWNLOADED={name} BYTES={total}");
    }

    private static void DownloadSmallRepositoryFile(
        System.Net.Http.HttpClient client,
        Uri repository,
        string name,
        string target,
        int limit,
        int? expected,
        TextWriter output)
    {
        using MemoryStream data = new();

        DownloadRepositoryFile(
            client,
            repository,
            name,
            data,
            limit,
            expected,
            output);

        WriteNewFile(
            target, data.ToArray());
    }

    private static int RemoteRepositoryCommand(
        string root,
        string[] args,
        TextWriter output)
    {
        bool install =
            args[2] is "remote-install" or
                "remote-plan" or "remote-install-tree" or
                "remote-install-tree-proof";

        bool find =
            args[2] == "remote-find";

        RequireArguments(
            args, install ? 7 : find ? 6 : 5);

        Uri repository =
            RepositoryUri(args[3]);

        string publisherId = args[4];

        // Reject untrusted publishers before networking.
        using ECDsa key =
            TrustedKey(root, publisherId);

        string? id =
            install || find ? args[5] : null;

        if (id is not null)
            ValidateId(id);

        if (install)
            ValidateVersion(args[6]);

        RejectLink(root);

        string workspace =
            Path.Combine(
                root,
                ".remote-" +
                Guid.NewGuid().ToString("N"));

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsAndroid())
        {
            Directory.CreateDirectory(
                workspace,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(workspace);
        }

        try
        {
            using var client =
                CreateRepositoryClient();

            string indexPath =
                Path.Combine(
                    workspace, "index.json");

            string signaturePath =
                Path.Combine(
                    workspace, "index.json.sig");

            DownloadSmallRepositoryFile(
                client, repository,
                "index.json",
                indexPath,
                RepositoryIndexLimit,
                null, output);

            DownloadSmallRepositoryFile(
                client, repository,
                "index.json.sig",
                signaturePath,
                SignatureSize,
                SignatureSize, output);

            RepositoryIndex index =
                ReadRepositoryIndex(
                    root,
                    indexPath,
                    publisherId,
                    signaturePath);

            output.WriteLine(
                $"REPOSITORY_PUBLISHER={publisherId}");

            output.WriteLine(
                "INDEX_AUTHENTICATED=PASS");

            if (!install)
            {
                int count = 0;

                foreach (RepositoryEntry entry in
                    index.Packages)
                {
                    if (id is not null &&
                        entry.Id != id)
                    {
                        continue;
                    }

                    DescribeRepositoryEntry(
                        entry, output);

                    count++;
                }

                output.WriteLine(
                    $"REPOSITORY_PACKAGES={count}");

                return 0;
            }

            if (args[2] is "remote-plan" or
                "remote-install-tree" or
                "remote-install-tree-proof")
            {
                RepositoryPlan plan =
                    ResolveRepositoryPlan(
                        root, index, args[5], args[6]);

                if (args[2] == "remote-plan")
                {
                    DescribeRepositoryPlan(
                        plan, output);

                    return 0;
                }

                if (args[2] == "remote-install-tree-proof")
                {
                    ExecuteRemoteProofPlan(
                        root, index, plan,
                        client, repository, output);

                    output.WriteLine(
                        "REMOTE_PROVENANCE_TREE_INSTALLATION=PASS");

                    return 0;
                }

                ExecuteRepositoryPlan(
                    root,
                    index,
                    plan,
                    (entry, destination) =>
                    {
                        DownloadRepositoryFile(
                            client,
                            repository,
                            entry.Archive,
                            destination,
                            entry.Size,
                            entry.Size,
                            output);
                    },
                    entry =>
                    {
                        using MemoryStream data = new();

                        DownloadRepositoryFile(
                            client,
                            repository,
                            entry.Archive + ".sig",
                            data,
                            SignatureSize,
                            SignatureSize,
                            output);

                        return data.ToArray();
                    },
                    output);

                output.WriteLine(
                    "REMOTE_TREE_INSTALLATION=PASS");

                return 0;
            }

            RepositoryEntry selected =
                SelectRepositoryEntry(
                    index, args[5], args[6]);

            if (Directory.Exists(
                PackagePath(root, selected.Id)))
            {
                throw new InvalidOperationException(
                    "Package already installed.");
            }

            string packageSignature =
                Path.Combine(
                    workspace,
                    selected.Archive + ".sig");

            DownloadSmallRepositoryFile(
                client, repository,
                selected.Archive + ".sig",
                packageSignature,
                SignatureSize,
                SignatureSize, output);

            byte[] signature =
                ReadBoundedFile(
                    packageSignature,
                    SignatureSize);

            string snapshotPath =
                Path.Combine(
                    workspace,
                    selected.Archive);

            FileStreamOptions options = new()
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.None,
                Options = FileOptions.DeleteOnClose
            };

            if (OperatingSystem.IsLinux() ||
                OperatingSystem.IsAndroid())
            {
                options.UnixCreateMode =
                    UnixFileMode.UserRead |
                    UnixFileMode.UserWrite;
            }

            using FileStream snapshot =
                new(snapshotPath, options);

            DownloadRepositoryFile(
                client,
                repository,
                selected.Archive,
                snapshot,
                selected.Size,
                selected.Size,
                output);

            VerifyRepositoryArchive(
                snapshot,
                selected,
                key,
                signature);

            output.WriteLine(
                "REPOSITORY_ARCHIVE_VERIFIED=PASS");

            InstallArchive(
                root,
                snapshot,
                output);

            output.WriteLine(
                $"ACQUIRED={selected.Id} " +
                $"VERSION={selected.Version}");

            output.WriteLine(
                "REMOTE_INSTALLATION=PASS");

            return 0;
        }
        finally
        {
            Directory.Delete(
                workspace, recursive: true);
        }
    }

    private const int ResolutionDepthLimit = 64;

    private sealed record PlanEntry(
        RepositoryEntry Package,
        bool Installed);

    private sealed record RepositoryPlan(
        PlanEntry[] Entries,
        long ArchiveBytes,
        int RequiredPackages);

    private static RepositoryPlan ResolveRepositoryPlan(
        string root,
        RepositoryIndex index,
        string id,
        string version)
    {
        ValidateId(id);
        ValidateVersion(version);

        Dictionary<string, string> selected =
            new(StringComparer.Ordinal);

        HashSet<string> active =
            new(StringComparer.Ordinal);

        HashSet<string> completed =
            new(StringComparer.Ordinal);

        List<PlanEntry> order = new();

        long archiveBytes = 0;
        int requiredPackages = 0;

        void Visit(
            string component,
            string requiredVersion,
            int depth)
        {
            if (depth > ResolutionDepthLimit)
                throw new InvalidDataException(
                    "Dependency resolution depth exceeded.");

            if (selected.TryGetValue(
                component, out string? previous))
            {
                if (previous != requiredVersion)
                {
                    throw new InvalidOperationException(
                        $"Repository version conflict: " +
                        $"{component}; " +
                        $"selected={previous}; " +
                        $"required={requiredVersion}");
                }
            }
            else
            {
                if (selected.Count >= RepositoryLimit)
                    throw new InvalidDataException(
                        "Dependency resolution limit exceeded.");

                selected.Add(
                    component, requiredVersion);
            }

            if (active.Contains(component))
                throw new InvalidDataException(
                    $"Repository dependency cycle: {component}");

            if (completed.Contains(component))
                return;

            RepositoryEntry entry =
                SelectRepositoryEntry(
                    index, component, requiredVersion);

            active.Add(component);

            try
            {
                string directory =
                    PackagePath(root, component);

                bool installed =
                    Directory.Exists(directory);

                if (installed)
                {
                    RejectLink(directory);

                    Manifest manifest =
                        InstalledManifest(
                            directory, component);

                    if (manifest.Version !=
                        requiredVersion)
                    {
                        throw new InvalidOperationException(
                            $"Installed version conflict: " +
                            $"{component}; " +
                            $"required={requiredVersion}; " +
                            $"installed={manifest.Version}");
                    }

                    if (!SameDependencies(
                        manifest.Dependencies,
                        entry.Dependencies))
                    {
                        throw new InvalidDataException(
                            $"Installed dependency mismatch: " +
                            $"{component}");
                    }

                    Verify(directory, component);
                }
                else if (File.Exists(directory))
                {
                    throw new InvalidDataException(
                        $"Invalid package destination: " +
                        $"{component}");
                }

                if (entry.Dependencies is not null)
                {
                    foreach (var dependency in
                        entry.Dependencies.OrderBy(
                            item => item.Key,
                            StringComparer.Ordinal))
                    {
                        Visit(
                            dependency.Key,
                            dependency.Value,
                            depth + 1);
                    }
                }

                if (!installed)
                {
                    archiveBytes = checked(
                        archiveBytes + entry.Size);

                    requiredPackages++;
                }

                order.Add(
                    new PlanEntry(entry, installed));

                completed.Add(component);
            }
            finally
            {
                active.Remove(component);
            }
        }

        Visit(id, version, 0);

        return new RepositoryPlan(
            order.ToArray(),
            archiveBytes,
            requiredPackages);
    }

    private static void DescribeRepositoryPlan(
        RepositoryPlan plan,
        TextWriter output)
    {
        int position = 0;

        foreach (PlanEntry item in plan.Entries)
        {
            position++;

            RepositoryEntry entry =
                item.Package;

            string action = item.Installed
                ? "KEEP"
                : "ACQUIRE";

            output.WriteLine(
                $"PLAN={position} " +
                $"ID={entry.Id} " +
                $"VERSION={entry.Version} " +
                $"ACTION={action} " +
                $"SIZE={entry.Size}");
        }

        output.WriteLine(
            $"PLAN_PACKAGES={plan.Entries.Length}");

        output.WriteLine(
            $"PLAN_REQUIRED={plan.RequiredPackages}");

        output.WriteLine(
            $"PLAN_INSTALLED=" +
            $"{plan.Entries.Length - plan.RequiredPackages}");

        output.WriteLine(
            $"PLAN_ARCHIVE_BYTES={plan.ArchiveBytes}");

        output.WriteLine(
            $"PLAN_PACKAGE_SIGNATURE_BYTES=" +
            $"{plan.RequiredPackages * SignatureSize}");

        output.WriteLine(
            "PLAN_RESOLUTION=PASS");
    }

    private static void PlanRepositoryComponent(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 8);

        RepositoryIndex index =
            ReadRepositoryIndex(
                root,
                args[3],
                args[4],
                args[5]);

        RepositoryPlan plan =
            ResolveRepositoryPlan(
                root, index, args[6], args[7]);

        output.WriteLine(
            $"REPOSITORY_PUBLISHER={index.Publisher}");

        output.WriteLine(
            "INDEX_AUTHENTICATED=PASS");

        DescribeRepositoryPlan(plan, output);
    }

    private const long BatchArchiveLimit =
        512L * 1024 * 1024;

    private static void ExecuteRepositoryPlan(
        string root,
        RepositoryIndex index,
        RepositoryPlan plan,
        Action<RepositoryEntry, Stream> acquire,
        Func<RepositoryEntry, byte[]> signatureProvider,
        TextWriter output,
        Func<RepositoryEntry, Stream, Action<string>>?
            prepareProvenance = null)
    {
        if (plan.ArchiveBytes > BatchArchiveLimit)
        {
            throw new InvalidDataException(
                "Repository acquisition exceeds batch limit.");
        }

        DescribeRepositoryPlan(plan, output);

        if (plan.RequiredPackages == 0)
        {
            output.WriteLine("BATCH_VERIFIED=0");
            output.WriteLine("BATCH_INSTALLED=0");
            output.WriteLine("BATCH_INSTALLATION=PASS");
            return;
        }

        using ECDsa key =
            TrustedKey(root, index.Publisher);

        RejectLink(root);

        string workspace =
            Path.Combine(
                root,
                ".batch-" +
                Guid.NewGuid().ToString("N"));

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsAndroid())
        {
            Directory.CreateDirectory(
                workspace,
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite |
                UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(workspace);
        }

        List<(RepositoryEntry Entry, FileStream Snapshot,
            Action<string>? PrepareStage)>
            verified = new();

        List<string> attempted = new();

        try
        {
            // Phase 1: acquire and authenticate
            // every missing archive before installation.

            foreach (PlanEntry item in plan.Entries)
            {
                if (item.Installed)
                    continue;

                RepositoryEntry entry = item.Package;

                string target =
                    Path.Combine(
                        workspace, entry.Archive);

                FileStreamOptions options = new()
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.ReadWrite,
                    Share = FileShare.None,
                    Options = FileOptions.DeleteOnClose
                };

                if (OperatingSystem.IsLinux() ||
                    OperatingSystem.IsAndroid())
                {
                    options.UnixCreateMode =
                        UnixFileMode.UserRead |
                        UnixFileMode.UserWrite;
                }

                FileStream snapshot =
                    new(target, options);

                try
                {
                    acquire(entry, snapshot);

                    byte[] signature =
                        signatureProvider(entry);

                    VerifyRepositoryArchive(
                        snapshot,
                        entry,
                        key,
                        signature);

                    verified.Add(
                        (entry, snapshot,
                         prepareProvenance?.Invoke(
                             entry, snapshot)));

                    output.WriteLine(
                        $"BATCH_ARCHIVE_VERIFIED={entry.Id} " +
                        $"VERSION={entry.Version}");
                }
                catch
                {
                    snapshot.Dispose();
                    throw;
                }
            }

            output.WriteLine(
                $"BATCH_VERIFIED={verified.Count}");

            string journal = BeginTransaction(
                root,
                verified.Select(
                    item => item.Entry.Id).ToArray());

            output.WriteLine(
                $"TRANSACTION_PREPARED={verified.Count}");

            // Phase 2: install in topological order.
            // Keep the existing package-store lock.

            try
            {
                foreach (var item in verified)
                {
                    string directory =
                        PackagePath(
                            root, item.Entry.Id);

                    if (Directory.Exists(directory) ||
                        File.Exists(directory))
                    {
                        throw new InvalidOperationException(
                            "Package destination already exists.");
                    }

                    attempted.Add(item.Entry.Id);

                    item.Snapshot.Position = 0;

                    InstallArchive(
                        root,
                        item.Snapshot,
                        output,
                        item.PrepareStage);

                    output.WriteLine(
                        $"BATCH_ACQUIRED={item.Entry.Id} " +
                        $"VERSION={item.Entry.Version}");
                }

                // Final integrity check before reporting
                // successful completion of the batch.

                foreach (PlanEntry item in plan.Entries)
                {
                    Verify(
                        PackagePath(
                            root, item.Package.Id),
                        item.Package.Id);

                    if (prepareProvenance is not null)
                    {
                        RequireRepositoryProvenance(
                            root, index.Publisher,
                            item.Package);
                    }
                }
            }
            catch (Exception installationError)
            {
                List<Exception> rollbackErrors = new();

                for (int i = attempted.Count - 1;
                     i >= 0; i--)
                {
                    string id = attempted[i];

                    try
                    {
                        string directory =
                            PackagePath(root, id);

                        if (Directory.Exists(directory))
                        {
                            RejectLink(directory);

                            Directory.Delete(
                                directory,
                                recursive: true);

                            output.WriteLine(
                                $"BATCH_ROLLBACK_REMOVED={id}");
                        }
                    }
                    catch (Exception rollbackError)
                    {
                        rollbackErrors.Add(rollbackError);
                    }
                }

                if (rollbackErrors.Count != 0)
                {
                    rollbackErrors.Insert(
                        0, installationError);

                    throw new AggregateException(
                        "Repository batch rollback incomplete.",
                        rollbackErrors);
                }

                CompleteTransaction(journal);

                output.WriteLine(
                    "TRANSACTION_ROLLBACK=PASS");

                output.WriteLine(
                    "BATCH_ROLLBACK=PASS");

                throw;
            }

            CompleteTransaction(journal);

            output.WriteLine(
                "TRANSACTION_COMMITTED=PASS");

            output.WriteLine(
                $"BATCH_INSTALLED={verified.Count}");

            output.WriteLine(
                "BATCH_INSTALLATION=PASS");
        }
        finally
        {
            foreach (var item in verified)
                item.Snapshot.Dispose();

            Directory.Delete(
                workspace, recursive: true);
        }
    }

    private static void InstallRepositoryTree(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 8);

        string indexPath =
            Path.GetFullPath(args[3]);

        RepositoryIndex index =
            ReadRepositoryIndex(
                root,
                indexPath,
                args[4],
                args[5]);

        RepositoryPlan plan =
            ResolveRepositoryPlan(
                root,
                index,
                args[6],
                args[7]);

        string directory =
            Path.GetDirectoryName(indexPath)
            ?? throw new InvalidDataException(
                "Missing repository directory.");

        RejectLink(directory);

        output.WriteLine(
            $"REPOSITORY_PUBLISHER={index.Publisher}");

        output.WriteLine(
            "INDEX_AUTHENTICATED=PASS");

        ExecuteRepositoryPlan(
            root,
            index,
            plan,
            (entry, destination) =>
            {
                string path =
                    Path.Combine(
                        directory, entry.Archive);

                RejectLink(path);

                using FileStream source =
                    OpenSignedArchive(path);

                if (source.Length != entry.Size)
                    throw new InvalidDataException(
                        "Repository archive size mismatch.");

                CopyRepositoryArchive(
                    source,
                    destination,
                    entry.Size);
            },
            entry =>
            {
                string path =
                    Path.Combine(
                        directory,
                        entry.Archive + ".sig");

                RejectLink(path);

                return ReadBoundedFile(
                    path, SignatureSize);
            },
            output);
    }

    private const string ProofFormat =
        "EVIX-PROVENANCE-1";

    private const int ProofLimit =
        ManifestLimit + 4096;

    private sealed record ProvenanceProof(
        string Format,
        string Publisher,
        long ArchiveSize,
        string ArchiveSha256,
        Manifest Component);

    private static string StreamDigest(Stream stream)
    {
        stream.Position = 0;

        string digest =
            Convert.ToHexString(
                SHA256.HashData(stream))
            .ToLowerInvariant();

        stream.Position = 0;

        return digest;
    }

    private static Manifest ReadProofArchive(
        Stream snapshot)
    {
        snapshot.Position = 0;

        using ZipArchive archive = new(
            snapshot,
            ZipArchiveMode.Read,
            leaveOpen: true);

        Dictionary<string, ZipArchiveEntry> entries =
            new(StringComparer.Ordinal);

        foreach (ZipArchiveEntry entry in
            archive.Entries)
        {
            if (entries.Count >= FileLimit + 1 ||
                !entries.TryAdd(
                    entry.FullName, entry))
            {
                throw new InvalidDataException(
                    "Invalid archive entry inventory.");
            }
        }

        if (!entries.TryGetValue(
            ManifestName, out ZipArchiveEntry? metadata) ||
            metadata.Length > ManifestLimit)
        {
            throw new InvalidDataException(
                "Invalid provenance archive manifest.");
        }

        Manifest manifest;

        using (Stream source = metadata.Open())
        {
            manifest = ReadManifest(source);
        }

        if (manifest.Format == Format)
        {
            if (entries.Count != 2 ||
                !entries.TryGetValue(
                    PayloadName,
                    out ZipArchiveEntry? payload) ||
                payload.Length != manifest.Size)
            {
                throw new InvalidDataException(
                    "Invalid provenance payload.");
            }

            using Stream source = payload.Open();

            RequireIntegrity(
                manifest,
                CopyPayload(source, Stream.Null));
        }
        else
        {
            FileRecord[] files = manifest.Files!;

            if (entries.Count != files.Length + 1)
                throw new InvalidDataException(
                    "Invalid provenance file inventory.");

            foreach (FileRecord record in files)
            {
                if (!entries.TryGetValue(
                    TreeName + "/" + record.Path,
                    out ZipArchiveEntry? entry) ||
                    entry.Length != record.Size)
                {
                    throw new InvalidDataException(
                        "Invalid provenance file entry.");
                }

                using Stream source = entry.Open();

                var actual =
                    CopyPayload(source, Stream.Null);

                if (actual.Size != record.Size ||
                    actual.Digest != record.Sha256)
                {
                    throw new InvalidDataException(
                        "Provenance file integrity mismatch.");
                }
            }
        }

        return manifest;
    }

    private static void ValidateProof(
        ProvenanceProof proof)
    {
        if (proof.Format != ProofFormat)
            throw new InvalidDataException(
                "Unsupported provenance format.");

        ValidateKeyId(proof.Publisher);

        if (proof.ArchiveSize <= 0 ||
            proof.ArchiveSize > SignedArchiveLimit ||
            proof.ArchiveSha256 is null ||
            !Regex.IsMatch(
                proof.ArchiveSha256,
                @"\A[0-9a-f]{64}\z") ||
            proof.Component is null)
        {
            throw new InvalidDataException(
                "Invalid provenance proof.");
        }

        ValidateManifest(proof.Component);
    }

    private static bool SameManifest(
        Manifest first, Manifest second)
    {
        if (first.Format != second.Format ||
            first.Id != second.Id ||
            first.Version != second.Version ||
            first.Size != second.Size ||
            first.Sha256 != second.Sha256 ||
            !SameDependencies(
                first.Dependencies,
                second.Dependencies))
        {
            return false;
        }

        if (first.Files is null ||
            second.Files is null)
        {
            return first.Files is null &&
                   second.Files is null;
        }

        return first.Files.SequenceEqual(
            second.Files);
    }

    private static void CreateProvenanceProof(
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 6);

        string archivePath =
            Path.GetFullPath(args[2]);

        string proofPath =
            Path.GetFullPath(args[4]);

        string signaturePath =
            Path.GetFullPath(args[5]);

        if (proofPath == signaturePath ||
            File.Exists(proofPath) ||
            Directory.Exists(proofPath) ||
            File.Exists(signaturePath) ||
            Directory.Exists(signaturePath))
        {
            throw new IOException(
                "Provenance destination already exists.");
        }

        RejectLink(archivePath);

        using ECDsa key =
            ReadSigningKey(args[3], true);

        using FileStream source =
            OpenSignedArchive(archivePath);

        // A private temporary snapshot binds archive
        // inspection and hashing to identical bytes.

        string temporary = Path.Combine(
            Path.GetTempPath(),
            ".evix-proof-" +
            Guid.NewGuid().ToString("N"));

        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose
        };

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsAndroid())
        {
            options.UnixCreateMode =
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite;
        }

        using FileStream snapshot =
            new(temporary, options);

        CopyRepositoryArchive(
            source, snapshot, source.Length);

        Manifest manifest =
            ReadProofArchive(snapshot);

        ProvenanceProof proof = new(
            ProofFormat,
            KeyFingerprint(key),
            snapshot.Length,
            StreamDigest(snapshot),
            manifest);

        ValidateProof(proof);

        byte[] data =
            JsonSerializer.SerializeToUtf8Bytes(
                proof, JsonOptions);

        if (data.Length > ProofLimit)
            throw new InvalidDataException(
                "Provenance proof exceeds size limit.");

        byte[] signature = key.SignData(
            data,
            HashAlgorithmName.SHA256,
            SignatureFormat);

        if (signature.Length != SignatureSize)
            throw new CryptographicException(
                "Invalid provenance signature size.");

        WriteNewFile(proofPath, data);

        try
        {
            WriteNewFile(signaturePath, signature);
        }
        catch
        {
            File.Delete(proofPath);
            throw;
        }

        output.WriteLine(
            $"PROOF_COMPONENT={manifest.Id} " +
            $"VERSION={manifest.Version}");

        output.WriteLine(
            $"PROOF_PUBLISHER={proof.Publisher}");

        output.WriteLine(
            $"PROOF_ARCHIVE_SHA256={proof.ArchiveSha256}");

        output.WriteLine(
            $"PROOF_BYTES={data.Length}");

        output.WriteLine(
            $"PROOF_SIGNATURE_BYTES={signature.Length}");

        output.WriteLine("PROOF_CREATION=PASS");
    }

    private static ProvenanceProof ReadProvenanceProof(
        string root,
        string proofPath,
        string publisher,
        string signaturePath)
    {
        using ECDsa key =
            TrustedKey(root, publisher);

        RejectLink(proofPath);
        RejectLink(signaturePath);

        byte[] data =
            ReadBoundedFile(proofPath, ProofLimit);

        byte[] signature =
            ReadBoundedFile(
                signaturePath, SignatureSize);

        return AuthenticateProof(
            key, publisher, data, signature);
    }

    private static ProvenanceProof AuthenticateProof(
        ECDsa key,
        string publisher,
        byte[] data,
        byte[] signature)
    {
        if (signature.Length != SignatureSize ||
            !key.VerifyData(
                data,
                signature,
                HashAlgorithmName.SHA256,
                SignatureFormat))
        {
            throw new CryptographicException(
                "Provenance signature verification failed.");
        }

        ProvenanceProof proof =
            JsonSerializer.Deserialize<ProvenanceProof>(
                data, JsonOptions)
            ?? throw new InvalidDataException(
                "Missing provenance proof.");

        ValidateProof(proof);

        if (proof.Publisher != publisher)
            throw new CryptographicException(
                "Provenance publisher identity mismatch.");

        return proof;
    }

    private static void VerifyInstalledProvenance(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 6);

        string id = args[2];

        ValidateId(id);

        ProvenanceProof proof =
            ReadProvenanceProof(
                root, args[3], args[4], args[5]);

        string directory = PackagePath(root, id);

        RejectLink(directory);

        RejectLink(
            Path.Combine(directory, ManifestName));

        Manifest installed =
            Verify(directory, id);

        if (!SameManifest(
            installed, proof.Component))
        {
            throw new InvalidDataException(
                "Installed provenance manifest mismatch.");
        }

        output.WriteLine(
            $"PROVENANCE_COMPONENT={id} " +
            $"VERSION={installed.Version}");

        output.WriteLine(
            $"PROVENANCE_PUBLISHER={proof.Publisher}");

        output.WriteLine(
            $"PROVENANCE_ARCHIVE_SHA256=" +
            proof.ArchiveSha256);

        output.WriteLine(
            "PROVENANCE_VERIFICATION=PASS");
    }

    private const string StoredProofName =
        "provenance.evpp";

    private const string StoredProofSignatureName =
        "provenance.evpp.sig";

    private static void InstallWithProvenance(
        string root,
        string[] args,
        TextWriter output,
        bool upgrade = false)
    {
        RequireArguments(args, 6);

        using ECDsa key =
            TrustedKey(root, args[4]);

        RejectLink(args[2]);
        RejectLink(args[3]);
        RejectLink(args[5]);

        byte[] data =
            ReadBoundedFile(args[3], ProofLimit);

        byte[] signature =
            ReadBoundedFile(args[5], SignatureSize);

        ProvenanceProof proof =
            AuthenticateProof(
                key, args[4], data, signature);

        using FileStream source =
            OpenSignedArchive(args[2]);

        if (source.Length != proof.ArchiveSize)
            throw new InvalidDataException(
                "Provenance archive size mismatch.");

        RejectLink(root);

        string temporary = Path.Combine(
            root,
            ".proof-" +
            Guid.NewGuid().ToString("N"));

        FileStreamOptions options = new()
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.DeleteOnClose
        };

        if (OperatingSystem.IsLinux() ||
            OperatingSystem.IsAndroid())
        {
            options.UnixCreateMode =
                UnixFileMode.UserRead |
                UnixFileMode.UserWrite;
        }

        using FileStream snapshot =
            new(temporary, options);

        CopyRepositoryArchive(
            source, snapshot, proof.ArchiveSize);

        if (snapshot.Length != proof.ArchiveSize ||
            StreamDigest(snapshot) != proof.ArchiveSha256)
        {
            throw new InvalidDataException(
                "Provenance archive digest mismatch.");
        }

        Manifest manifest =
            ReadProofArchive(snapshot);

        if (!SameManifest(manifest, proof.Component))
            throw new InvalidDataException(
                "Provenance archive manifest mismatch.");

        snapshot.Position = 0;

        Action<string> storeProof = stage =>
            {
                WriteNewFile(
                    Path.Combine(stage, StoredProofName),
                    data);

                WriteNewFile(
                    Path.Combine(
                        stage, StoredProofSignatureName),
                    signature);
            };

        if (upgrade)
        {
            UpgradeArchive(
                root, snapshot, output,
                proof, storeProof);

            output.WriteLine(
                $"PROVENANCE_STORED={manifest.Id}");

            output.WriteLine(
                "PROVENANCE_UPGRADE=PASS");

            return;
        }

        InstallArchive(
            root, snapshot, output, storeProof);

        output.WriteLine(
            $"PROVENANCE_STORED={manifest.Id}");

        output.WriteLine(
            "PROVENANCE_INSTALLATION=PASS");
    }

    private static void VerifyStoredProvenance(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 4);

        string directory = PackagePath(root, args[2]);

        RejectLink(directory);

        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException(
                "Package not installed.");

        string proof =
            Path.Combine(directory, StoredProofName);

        string signature =
            Path.Combine(
                directory, StoredProofSignatureName);

        if (!File.Exists(proof) || !File.Exists(signature))
            throw new InvalidDataException(
                "Stored provenance is unavailable.");

        VerifyInstalledProvenance(
            root,
            new[] { "epkg", "provenance", args[2],
                proof, args[3], signature },
            output);

        output.WriteLine(
            "STORED_PROVENANCE_VERIFICATION=PASS");
    }

    private static void RequireRepositoryProvenance(
        string root,
        string publisher,
        RepositoryEntry entry)
    {
        string directory = PackagePath(root, entry.Id);

        RejectLink(directory);

        string proofPath =
            Path.Combine(directory, StoredProofName);

        string signaturePath =
            Path.Combine(directory, StoredProofSignatureName);

        if (!File.Exists(proofPath) ||
            !File.Exists(signaturePath))
        {
            throw new InvalidDataException(
                $"Repository provenance unavailable: {entry.Id}");
        }

        ProvenanceProof proof =
            ReadProvenanceProof(
                root, proofPath, publisher, signaturePath);

        if (proof.ArchiveSize != entry.Size ||
            proof.ArchiveSha256 != entry.Sha256)
        {
            throw new InvalidDataException(
                $"Repository provenance archive mismatch: {entry.Id}");
        }

        if (proof.Component.Id != entry.Id ||
            proof.Component.Version != entry.Version ||
            !SameDependencies(
                proof.Component.Dependencies,
                entry.Dependencies))
        {
            throw new InvalidDataException(
                $"Repository provenance identity mismatch: {entry.Id}");
        }

        RejectLink(
            Path.Combine(directory, ManifestName));

        Manifest installed =
            Verify(directory, entry.Id);

        if (!SameManifest(installed, proof.Component))
        {
            throw new InvalidDataException(
                $"Repository provenance manifest mismatch: {entry.Id}");
        }
    }

    private static void VerifyRepositoryTree(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 8);

        RepositoryIndex index =
            ReadRepositoryIndex(
                root, args[3], args[4], args[5]);

        RepositoryPlan plan =
            ResolveRepositoryPlan(
                root, index, args[6], args[7]);

        if (plan.RequiredPackages != 0)
        {
            throw new InvalidOperationException(
                "Repository provenance requires a fully installed graph.");
        }

        foreach (PlanEntry item in plan.Entries)
        {
            RequireRepositoryProvenance(
                root, index.Publisher, item.Package);
        }

        foreach (PlanEntry item in plan.Entries)
        {
            output.WriteLine(
                $"PROVENANCE_VERIFIED={item.Package.Id} " +
                $"VERSION={item.Package.Version}");
        }

        output.WriteLine(
            $"PROVENANCE_PACKAGES={plan.Entries.Length}");

        output.WriteLine(
            $"PROVENANCE_PUBLISHER={index.Publisher}");

        output.WriteLine(
            "REPOSITORY_PROVENANCE=PASS");
    }

    private static Action<string> PrepareRepositoryProof(
        ECDsa key,
        string publisher,
        RepositoryEntry entry,
        Stream snapshot,
        byte[] data,
        byte[] signature)
    {
        ProvenanceProof proof =
            AuthenticateProof(
                key, publisher, data, signature);

        if (proof.ArchiveSize != entry.Size ||
            proof.ArchiveSha256 != entry.Sha256 ||
            snapshot.Length != proof.ArchiveSize ||
            StreamDigest(snapshot) != proof.ArchiveSha256)
        {
            throw new InvalidDataException(
                $"Repository provenance archive mismatch: {entry.Id}");
        }

        Manifest manifest =
            ReadProofArchive(snapshot);

        if (!SameManifest(manifest, proof.Component) ||
            manifest.Id != entry.Id ||
            manifest.Version != entry.Version ||
            !SameDependencies(
                manifest.Dependencies, entry.Dependencies))
        {
            throw new InvalidDataException(
                $"Repository provenance manifest mismatch: {entry.Id}");
        }

        snapshot.Position = 0;

        return stage =>
        {
            WriteNewFile(
                Path.Combine(stage, StoredProofName),
                data);

            WriteNewFile(
                Path.Combine(stage, StoredProofSignatureName),
                signature);
        };
    }

    private static byte[] ReadRepositorySidecar(
        string directory,
        string name,
        int limit)
    {
        string path = Path.Combine(directory, name);

        RejectLink(path);

        return ReadBoundedFile(path, limit);
    }

    private static void InstallRepositoryProofTree(
        string root,
        string[] args,
        TextWriter output)
    {
        RequireArguments(args, 8);

        string indexPath =
            Path.GetFullPath(args[3]);

        RepositoryIndex index =
            ReadRepositoryIndex(
                root, indexPath, args[4], args[5]);

        RepositoryPlan plan =
            ResolveRepositoryPlan(
                root, index, args[6], args[7]);

        // Verify all KEEP components before acquisition.
        foreach (PlanEntry item in plan.Entries)
        {
            if (item.Installed)
            {
                RequireRepositoryProvenance(
                    root, index.Publisher, item.Package);
            }
        }

        string directory =
            Path.GetDirectoryName(indexPath)
            ?? throw new InvalidDataException(
                "Missing repository directory.");

        RejectLink(directory);

        using ECDsa key =
            TrustedKey(root, index.Publisher);

        output.WriteLine(
            $"REPOSITORY_PUBLISHER={index.Publisher}");

        output.WriteLine("INDEX_AUTHENTICATED=PASS");
        output.WriteLine("PROVENANCE_POLICY=STRICT");

        ExecuteRepositoryPlan(
            root,
            index,
            plan,
            (entry, destination) =>
            {
                string path =
                    Path.Combine(directory, entry.Archive);

                RejectLink(path);

                using FileStream source =
                    OpenSignedArchive(path);

                if (source.Length != entry.Size)
                    throw new InvalidDataException(
                        "Repository archive size mismatch.");

                CopyRepositoryArchive(
                    source, destination, entry.Size);
            },
            entry => ReadRepositorySidecar(
                directory,
                entry.Archive + ".sig",
                SignatureSize),
            output,
            (entry, snapshot) =>
            {
                byte[] data = ReadRepositorySidecar(
                    directory,
                    entry.Archive + ".evpp",
                    ProofLimit);

                byte[] signature = ReadRepositorySidecar(
                    directory,
                    entry.Archive + ".evpp.sig",
                    SignatureSize);

                Action<string> prepare =
                    PrepareRepositoryProof(
                        key, index.Publisher,
                        entry, snapshot,
                        data, signature);

                output.WriteLine(
                    $"BATCH_PROVENANCE_VERIFIED={entry.Id}");

                return prepare;
            });

        output.WriteLine(
            "PROVENANCE_TREE_INSTALLATION=PASS");
    }

    private static byte[] DownloadRepositorySidecar(
        System.Net.Http.HttpClient client,
        Uri repository,
        string name,
        int limit,
        int? expected,
        TextWriter output)
    {
        using MemoryStream data = new();

        DownloadRepositoryFile(
            client,
            repository,
            name,
            data,
            limit,
            expected,
            output);

        return data.ToArray();
    }

    private static void ExecuteRemoteProofPlan(
        string root,
        RepositoryIndex index,
        RepositoryPlan plan,
        System.Net.Http.HttpClient client,
        Uri repository,
        TextWriter output)
    {
        foreach (PlanEntry item in plan.Entries)
        {
            if (item.Installed)
            {
                RequireRepositoryProvenance(
                    root, index.Publisher, item.Package);
            }
        }

        using ECDsa key =
            TrustedKey(root, index.Publisher);

        output.WriteLine("PROVENANCE_POLICY=STRICT");

        ExecuteRepositoryPlan(
            root,
            index,
            plan,
            (entry, destination) =>
            {
                DownloadRepositoryFile(
                    client,
                    repository,
                    entry.Archive,
                    destination,
                    entry.Size,
                    entry.Size,
                    output);
            },
            entry => DownloadRepositorySidecar(
                client,
                repository,
                entry.Archive + ".sig",
                SignatureSize,
                SignatureSize,
                output),
            output,
            (entry, snapshot) =>
            {
                byte[] data = DownloadRepositorySidecar(
                    client,
                    repository,
                    entry.Archive + ".evpp",
                    ProofLimit,
                    null,
                    output);

                byte[] signature = DownloadRepositorySidecar(
                    client,
                    repository,
                    entry.Archive + ".evpp.sig",
                    SignatureSize,
                    SignatureSize,
                    output);

                Action<string> prepare =
                    PrepareRepositoryProof(
                        key, index.Publisher,
                        entry, snapshot,
                        data, signature);

                output.WriteLine(
                    $"BATCH_PROVENANCE_VERIFIED={entry.Id}");

                return prepare;
            });
    }

    private const int RevisionStateLimit = 1024;

    private sealed record RevisionState(
        long Revision,
        string Sha256);

    private static void RequireRevisionDirectory(
        string directory)
    {
        if (Directory.Exists(directory) ||
            File.Exists(directory))
        {
            RejectLink(directory);
        }

        Directory.CreateDirectory(directory);
        RejectLink(directory);
    }

    private static RevisionState ReadRevisionState(
        string path)
    {
        RejectLink(path);

        byte[] data =
            ReadBoundedFile(
                path, RevisionStateLimit);

        RevisionState state =
            JsonSerializer.Deserialize<RevisionState>(
                data, JsonOptions)
            ?? throw new InvalidDataException(
                "Missing repository revision state.");

        if (state.Revision <= 0 ||
            state.Sha256 is null ||
            !Regex.IsMatch(
                state.Sha256,
                @"\A[0-9a-f]{64}\z"))
        {
            throw new InvalidDataException(
                "Invalid repository revision state.");
        }

        return state;
    }

    private static void PublishRevisionState(
        string directory,
        string destination,
        RevisionState state)
    {
        byte[] data =
            JsonSerializer.SerializeToUtf8Bytes(
                state, JsonOptions);

        string temporary = Path.Combine(
            directory,
            ".revision-" +
            Guid.NewGuid().ToString("N"));

        try
        {
            WriteNewFile(temporary, data);

            File.Move(
                temporary,
                destination,
                overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static void AcceptRepositoryRevision(
        string root,
        RepositoryIndex index,
        byte[] authenticatedData)
    {
        string? expectedRepository =
            Environment.GetEnvironmentVariable(
                "EVIX_REPOSITORY_ID");

        if (expectedRepository is not null)
            ValidateId(expectedRepository);

        RejectLink(root);

        string revisions =
            Path.Combine(root, ".revisions");

        if (Directory.Exists(revisions) ||
            File.Exists(revisions))
        {
            RejectLink(revisions);
        }

        if (File.Exists(revisions))
            throw new InvalidDataException(
                "Invalid repository revision directory.");

        string publisherDirectory =
            Path.Combine(
                revisions, index.Publisher);

        if (Directory.Exists(publisherDirectory) ||
            File.Exists(publisherDirectory))
        {
            RejectLink(publisherDirectory);
        }

        if (File.Exists(publisherDirectory))
            throw new InvalidDataException(
                "Invalid publisher revision directory.");

        if (index.Format == RepositoryFormat)
        {
            if (expectedRepository is not null ||
                Directory.Exists(publisherDirectory))
            {
                throw new InvalidDataException(
                    "Legacy repository index downgrade rejected.");
            }

            return;
        }

        if (expectedRepository is null)
            throw new InvalidOperationException(
                "EVIX_REPOSITORY_ID is required for revisioned indexes.");

        if (index.Repository != expectedRepository)
            throw new InvalidDataException(
                "Repository identity mismatch.");

        long revision = index.Revision!.Value;

        string digest =
            Convert.ToHexString(
                SHA256.HashData(authenticatedData))
            .ToLowerInvariant();

        RequireRevisionDirectory(revisions);
        RequireRevisionDirectory(publisherDirectory);

        string path =
            Path.Combine(
                publisherDirectory,
                expectedRepository + ".json");

        if (Directory.Exists(path))
            throw new InvalidDataException(
                "Invalid repository revision state path.");

        if (File.Exists(path))
        {
            RevisionState previous =
                ReadRevisionState(path);

            if (revision < previous.Revision)
                throw new InvalidDataException(
                    $"Repository rollback rejected: " +
                    $"received={revision}; " +
                    $"accepted={previous.Revision}");

            if (revision == previous.Revision)
            {
                if (digest != previous.Sha256)
                    throw new InvalidDataException(
                        $"Repository revision conflict: {revision}");

                return;
            }
        }

        PublishRevisionState(
            publisherDirectory,
            path,
            new RevisionState(revision, digest));
    }

    private const string TransactionName =
        ".transaction.json";

    private const int TransactionLimit =
        32768;

    private sealed record TransactionJournal(
        int Format,
        string[] Packages);

    private static string TransactionPath(string root)
    {
        return Path.Combine(root, TransactionName);
    }

    private static bool TransactionEntryExists(string path)
    {
        try
        {
            File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static void RequireNoPendingTransaction(
        string root)
    {
        string path = TransactionPath(root);

        if (TransactionEntryExists(path))
        {
            RejectLink(path);

            throw new InvalidOperationException(
                "Pending repository transaction requires recovery.");
        }
    }

    private static void ValidateTransaction(
        TransactionJournal journal)
    {
        if (journal.Format != 1 ||
            journal.Packages is null ||
            journal.Packages.Length == 0 ||
            journal.Packages.Length > RepositoryLimit)
        {
            throw new InvalidDataException(
                "Invalid transaction journal.");
        }

        HashSet<string> identities =
            new(StringComparer.Ordinal);

        foreach (string id in journal.Packages)
        {
            ValidateId(id);

            if (!identities.Add(id))
                throw new InvalidDataException(
                    "Duplicate transaction component.");
        }
    }

    private static string BeginTransaction(
        string root,
        string[] packages)
    {
        RejectLink(root);
        RequireNoPendingTransaction(root);

        TransactionJournal journal =
            new(1, packages);

        ValidateTransaction(journal);

        foreach (string id in packages)
        {
            if (TransactionEntryExists(
                    PackagePath(root, id)))
            {
                throw new InvalidOperationException(
                    "Transaction destination already exists.");
            }
        }

        byte[] data =
            JsonSerializer.SerializeToUtf8Bytes(
                journal, JsonOptions);

        if (data.Length > TransactionLimit)
            throw new InvalidDataException(
                "Transaction journal exceeds limit.");

        string path = TransactionPath(root);

        string temporary = Path.Combine(
            root,
            ".transaction-" +
            Guid.NewGuid().ToString("N"));

        try
        {
            WriteNewFile(temporary, data);
            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }

        return path;
    }

    private static void CompleteTransaction(string path)
    {
        RejectLink(path);
        File.Delete(path);
    }

    private static TransactionJournal ReadTransaction(
        string path)
    {
        RejectLink(path);

        if (Directory.Exists(path))
            throw new InvalidDataException(
                "Invalid transaction journal path.");

        byte[] data = ReadBoundedFile(
            path, TransactionLimit);

        TransactionJournal journal =
            JsonSerializer.Deserialize<TransactionJournal>(
                data, JsonOptions)
            ?? throw new InvalidDataException(
                "Missing transaction journal.");

        ValidateTransaction(journal);

        return journal;
    }

    private static void ValidateRecoveryTarget(
        string path)
    {
        if (!TransactionEntryExists(path))
            return;

        RejectLink(path);

        if (!Directory.Exists(path))
            throw new InvalidDataException(
                $"Invalid transaction destination: {path}");
    }

    private static bool IsRecoveryTemporary(
        string name)
    {
        return Regex.IsMatch(
            name,
            @"\A\.(stage|batch|remote|acquire|proof|transaction)-" +
            @"[0-9a-f]{32}\z");
    }

    private static void CollectRevisionTemporaries(
        string root,
        List<string> paths)
    {
        string revisions =
            Path.Combine(root, ".revisions");

        if (!TransactionEntryExists(revisions))
            return;

        RejectLink(revisions);

        if (!Directory.Exists(revisions))
            throw new InvalidDataException(
                "Invalid repository revision directory.");

        foreach (string publisher in
            Directory.EnumerateFileSystemEntries(revisions))
        {
            string identity =
                Path.GetFileName(publisher);

            if (!Regex.IsMatch(
                    identity, @"\A[0-9a-f]{64}\z"))
            {
                continue;
            }

            RejectLink(publisher);

            if (!Directory.Exists(publisher))
                throw new InvalidDataException(
                    "Invalid publisher revision directory.");

            foreach (string path in
                Directory.EnumerateFileSystemEntries(publisher))
            {
                string name = Path.GetFileName(path);

                if (!Regex.IsMatch(
                        name,
                        @"\A\.revision-[0-9a-f]{32}\z"))
                {
                    continue;
                }

                RejectLink(path);

                if (Directory.Exists(path))
                    throw new InvalidDataException(
                        "Invalid revision temporary file.");

                paths.Add(path);
            }
        }
    }

    private static List<string> RecoveryTemporaries(
        string root)
    {
        List<string> paths = new();

        foreach (string path in
            Directory.EnumerateFileSystemEntries(root))
        {
            string name = Path.GetFileName(path);

            if (!IsRecoveryTemporary(name))
                continue;

            RejectLink(path);
            paths.Add(path);
        }

        return paths;
    }

    private static int CleanRecoveryTemporaries(
        List<string> paths,
        TextWriter diagnostics)
    {
        int removed = 0;

        foreach (string path in paths)
        {
            if (!TransactionEntryExists(path))
                continue;

            RejectLink(path);

            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else
                File.Delete(path);

            diagnostics.WriteLine(
                $"RECOVERY_TEMP_REMOVED={Path.GetFileName(path)}");

            removed++;
        }

        return removed;
    }


    private sealed record UpgradeJournal(
        int Format,
        string Id,
        string OldVersion,
        string OldSha256,
        string NewVersion,
        string NewSha256);

    private static string UpgradeJournalPath(
        string root) =>
        Path.Combine(root, ".upgrade.json");

    private static string UpgradeBackupPath(
        string root) =>
        Path.Combine(root, ".upgrade-backup");

    private static string UpgradeGarbagePath(
        string root) =>
        Path.Combine(
            root,
            ".stage-" +
            Guid.NewGuid().ToString("N"));

    private static void ValidateUpgradeJournal(
        UpgradeJournal journal)
    {
        if (journal.Format != 1)
            throw new InvalidDataException(
                "Invalid upgrade journal format.");

        ValidateId(journal.Id);
        ValidateVersion(journal.OldVersion);
        ValidateVersion(journal.NewVersion);

        if (Version.Parse(journal.NewVersion)
            .CompareTo(Version.Parse(
                journal.OldVersion)) <= 0)
            throw new InvalidDataException(
                "Invalid upgrade version progression.");

        foreach (string digest in new[] {
            journal.OldSha256,
            journal.NewSha256
        })
        {
            if (digest is null ||
                !Regex.IsMatch(
                    digest, @"\A[0-9a-f]{64}\z"))
                throw new InvalidDataException(
                    "Invalid upgrade digest.");
        }
    }

    private static Manifest VerifyUpgradePayload(
        string directory,
        string id)
    {
        RejectLink(directory);

        if (!Directory.Exists(directory))
            throw new InvalidDataException(
                "Invalid upgrade package directory.");

        RejectLink(
            Path.Combine(directory, ManifestName));

        return VerifyPayload(directory, id);
    }

    private static bool UpgradeMatches(
        Manifest manifest,
        string version,
        string digest) =>
        manifest.Version == version &&
        manifest.Sha256 == digest;

    private static void WriteUpgradeJournal(
        string root,
        UpgradeJournal journal)
    {
        ValidateUpgradeJournal(journal);
        RequireNoPendingTransaction(root);

        string path = UpgradeJournalPath(root);
        string backup = UpgradeBackupPath(root);

        if (TransactionEntryExists(path) ||
            TransactionEntryExists(backup))
            throw new InvalidOperationException(
                "Pending package upgrade.");

        byte[] data =
            JsonSerializer.SerializeToUtf8Bytes(
                journal, JsonOptions);

        if (data.Length > TransactionLimit)
            throw new InvalidDataException(
                "Upgrade journal exceeds limit.");

        string temporary = Path.Combine(
            root,
            ".transaction-" +
            Guid.NewGuid().ToString("N"));

        try
        {
            WriteNewFile(temporary, data);
            File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    // Store lock and exclusive package lease are held.
    private static void RecoverUpgradeLocked(
        string root,
        UpgradeJournal journal,
        TextWriter diagnostics)
    {
        ValidateUpgradeJournal(journal);

        string target =
            PackagePath(root, journal.Id);

        string backup =
            UpgradeBackupPath(root);

        string path =
            UpgradeJournalPath(root);

        bool hasBackup =
            TransactionEntryExists(backup);

        bool hasTarget =
            TransactionEntryExists(target);

        if (hasBackup)
        {
            Manifest previous =
                VerifyUpgradePayload(
                    backup, journal.Id);

            if (!UpgradeMatches(
                    previous,
                    journal.OldVersion,
                    journal.OldSha256))
                throw new InvalidDataException(
                    "Upgrade backup identity mismatch.");

            VerifyDependencies(root, previous);

            if (hasTarget)
            {
                RejectLink(target);

                if (!Directory.Exists(target))
                    throw new InvalidDataException(
                        "Invalid upgrade target.");

                RejectLink(
                    Path.Combine(target, ManifestName));

                Manifest replacement =
                    InstalledManifest(
                        target, journal.Id);

                if (!UpgradeMatches(
                        replacement,
                        journal.NewVersion,
                        journal.NewSha256))
                    throw new InvalidDataException(
                        "Unexpected upgrade target.");

                Directory.Move(
                    target,
                    UpgradeGarbagePath(root));
            }

            Directory.Move(backup, target);

            diagnostics.WriteLine(
                "UPGRADE_RECOVERY=ROLLED_BACK");
        }
        else
        {
            if (!hasTarget)
                throw new InvalidDataException(
                    "Upgrade target and backup missing.");

            Manifest current =
                VerifyUpgradePayload(
                    target, journal.Id);

            VerifyDependencies(root, current);

            if (UpgradeMatches(
                    current,
                    journal.OldVersion,
                    journal.OldSha256))
            {
                diagnostics.WriteLine(
                    "UPGRADE_RECOVERY=OLD_RETAINED");
            }
            else if (UpgradeMatches(
                         current,
                         journal.NewVersion,
                         journal.NewSha256))
            {
                diagnostics.WriteLine(
                    "UPGRADE_RECOVERY=COMMITTED");
            }
            else
            {
                throw new InvalidDataException(
                    "Unknown upgrade target identity.");
            }
        }

        CompleteTransaction(path);
    }

    private static void RecoverUpgrade(
        string root,
        TextWriter diagnostics)
    {
        string path = UpgradeJournalPath(root);

        if (!TransactionEntryExists(path))
        {
            if (TransactionEntryExists(
                    UpgradeBackupPath(root)))
                throw new InvalidDataException(
                    "Orphan upgrade backup.");

            return;
        }

        RequireNoPendingTransaction(root);
        RejectLink(path);

        UpgradeJournal journal =
            JsonSerializer.Deserialize<UpgradeJournal>(
                ReadBoundedFile(
                    path, TransactionLimit),
                JsonOptions)
            ?? throw new InvalidDataException(
                "Missing upgrade journal.");

        ValidateUpgradeJournal(journal);

        using FileStream lease =
            OpenLease(root, journal.Id, true);

        RecoverUpgradeLocked(
            root, journal, diagnostics);
    }

    private static void Upgrade(
        string root,
        string archivePath,
        TextWriter output)
    {
        using FileStream file =
            File.OpenRead(archivePath);

        UpgradeArchive(root, file, output);
    }


    private static string? ReadInstalledPublisher(
        string root,
        string directory,
        Manifest installed)
    {
        RejectLink(directory);

        string proofPath =
            Path.Combine(directory, StoredProofName);

        string signaturePath =
            Path.Combine(
                directory, StoredProofSignatureName);

        bool hasProof =
            TransactionEntryExists(proofPath);

        bool hasSignature =
            TransactionEntryExists(signaturePath);

        if (!hasProof && !hasSignature)
            return null;

        if (!hasProof || !hasSignature)
            throw new InvalidDataException(
                "Incomplete stored provenance.");

        RejectLink(proofPath);
        RejectLink(signaturePath);

        byte[] data =
            ReadBoundedFile(proofPath, ProofLimit);

        byte[] signature =
            ReadBoundedFile(
                signaturePath, SignatureSize);

        ProvenanceProof unverified =
            JsonSerializer.Deserialize<ProvenanceProof>(
                data, JsonOptions)
            ?? throw new InvalidDataException(
                "Missing stored provenance.");

        ValidateProof(unverified);

        using ECDsa key =
            TrustedKey(root, unverified.Publisher);

        ProvenanceProof authenticated =
            AuthenticateProof(
                key,
                unverified.Publisher,
                data,
                signature);

        if (!SameManifest(
                installed, authenticated.Component))
            throw new InvalidDataException(
                "Installed provenance manifest mismatch.");

        return authenticated.Publisher;
    }

    private static void UpgradeArchive(
        string root,
        Stream file,
        TextWriter output,
        ProvenanceProof? proof = null,
        Action<string>? prepareStage = null)
    {
        RequireNoPendingTransaction(root);

        if (!file.CanRead || !file.CanSeek)
            throw new InvalidDataException(
                "Upgrade requires a readable seekable stream.");

        file.Position = 0;

        Manifest incoming;

        using (ZipArchive archive = new(
            file, ZipArchiveMode.Read, true))
        {
            ZipArchiveEntry metadata =
                archive.GetEntry(ManifestName)
                ?? throw new InvalidDataException(
                    "Missing upgrade manifest.");

            using Stream source = metadata.Open();

            incoming = ReadManifest(source);
        }

        file.Position = 0;

        string target =
            PackagePath(root, incoming.Id);

        if (!Directory.Exists(target))
            throw new DirectoryNotFoundException(
                "Package not installed.");

        using FileStream lease =
            OpenLease(root, incoming.Id, true);

        RuntimeExtensions.RequirePackageRemovable(
            root, incoming.Id);

        RequireRemovable(root, incoming.Id);

        Manifest previous =
            VerifyUpgradePayload(
                target, incoming.Id);

        VerifyDependencies(root, previous);

        string? publisher =
            ReadInstalledPublisher(
                root, target, previous);

        if (proof is null)
        {
            if (publisher is not null)
                throw new InvalidOperationException(
                    "Authenticated package requires " +
                    "a provenance-preserving upgrade.");
        }
        else
        {
            if (publisher is null)
                throw new InvalidOperationException(
                    "Installed publisher is not established.");

            if (publisher != proof.Publisher)
                throw new CryptographicException(
                    "Upgrade publisher continuity mismatch.");

            if (!SameManifest(incoming, proof.Component))
                throw new InvalidDataException(
                    "Upgrade provenance manifest mismatch.");

            if (prepareStage is null)
                throw new InvalidOperationException(
                    "Upgrade provenance storage unavailable.");
        }

        if (Version.Parse(incoming.Version)
            .CompareTo(Version.Parse(
                previous.Version)) <= 0)
            throw new InvalidOperationException(
                "Upgrade requires a newer version.");

        VerifyDependencies(root, incoming);

        UpgradeJournal journal = new(
            1,
            incoming.Id,
            previous.Version,
            previous.Sha256,
            incoming.Version,
            incoming.Sha256);

        string backup =
            UpgradeBackupPath(root);

        string path =
            UpgradeJournalPath(root);

        string? garbage = null;
        bool committed = false;

        try
        {
            InstallArchive(
                root, file, TextWriter.Null,
                prepareStage: prepareStage,
                publishStage: (stage, destination) =>
                {
                    if (destination != target)
                        throw new InvalidDataException(
                            "Upgrade target mismatch.");

                    Manifest prepared =
                        VerifyUpgradePayload(
                            stage, incoming.Id);

                    if (!UpgradeMatches(
                            prepared,
                            incoming.Version,
                            incoming.Sha256))
                        throw new InvalidDataException(
                            "Prepared upgrade mismatch.");

                    VerifyDependencies(root, prepared);

                    if (proof is not null &&
                        (!SameManifest(
                            prepared, proof.Component) ||
                         ReadInstalledPublisher(
                            root, stage, prepared)
                            != proof.Publisher))
                    {
                        throw new InvalidDataException(
                            "Prepared provenance mismatch.");
                    }

                    WriteUpgradeJournal(root, journal);

                    Directory.Move(target, backup);
                    Directory.Move(stage, target);

                    Manifest installed =
                        VerifyUpgradePayload(
                            target, incoming.Id);

                    if (!UpgradeMatches(
                            installed,
                            incoming.Version,
                            incoming.Sha256))
                        throw new InvalidDataException(
                            "Installed upgrade mismatch.");

                    VerifyDependencies(root, installed);

                    if (proof is not null &&
                        (!SameManifest(
                            installed, proof.Component) ||
                         ReadInstalledPublisher(
                            root, target, installed)
                            != proof.Publisher))
                    {
                        throw new InvalidDataException(
                            "Published provenance mismatch.");
                    }

                    // Commit point.
                    garbage = UpgradeGarbagePath(root);

                    Directory.Move(backup, garbage);

                    committed = true;

                    CompleteTransaction(path);
                });
        }
        catch
        {
            if (TransactionEntryExists(path))
                RecoverUpgradeLocked(
                    root, journal, Console.Error);

            throw;
        }

        if (!committed)
            throw new InvalidOperationException(
                "Upgrade was not committed.");

        if (garbage is not null &&
            Directory.Exists(garbage))
        {
            try
            {
                Directory.Delete(garbage, true);
            }
            catch (IOException)
            {
                output.WriteLine(
                    "UPGRADE_CLEANUP=PENDING");
            }
            catch (UnauthorizedAccessException)
            {
                output.WriteLine(
                    "UPGRADE_CLEANUP=PENDING");
            }
        }

        Describe(incoming, output);

        output.WriteLine(
            $"PREVIOUS_VERSION={previous.Version}");

        output.WriteLine(
            $"UPGRADED={incoming.Id}");

        output.WriteLine(
            "UPGRADE_TRANSACTION=COMMITTED");
    }

    private static void RecoverStore(
        string root,
        TextWriter diagnostics)
    {
        RejectLink(root);

        string path = TransactionPath(root);

        RecoverUpgrade(root, diagnostics);

        TransactionJournal? journal = null;

        if (TransactionEntryExists(path))
            journal = ReadTransaction(path);

        List<string> temporaries =
            RecoveryTemporaries(root);

        CollectRevisionTemporaries(root, temporaries);

        // Validate every destination before mutation.
        if (journal is not null)
        {
            foreach (string id in journal.Packages)
            {
                ValidateRecoveryTarget(
                    PackagePath(root, id));
            }
        }

        List<FileStream> leases = new();

        try
        {
            // Existing component sessions must not
            // be disrupted by recovery.
            if (journal is not null)
            {
                foreach (string id in journal.Packages)
                {
                    if (Directory.Exists(
                            PackagePath(root, id)))
                    {
                        leases.Add(
                            OpenLease(root, id, true));
                    }
                }
            }

            int removed = 0;

            if (journal is not null)
            {
                for (int i = journal.Packages.Length - 1;
                     i >= 0; i--)
                {
                    string id = journal.Packages[i];
                    string directory = PackagePath(root, id);

                    if (!TransactionEntryExists(directory))
                        continue;

                    ValidateRecoveryTarget(directory);

                    Directory.Delete(
                        directory, recursive: true);

                    diagnostics.WriteLine(
                        $"RECOVERY_REMOVED={id}");

                    removed++;
                }
            }

            int cleaned = CleanRecoveryTemporaries(
                temporaries, diagnostics);

            // The journal remains authoritative until
            // every recovery operation has succeeded.
            if (journal is not null)
                CompleteTransaction(path);

            if (journal is not null || cleaned != 0)
            {
                diagnostics.WriteLine(
                    $"RECOVERY_PACKAGES={removed}");

                diagnostics.WriteLine(
                    $"RECOVERY_TEMPORARIES={cleaned}");

                diagnostics.WriteLine(
                    "RECOVERY=PASS");
            }
        }
        finally
        {
            foreach (FileStream lease in leases)
                lease.Dispose();
        }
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
            "epkg pack ID VERSION SOURCE ARCHIVE " +
            "[ID=VERSION ...]");

        output.WriteLine(
            "epkg install ARCHIVE");

        output.WriteLine(
            "epkg upgrade ARCHIVE");

        output.WriteLine(
            "epkg packdir ID VERSION DIRECTORY ARCHIVE " +
            "[ID=VERSION ...]");

        output.WriteLine(
            "epkg resolve ID FILE");

        output.WriteLine(
            "epkg exec ID FILE [ARGS ...]");

        output.WriteLine(
            "epkg launch ID [ARGS ...]");

        output.WriteLine(
            "epkg session ID FILE [ARGS ...]");

        output.WriteLine(
            "epkg open ID [ARGS ...]");

        output.WriteLine(
            "epkg keygen PRIVATE PUBLIC");

        output.WriteLine(
            "epkg sign ARCHIVE PRIVATE SIGNATURE");

        output.WriteLine(
            "epkg authenticate ARCHIVE PUBLIC SIGNATURE");

        output.WriteLine(
            "epkg install-signed ARCHIVE PUBLIC SIGNATURE");

        output.WriteLine(
            "epkg trust add PUBLIC");

        output.WriteLine(
            "epkg trust list");

        output.WriteLine(
            "epkg trust remove KEY_ID");

        output.WriteLine(
            "epkg install-trusted ARCHIVE KEY_ID SIGNATURE");

        output.WriteLine(
            "epkg repo build INDEX KEY_ID ARCHIVE [ARCHIVE ...]");

        output.WriteLine(
            "epkg repo list INDEX KEY_ID SIGNATURE");

        output.WriteLine(
            "epkg repo find INDEX KEY_ID SIGNATURE ID");

        output.WriteLine(
            "epkg repo install INDEX KEY_ID SIGNATURE ID VERSION");

        output.WriteLine(
            "epkg repo remote-list URL KEY_ID");

        output.WriteLine(
            "epkg repo remote-find URL KEY_ID ID");

        output.WriteLine(
            "epkg repo remote-install URL KEY_ID ID VERSION");

        output.WriteLine(
            "epkg repo plan INDEX KEY_ID SIGNATURE ID VERSION");

        output.WriteLine(
            "epkg repo install-tree INDEX KEY_ID SIGNATURE ID VERSION");

        output.WriteLine(
            "epkg repo remote-plan URL KEY_ID ID VERSION");

        output.WriteLine(
            "epkg repo remote-install-tree URL KEY_ID ID VERSION");

        output.WriteLine(
            "epkg proof-create ARCHIVE PRIVATE PROOF SIGNATURE");

        output.WriteLine(
            "epkg provenance ID PROOF KEY_ID SIGNATURE");

        output.WriteLine(
            "epkg install-proof ARCHIVE PROOF KEY_ID SIGNATURE");

        output.WriteLine(
            "epkg upgrade-proof ARCHIVE PROOF KEY_ID SIGNATURE");

        output.WriteLine(
            "epkg provenance-stored ID KEY_ID");

        output.WriteLine(
            "epkg repo verify-tree INDEX KEY_ID SIGNATURE ID VERSION");

        output.WriteLine(
            "epkg repo install-tree-proof INDEX KEY_ID SIGNATURE ID VERSION");

        output.WriteLine(
            "epkg repo remote-install-tree-proof URL KEY_ID ID VERSION");

        output.WriteLine(
            "epkg repo build-v2 INDEX KEY_ID " +
            "REPOSITORY REVISION ARCHIVE [ARCHIVE ...]");

        output.WriteLine(
            "EVIX_REPOSITORY_ID: expected ID for EVIX-INDEX-2");

        output.WriteLine("epkg recover");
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

        if (args[1] is "keygen" or
            "sign" or "authenticate")
        {
            return AuthenticationCommand(
                args, output);
        }

        if (args[1] == "packdir")
        {
            if (args.Length < 6)
                throw new ArgumentException(
                    "Usage: epkg packdir ID VERSION " +
                    "DIRECTORY ARCHIVE [ID=VERSION ...]");

            PackDirectory(
                args[2], args[3],
                ParseDependencies(args),
                args[4], args[5], output);

            return 0;
        }

        if (args[1] == "pack")
        {
            if (args.Length < 6)
                throw new ArgumentException(
                    "Usage: epkg pack ID VERSION SOURCE " +
                    "ARCHIVE [ID=VERSION ...]");

            var dependencies = ParseDependencies(args);

            Pack(
                args[2], args[3],
                dependencies,
                args[4], args[5],
                output);

            return 0;
        }

        string root = Root();

        using FileStream storeLock =
            LockStore(root);

        if (args[1] == "recover")
            RequireArguments(args, 2);

        RecoverStore(root, Console.Error);

        if (args[0] == "runtime")
            return RuntimeExtensions.Execute(
                root, args, output);

        if (args[1] == "recover")
        {
            output.WriteLine("STORE_RECOVERY=PASS");
            return 0;
        }

        switch (args[1])
        {
            case "launch":
                return ExecuteComponent(
                    root,
                    EntryArguments(root, args),
                    output,
                    storeLock);

            case "session":
                return OpenComponentSession(
                    root, args, output);

            case "open":
                return OpenComponentSession(
                    root,
                    EntryArguments(root, args),
                    output);

            case "resolve":
            {
                RequireArguments(args, 4);

                var component = ResolveComponent(
                    root, args[2], args[3]);

                output.WriteLine(component.File);

                return 0;
            }

            case "exec":
                return ExecuteComponent(
                    root, args, output, storeLock);

            case "repo":
                return RepositoryCommand(
                    root, args, output);

            case "trust":
                return TrustCommand(
                    root, args, output);

            case "install-trusted":
                RequireArguments(args, 5);

                InstallTrusted(
                    root,
                    args[2], args[3], args[4],
                    output);

                return 0;

            case "upgrade-proof":
                InstallWithProvenance(
                    root, args, output, upgrade: true);

                return 0;

            case "install-proof":
                InstallWithProvenance(root, args, output);
                return 0;

            case "provenance-stored":
                VerifyStoredProvenance(root, args, output);
                return 0;

            case "proof-create":
                CreateProvenanceProof(args, output);
                return 0;

            case "provenance":
                VerifyInstalledProvenance(
                    root, args, output);
                return 0;

            case "install-signed":
            {
                RequireArguments(args, 5);

                using FileStream archive =
                    OpenSignedArchive(args[2]);

                string fingerprint =
                    AuthenticateArchive(
                        archive, args[3], args[4]);

                InstallArchive(
                    root, archive, output);

                output.WriteLine(
                    $"KEY_ID={fingerprint}");

                output.WriteLine(
                    "SIGNED_INSTALLATION=PASS");

                return 0;
            }

            case "upgrade":
                RequireArguments(args, 3);

                Upgrade(root, args[2], output);

                return 0;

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

                Manifest verified = Verify(directory, id);

                output.WriteLine(
                    Path.Combine(
                        directory,
                        verified.Format == TreeFormat
                            ? TreeName : PayloadName));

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

                using FileStream removalLease =
                    OpenLease(root, id, true);

                RuntimeExtensions.RequirePackageRemovable(
                    root, id);

                RequireRemovable(root, id);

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
