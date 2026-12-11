using System.Security.Cryptography;

namespace EVIX;

internal static class RuntimeDependencies
{
    internal sealed record Extension(
        string Name,
        string File,
        bool Enabled);

    private sealed record Candidate(
        string File,
        string State);

    private const int NodeLimit = 256;
    private const int EdgeLimit = 8192;

    private static bool ValidName(string name)
    {
        if (name.Length == 0 ||
            name.Length > 200 ||
            name == "." ||
            name == "..")
        {
            return false;
        }

        foreach (char c in name)
        {
            if (!(char.IsAsciiLetterOrDigit(c) ||
                  c is '.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    private static string Token(
        AssemblyMetadata.Identity identity)
    {
        if (identity.Key.Length == 0)
            return "";

        byte[] key =
            Convert.FromHexString(identity.Key);

        // AssemblyFlags.PublicKey indicates
        // a complete public key, not its token.
        if ((identity.Flags & 1) != 0)
        {
            byte[] digest = SHA1.HashData(key);

            byte[] token = digest[^8..];

            Array.Reverse(token);

            return Convert.ToHexString(token)
                .ToLowerInvariant();
        }

        if (key.Length != 8)
            throw new InvalidDataException(
                "Invalid assembly public key token.");

        return identity.Key.ToLowerInvariant();
    }

    private static bool SameIdentity(
        AssemblyMetadata.Identity required,
        AssemblyMetadata.Identity available)
    {
        return string.Equals(
                required.Name,
                available.Name,
                StringComparison.OrdinalIgnoreCase) &&

            required.Version == available.Version &&

            string.Equals(
                required.Culture,
                available.Culture,
                StringComparison.OrdinalIgnoreCase) &&

            string.Equals(
                Token(required),
                Token(available),
                StringComparison.Ordinal);
    }

    private sealed class Resolver
    {
        private readonly string runtime;

        private readonly bool recursive;

        private readonly TextWriter output;

        private readonly Dictionary<string, Extension>
            extensions = new(
                StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<
            string, AssemblyMetadata.Result>
            metadata = new(
                StringComparer.Ordinal);

        private readonly HashSet<string>
            expanded = new(
                StringComparer.Ordinal);

        private int edges;
        private int available;
        private int registered;
        private int missing;
        private int mismatch;

        internal Resolver(
            string runtime,
            Extension[] extensions,
            bool recursive,
            TextWriter output)
        {
            this.runtime = runtime;
            this.recursive = recursive;
            this.output = output;

            foreach (Extension item in extensions)
            {
                if (!this.extensions.TryAdd(
                    item.Name, item))
                {
                    throw new InvalidDataException(
                        "Duplicate runtime extension.");
                }
            }
        }

        private AssemblyMetadata.Result Read(
            string file)
        {
            file = Path.GetFullPath(file);

            if (metadata.TryGetValue(
                file, out var existing))
            {
                return existing;
            }

            if (metadata.Count >= NodeLimit)
                throw new InvalidDataException(
                    "Dependency node limit exceeded.");

            if ((File.GetAttributes(file) &
                FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException(
                    "Dependency symbolic link rejected.");
            }

            var result = AssemblyMetadata.Read(file);

            metadata.Add(file, result);

            return result;
        }

        private Candidate? Find(
            AssemblyMetadata.Identity reference)
        {
            if (!ValidName(reference.Name))
                throw new InvalidDataException(
                    "Unsupported assembly reference name.");

            string name =
                reference.Name + ".dll";

            if (RuntimeInventory.IsBase(name))
            {
                return new Candidate(
                    Path.Combine(runtime, name),
                    "BASE");
            }

            if (extensions.TryGetValue(
                name, out var extension))
            {
                return new Candidate(
                    extension.File,
                    extension.Enabled
                        ? "ENABLED"
                        : "REGISTERED");
            }

            return null;
        }

        private void Visit(string file)
        {
            file = Path.GetFullPath(file);

            if (!expanded.Add(file))
                return;

            var source = Read(file);

            foreach (var reference
                     in source.References)
            {
                if (++edges > EdgeLimit)
                    throw new InvalidDataException(
                        "Dependency edge limit exceeded.");

                Candidate? candidate =
                    Find(reference);

                string state;

                bool expand = false;

                if (candidate is null)
                {
                    state = "MISSING";
                    missing++;
                }
                else
                {
                    var target =
                        Read(candidate.File);

                    if (!SameIdentity(
                        reference,
                        target.Assembly))
                    {
                        state = "IDENTITY_MISMATCH";
                        mismatch++;
                    }
                    else
                    {
                        state = candidate.State;

                        if (state == "REGISTERED")
                            registered++;
                        else
                            available++;

                        expand = recursive;
                    }
                }

                output.WriteLine(
                    $"FROM={source.Assembly.Name} " +
                    $"DEPENDENCY={reference.Name} " +
                    $"VERSION={reference.Version} " +
                    $"STATE={state}");

                if (expand)
                    Visit(candidate!.File);
            }
        }

        internal int Execute(string file)
        {
            var source = Read(file);

            output.WriteLine(
                $"ASSEMBLY={source.Assembly.Name} " +
                $"VERSION={source.Assembly.Version}");

            output.WriteLine(
                $"RESOLUTION_MODE=" +
                (recursive ? "CLOSURE" : "DIRECT"));

            Visit(file);

            output.WriteLine(
                $"DEPENDENCY_EDGES={edges}");

            output.WriteLine(
                $"INSPECTED_ASSEMBLIES={metadata.Count}");

            output.WriteLine(
                $"AVAILABLE_EDGES={available}");

            output.WriteLine(
                $"REGISTERED_EDGES={registered}");

            output.WriteLine(
                $"MISSING_EDGES={missing}");

            output.WriteLine(
                $"IDENTITY_MISMATCH_EDGES={mismatch}");

            bool ready =
                registered == 0 &&
                missing == 0 &&
                mismatch == 0;

            output.WriteLine(
                "IDENTITY_POLICY=EXACT");

            output.WriteLine(
                "DYNAMIC_DEPENDENCIES=NOT_ANALYZED");

            output.WriteLine(
                "NATIVE_DEPENDENCIES=NOT_ANALYZED");

            output.WriteLine(
                "HOST_ACTIVATION=NOT_PERFORMED");

            output.WriteLine(
                "DEPENDENCY_RESOLUTION=" +
                (ready ? "PASS" : "INCOMPLETE"));

            return ready ? 0 : 1;
        }
    }

    internal static int Execute(
        string file,
        bool recursive,
        Extension[] extensions,
        TextWriter output,
        bool baseVerifiedWithinTransaction = false)
    {
        string? runtime =
            Environment.GetEnvironmentVariable(
                "EVIX_DIRECT_RUNTIME");

        if (string.IsNullOrWhiteSpace(runtime) ||
            !Path.IsPathFullyQualified(runtime) ||
            !Directory.Exists(runtime))
        {
            throw new InvalidOperationException(
                "Direct Runtime directory unavailable.");
        }

        // Reuse only a verification completed by the
        // caller within the current protected operation.
        // Ordinary dependency queries still verify
        // the complete Base Runtime independently.
        if (!baseVerifiedWithinTransaction)
        {
            int status = RuntimeInventory.Execute(
                new[] { "runtime", "verify" },
                TextWriter.Null);

            if (status != 0)
                throw new InvalidDataException(
                    "Base Runtime integrity verification failed.");
        }

        return new Resolver(
            runtime,
            extensions,
            recursive,
            output).Execute(file);
    }
}
