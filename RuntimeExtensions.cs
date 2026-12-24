using System.Security.Cryptography;
using System.Text.Json;

namespace EVIX;

internal static class RuntimeExtensions
{
    private sealed record Pilot(
        string Name,
        long Size,
        string Sha256);

    internal sealed record Entry(
        string Name,
        string Package,
        string Version,
        string Relative,
        long Size,
        string Sha256,
        bool Enabled);

    private static readonly Pilot[] Allowed =
    {
        new(
            "System.Runtime.Numerics.dll",
            135168,
            "98514d6b30838607df098b727fb3dbe2963181a3cb795f778b12738b9620e3f2"),

        new(
            "System.Collections.Immutable.dll",
            241152,
            "827ac84cb52b5d098a184e4189182d78c62e477f7ab3cff3800d0a1caf250240"),

        new(
            "System.Reflection.Metadata.dll",
            493568,
            "6a185a5ebce9abefb1de9abb58fe9e40932460193b2b5db21cea1682209e9621"),

        new(
            "System.IO.MemoryMappedFiles.dll",
            39936,
            "2c4169597ebd8e2146d455ad5adc338e9abebb2845119b85ef08e914395807f2"),

        new(
            "System.IO.Compression.Brotli.dll",
            30720,
            "dcd75bf5be20bfee5cc7d059350bc83e62ec7ccdaccccf0dd09d9188b327d695")
    };

    private const int RegistryLimit = 65536;

    private static string RegistryPath(string root)
    {
        return Path.Combine(
            root, ".runtime-registry.json");
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) &
            FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException(
                "Runtime registry link rejected.");
        }
    }

    private static Pilot FindPilot(string name)
    {
        if (!name.EndsWith(
                ".dll",
                StringComparison.OrdinalIgnoreCase))
        {
            name += ".dll";
        }

        return Allowed.FirstOrDefault(x =>
            string.Equals(
                x.Name,
                name,
                StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException(
                "Extension is outside the qualified pilot catalog.");
    }

    private static void ValidateEntry(Entry entry)
    {
        Pilot pilot = FindPilot(entry.Name);

        if (entry.Name != pilot.Name ||
            entry.Size != pilot.Size ||
            entry.Sha256 != pilot.Sha256 ||
            RuntimeInventory.IsBase(entry.Name) ||
            string.IsNullOrEmpty(entry.Package) ||
            string.IsNullOrEmpty(entry.Version) ||
            string.IsNullOrEmpty(entry.Relative) ||
            Path.GetFileName(entry.Relative) != entry.Name)
        {
            throw new InvalidDataException(
                "Invalid runtime registry entry.");
        }
    }

    private static List<Entry> Read(string root)
    {
        string path = RegistryPath(root);

        if (!File.Exists(path))
        {
            if (Directory.Exists(path) ||
                new FileInfo(path).LinkTarget is not null)
            {
                throw new InvalidDataException(
                    "Invalid runtime registry path.");
            }

            return new List<Entry>();
        }

        RejectLink(path);

        using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        if (stream.Length <= 0 ||
            stream.Length > RegistryLimit)
        {
            throw new InvalidDataException(
                "Invalid runtime registry length.");
        }

        List<Entry> entries =
            JsonSerializer.Deserialize<List<Entry>>(stream)
                ?? throw new InvalidDataException(
                    "Invalid runtime registry.");

        if (entries.Count > Allowed.Length)
            throw new InvalidDataException(
                "Runtime registry entry limit.");

        HashSet<string> names =
            new(StringComparer.OrdinalIgnoreCase);

        foreach (Entry entry in entries)
        {
            if (entry is null)
                throw new InvalidDataException(
                    "Null runtime registry entry.");

            ValidateEntry(entry);

            if (!names.Add(entry.Name))
                throw new InvalidDataException(
                    "Duplicate runtime extension.");
        }

        return entries;
    }

    private static void Publish(
        string root,
        List<Entry> entries)
    {
        string path = RegistryPath(root);

        string temporary = Path.Combine(
            root,
            ".runtime-registry-" +
            Guid.NewGuid().ToString("N") +
            ".tmp");

        byte[] data =
            JsonSerializer.SerializeToUtf8Bytes(
                entries.OrderBy(
                    x => x.Name,
                    StringComparer.Ordinal).ToArray());

        if (data.Length > RegistryLimit)
            throw new InvalidDataException(
                "Runtime registry size limit.");

        try
        {
            using (FileStream stream = new(
                temporary,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }

            File.Move(
                temporary, path,
                overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    private static Entry Inspect(
        string root,
        string package,
        string relative)
    {
        string name =
            Path.GetFileName(relative);

        if (RuntimeInventory.IsBase(name))
            throw new InvalidDataException(
                "Base Runtime replacement forbidden.");

        Pilot pilot = FindPilot(name);

        if (name != pilot.Name)
            throw new InvalidDataException(
                "Extension filename mismatch.");

        var component =
            Packages.ResolveRuntimeExtension(
                root, package, relative);

        RejectLink(component.File);

        using FileStream stream = new(
            component.File,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        if (stream.Length != pilot.Size)
            throw new InvalidDataException(
                "Runtime extension size mismatch.");

        string digest =
            Convert.ToHexString(
                SHA256.HashData(stream))
                .ToLowerInvariant();

        if (digest != pilot.Sha256)
            throw new InvalidDataException(
                "Runtime extension hash mismatch.");

        return new Entry(
            pilot.Name,
            package,
            component.Manifest.Version,
            relative,
            stream.Length,
            digest,
            false);
    }

    private static void Verify(
        string root,
        Entry entry)
    {
        Entry current = Inspect(
            root,
            entry.Package,
            entry.Relative);

        if (current with
            { Enabled = entry.Enabled } != entry)
        {
            throw new InvalidDataException(
                "Runtime extension identity changed.");
        }
    }

    private static int FindIndex(
        List<Entry> entries,
        string name)
    {
        Pilot pilot = FindPilot(name);

        int index = entries.FindIndex(
            x => x.Name == pilot.Name);

        if (index < 0)
            throw new InvalidOperationException(
                "Runtime extension not registered.");

        return index;
    }

    private static void Describe(
        Entry entry,
        TextWriter output)
    {
        output.WriteLine(
            $"EXTENSION={entry.Name} " +
            $"PACKAGE={entry.Package} " +
            $"VERSION={entry.Version} " +
            $"BYTES={entry.Size} " +
            $"STATE={(entry.Enabled ? "ENABLED" : "REGISTERED")}");

        output.WriteLine(
            $"FILE={entry.Relative}");

        output.WriteLine(
            $"SHA256={entry.Sha256}");

        output.WriteLine(
            "HOST_ACTIVATION=MULTIPLE_ZERO_COPY_ON_LAUNCH");
    }

    // The existing EPKG store lock is held
    // throughout validation and publication.
    private static int ApplyProfile(
        string root,
        List<Entry> entries,
        string[] args,
        TextWriter output)
    {
        if (args.Length - 2 > Allowed.Length)
            throw new InvalidDataException(
                "Runtime profile extension limit exceeded.");

        HashSet<string> requested =
            new(StringComparer.Ordinal);

        foreach (string argument in args.Skip(2))
        {
            Pilot pilot = FindPilot(argument);

            if (!requested.Add(pilot.Name))
            {
                throw new InvalidDataException(
                    "Duplicate Runtime profile extension: " +
                    pilot.Name);
            }

            // Reject unregistered extensions before
            // changing any registry entry.
            FindIndex(entries, pilot.Name);
        }

        if (RuntimeInventory.Execute(
                new[] { "runtime", "verify" },
                TextWriter.Null) != 0)
        {
            throw new InvalidDataException(
                "Base Runtime integrity verification failed.");
        }

        List<Entry> proposed = entries
            .Select(entry => entry with
            {
                Enabled = requested.Contains(entry.Name)
            })
            .OrderBy(
                entry => entry.Name,
                StringComparer.Ordinal)
            .ToList();

        List<RuntimeDependencies.Extension> available =
            new();

        foreach (Entry entry in proposed)
        {
            if (!entry.Enabled)
                continue;

            Verify(root, entry);

            var component =
                Packages.ResolveRuntimeExtension(
                    root,
                    entry.Package,
                    entry.Relative);

            available.Add(new(
                entry.Name,
                component.File,
                true));
        }

        RuntimeDependencies.Extension[] selected =
            available.ToArray();

        foreach (var extension in selected)
        {
            if (RuntimeDependencies.Execute(
                    extension.File,
                    true,
                    selected,
                    TextWriter.Null,
                    baseVerifiedWithinTransaction: true) != 0)
            {
                throw new InvalidDataException(
                    "Runtime profile dependency closure incomplete: " +
                    extension.Name);
            }
        }

        // All validation is complete.
        // Publish the entire profile using the
        // existing atomic registry replacement.
        bool modified = !entries
            .OrderBy(
                entry => entry.Name,
                StringComparer.Ordinal)
            .SequenceEqual(proposed);

        if (modified)
            Publish(root, proposed);

        foreach (Entry entry in proposed)
        {
            if (entry.Enabled)
            {
                output.WriteLine(
                    $"PROFILE_EXTENSION={entry.Name}");
            }
        }

        output.WriteLine(
            $"PROFILE_EXTENSION_COUNT={selected.Length}");

        output.WriteLine(
            $"PROFILE_CHANGED={(modified ? 1 : 0)}");

        output.WriteLine(
            "PROFILE_DEPENDENCY_CLOSURE=PASS");

        output.WriteLine(
            "PROFILE_SCOPE=FUTURE_MANAGED_LAUNCHES");

        output.WriteLine(
            "RUNTIME_PROFILE_TRANSACTION=PASS");

        return 0;
    }

    internal static bool IsCommand(string[] args)
    {
        if (args.Length < 2)
            return false;

        return args[1] is
            "profile" or
            "dependencies" or
            "closure" or
            "extensions" or
            "register" or
            "enable" or
            "disable" or
            "unregister" or
            "verify-extensions";
    }

    internal static bool IsQuery(string[] args)
    {
        if (args.Length == 3 &&
            args[1] is "dependencies" or "closure")
        {
            return true;
        }

        return args.Length == 2 &&
            args[1] is
                "extensions" or
                "verify-extensions";
    }

    // Called while the existing EPKG store
    // lock is held by Packages.Execute.
    internal static int Execute(
        string root,
        string[] args,
        TextWriter output)
    {
        List<Entry> entries = Read(root);

        switch (args[1])
        {
            case "profile":
                return ApplyProfile(
                    root, entries, args, output);

            case "dependencies" when args.Length == 3:
            case "closure" when args.Length == 3:
            {
                var extensions =
                    new List<RuntimeDependencies.Extension>();

                foreach (Entry entry in entries)
                {
                    Verify(root, entry);

                    var component =
                        Packages.ResolveRuntimeExtension(
                            root,
                            entry.Package,
                            entry.Relative);

                    extensions.Add(new(
                        entry.Name,
                        component.File,
                        entry.Enabled));
                }

                return RuntimeDependencies.Execute(
                    args[2],
                    args[1] == "closure",
                    extensions.ToArray(),
                    output);
            }

            case "extensions" when args.Length == 2:
            {
                foreach (Entry entry in entries)
                    Describe(entry, output);

                output.WriteLine(
                    $"RUNTIME_EXTENSIONS={entries.Count}");

                output.WriteLine(
                    $"RUNTIME_ENABLED={entries.Count(x => x.Enabled)}");

                return 0;
            }

            case "register" when args.Length == 4:
            {
                Entry entry = Inspect(
                    root, args[2], args[3]);

                if (entries.Any(
                    x => x.Name == entry.Name))
                {
                    throw new InvalidOperationException(
                        "Runtime extension already registered.");
                }

                entries.Add(entry);

                Publish(root, entries);

                Describe(entry, output);

                output.WriteLine(
                    $"REGISTERED={entry.Name}");

                return 0;
            }

            case "enable" when args.Length == 3:
            case "disable" when args.Length == 3:
            {
                int index = FindIndex(
                    entries, args[2]);

                bool enabled = args[1] == "enable";

                if (enabled)
                    Verify(root, entries[index]);

                entries[index] = entries[index] with
                {
                    Enabled = enabled
                };

                Publish(root, entries);

                Describe(entries[index], output);

                return 0;
            }

            case "unregister" when args.Length == 3:
            {
                int index = FindIndex(
                    entries, args[2]);

                Entry entry = entries[index];

                if (entry.Enabled)
                    throw new InvalidOperationException(
                        "Disable extension before unregistering.");

                entries.RemoveAt(index);

                Publish(root, entries);

                output.WriteLine(
                    $"UNREGISTERED={entry.Name}");

                return 0;
            }

            case "verify-extensions"
                when args.Length == 2:
            {
                foreach (Entry entry in entries)
                {
                    Verify(root, entry);

                    output.WriteLine(
                        $"VERIFIED_EXTENSION={entry.Name}");
                }

                output.WriteLine(
                    $"RUNTIME_EXTENSIONS_VERIFIED={entries.Count}");

                output.WriteLine(
                    "RUNTIME_EXTENSION_INTEGRITY=PASS");

                return 0;
            }

            default:
                throw new ArgumentException(
                    "Invalid runtime extension arguments.");
        }
    }

    internal sealed record LaunchExtension(
        string File,
        Packages.Manifest Manifest);

    // Caller already holds the EPKG store lock.
    // The returned package manifest is included
    // in the unified execution lease graph.
    internal static LaunchExtension[] ResolveLaunch(
        string root)
    {
        Entry[] enabled = Read(root)
            .Where(x => x.Enabled)
            .OrderBy(x => x.Name, StringComparer.Ordinal)
            .ToArray();

        if (enabled.Length == 0)
            return Array.Empty<LaunchExtension>();

        if (enabled.Length > Allowed.Length)
            throw new InvalidDataException(
                "Runtime extension limit exceeded.");

        LaunchExtension[] selected =
            new LaunchExtension[enabled.Length];

        RuntimeDependencies.Extension[] available =
            new RuntimeDependencies.Extension[enabled.Length];

        // The caller holds the existing EPKG store
        // lock throughout selection and lease acquisition.

        for (int i = 0; i < enabled.Length; i++)
        {
            Entry entry = enabled[i];

            Verify(root, entry);

            var component =
                Packages.ResolveRuntimeExtension(
                    root,
                    entry.Package,
                    entry.Relative);

            selected[i] = new LaunchExtension(
                component.File,
                component.Manifest);

            available[i] = new RuntimeDependencies.Extension(
                entry.Name,
                component.File,
                true);
        }

        // Every enabled extension must have a complete
        // identity closure within the same selected set.

        for (int i = 0; i < selected.Length; i++)
        {
            if (RuntimeDependencies.Execute(
                    selected[i].File,
                    true,
                    available,
                    TextWriter.Null) != 0)
            {
                throw new InvalidDataException(
                    "Runtime extension dependency " +
                    "closure incomplete: " +
                    enabled[i].Name);
            }
        }

        return selected;
    }

    internal static void RequirePackageRemovable(
        string root,
        string id)
    {
        if (Read(root).Any(x => x.Package == id))
        {
            throw new InvalidOperationException(
                "Package contains registered Runtime extensions.");
        }
    }
}
