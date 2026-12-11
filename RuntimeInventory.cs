using System.Security.Cryptography;

namespace EVIX;

internal static class RuntimeInventory
{
    internal sealed record Entry(
        string Name,
        long Size,
        string Sha256);

    internal const string ProfileVersion = "10.0.9";

    private static readonly Entry[] Catalog =
    {
        new("Microsoft.Win32.Primitives.dll", 5632, "a5f50bc31d502039d7877d7c6780b949ff79d78826f376a4e43e0c78519b6b4f"),
        new("System.Collections.Concurrent.dll", 78848, "b1150f6f2842f330e9f1bee11e3c4d8b72704a59d4bd83f5629440aec8d0402a"),
        new("System.Collections.NonGeneric.dll", 37888, "11765d8b4e70d800b03aa84f3e9fb497c07e90bdd0f03da953a8cd31caefe25e"),
        new("System.Collections.dll", 102912, "8880ab2d07fe547c484adf9242ec2959395895c9e2cd565ecac906022bc90dc2"),
        new("System.ComponentModel.Primitives.dll", 32256, "9bd88eda65249dba76f397d36896efb527b515d61825d3a3ecc9d8f05b4baebc"),
        new("System.ComponentModel.dll", 6144, "7d13809781e55ac42db6717770881013011200191ced5b1bfec4f93017744db4"),
        new("System.Console.dll", 88064, "159705424ea4be334772b7895ad9ecaee370142368828f439c7fa8d84212507b"),
        new("System.Diagnostics.DiagnosticSource.dll", 192512, "8c3328c9966527322936b53507d0b129f3d127f5b18e1e353023886f93396323"),
        new("System.Diagnostics.Process.dll", 118784, "fb270ccfe6b07b55a39dc4800281d79bc8011beb4153ab6dc7d37af83226f313"),
        new("System.Diagnostics.Tracing.dll", 6144, "3fa084fa245f8b0513c8199ef86e3b515dc12e6212a833b0d2e96b7b8abe26b6"),
        new("System.IO.Compression.ZipFile.dll", 43520, "cbf9d988c9d5b8c51caddc8be4bbf0d3a3b2e7eb1aecc55106ee2ccbe13d9c9f"),
        new("System.IO.Compression.dll", 157696, "f2b70aaca9548fc3686ed23573dd093dabe58691f792108a971bd3a8a0c12752"),
        new("System.IO.Pipelines.dll", 68096, "3dd65df32ec23dc10d87fcbc786f1d428aa7bda67bbcf0a3aa17da599ae33194"),
        new("System.IO.Pipes.dll", 57344, "edcf7d999fa8484f44de5ebdfcd424cf67bab5c604f7ad35cca259ef32c5ade6"),
        new("System.Linq.dll", 190464, "f7ca9f941bcaed14caa506cb71feca04b479997da710b9c570c9619a57707fb9"),
        new("System.Memory.dll", 45056, "64ae63fa6a89708041a6e2c4194521710734fec718612cfb619aa5eedb892352"),
        new("System.Net.Primitives.dll", 98816, "7af0e26d7ad95244fbfbee3cb0d1f03f4d57c4a69b577d955e5dd899e0d07f0e"),
        new("System.Net.Sockets.dll", 228352, "989b7c04edd6a32a08fcb025d851917f68eecb8b7be8c7925832e5e9db9d522c"),
        new("System.Numerics.Vectors.dll", 5632, "c7a37fd627cbbbf0f30ab59c584cbe5f4a363f9497e1b5ac66eed054bf67a259"),
        new("System.Private.CoreLib.dll", 5000192, "3c4327ca15ba329f3dc1eae2b24225f66741a8e65631ca5dee24c0388884b24b"),
        new("System.Private.Uri.dll", 95232, "070374ac36dfcff15cbd50fc70f5b256dba428e687338dd32eb588ce89e199ac"),
        new("System.Private.Xml.Linq.dll", 143872, "4494c4ddeb23960540ada9c3f803ab016f6508fed276c9d217aca8d2c014b09a"),
        new("System.Private.Xml.dll", 3096064, "af125f32adfd77b6940620cde7845a0daad9a85e18189b3d985e94d80c58cc55"),
        new("System.Reflection.Emit.ILGeneration.dll", 5632, "680e03e64dd29b03ef10b1e016034872efb4fbf19d64c26e2df8abde64044591"),
        new("System.Reflection.Emit.Lightweight.dll", 5632, "249ece6e8b5e4d9803f368ab3a3e5ab01b33d165b5729e2eedef9b16283125f2"),
        new("System.Reflection.Primitives.dll", 5632, "bec75865c0f6f1426d31c2ea20c8738944f45f65428c73270ad3062ed9e327b1"),
        new("System.Runtime.InteropServices.dll", 54784, "0d019e1ab9b8d745bd304171442c4f36106365bf4f81e8c92ab07abf42b29b36"),
        new("System.Runtime.Intrinsics.dll", 7168, "88a20853f67b67b905b6ac0bc8a07c3868b38a16adbde8a042f5566ccdf910e6"),
        new("System.Runtime.Loader.dll", 5632, "8dd448d72ae61c1f9c5b0410477efdf6484165427780fd9e3234f2bfbb22c4a2"),
        new("System.Runtime.dll", 34816, "f1e3f4b13f879808c03c3e1137253e1cc994ee0a6d60d6910f59a6d2bd12ac17"),
        new("System.Security.Cryptography.dll", 1024512, "211cbe2921e58767e739d8e28220cd138497abf55f63f766966ad5fffab6c625"),
        new("System.Text.Encoding.Extensions.dll", 5632, "1e38b0df4034be91e17e459bf8fd8a8bb6c18f861b46530b8255dc09ac7bab66"),
        new("System.Text.Encodings.Web.dll", 55808, "795f360d215bf842e8c56e78569a78d1f58595687a3395aea7b7abef7e100127"),
        new("System.Text.Json.dll", 638976, "8dc8e94fa3a780dc45f9b8c29821b0bf73495efedb3b46ab1915ee54aef91d65"),
        new("System.Text.RegularExpressions.dll", 374784, "c016e13815a12a5bdbbe615d6047f3eafd95a6e6afb24da528afa1ebe6383cdc"),
        new("System.Threading.Thread.dll", 5632, "552cb331220d833c77c17b2901470fade9cbc09c0da5bd850889f6f1904e6da4"),
        new("System.Threading.ThreadPool.dll", 5632, "6f96ba28e26b30ddcd1476d0caeb5925ba8b356a1763d8bcdc2e266ed5922597"),
        new("System.Threading.dll", 34816, "09d3fc96f9f71ae67ff3ac1f52f063137c5b583088605d8c5284c75a900630f0"),
        new("System.Xml.XDocument.dll", 5632, "4f8d9a96ce9bf87a572464dc91377a8fb3cac70e2be35ca8146984e8e447d69a"),
    };

    private static string RuntimeDirectory()
    {
        string? value =
            Environment.GetEnvironmentVariable(
                "EVIX_DIRECT_RUNTIME");

        if (string.IsNullOrWhiteSpace(value) ||
            !Path.IsPathFullyQualified(value) ||
            !Directory.Exists(value))
        {
            throw new InvalidOperationException(
                "EVIX base Runtime directory unavailable.");
        }

        string path = Path.GetFullPath(value);

        RejectLink(path);

        return path;
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) &
            FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException(
                "Runtime symbolic link rejected: " +
                path);
        }
    }

    internal static bool IsBase(string name)
    {
        return Catalog.Any(entry =>
            string.Equals(
                entry.Name,
                name,
                StringComparison.OrdinalIgnoreCase));
    }

    private static Entry Find(string name)
    {
        if (!name.EndsWith(
                ".dll",
                StringComparison.OrdinalIgnoreCase))
        {
            name += ".dll";
        }

        return Catalog.FirstOrDefault(entry =>
            string.Equals(
                entry.Name,
                name,
                StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException(
                "Unknown base Runtime assembly.");
    }

    private static string Inspect(
        string root,
        Entry entry,
        bool verifyHash)
    {
        string path =
            Path.Combine(root, entry.Name);

        if (!File.Exists(path))
            return "MISSING";

        if ((File.GetAttributes(path) &
            FileAttributes.ReparsePoint) != 0)
        {
            return "LINK_REJECTED";
        }

        using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        if (stream.Length != entry.Size)
            return "SIZE_MISMATCH";

        if (!verifyHash)
            return "PRESENT";

        string digest =
            Convert.ToHexString(
                SHA256.HashData(stream))
                .ToLowerInvariant();

        return string.Equals(
            digest,
            entry.Sha256,
            StringComparison.Ordinal)
                ? "VERIFIED"
                : "HASH_MISMATCH";
    }

    private static void Describe(
        Entry entry,
        string state,
        TextWriter output)
    {
        output.WriteLine(
            $"ASSEMBLY={entry.Name} " +
            $"BYTES={entry.Size} " +
            $"KIND=BASE STATE={state}");
    }

    private static int Inventory(
        string root,
        bool verifyHash,
        bool verbose,
        TextWriter output)
    {
        int valid = 0;
        int invalid = 0;
        int unexpected = 0;

        long bytes = 0;

        foreach (Entry entry in Catalog)
        {
            string state =
                Inspect(root, entry, verifyHash);

            if (state is "PRESENT" or "VERIFIED")
            {
                valid++;
                bytes += entry.Size;
            }
            else
            {
                invalid++;
            }

            if (verbose ||
                state is not ("PRESENT" or "VERIFIED"))
            {
                Describe(entry, state, output);
            }
        }

        HashSet<string> expected =
            new(
                Catalog.Select(x => x.Name),
                StringComparer.Ordinal);

        foreach (string path in
            Directory.EnumerateFileSystemEntries(root))
        {
            string name = Path.GetFileName(path);

            if (!name.EndsWith(
                    ".dll",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!expected.Contains(name))
            {
                unexpected++;

                output.WriteLine(
                    $"UNEXPECTED_DLL={name}");
            }
        }

        output.WriteLine(
            $"RUNTIME_PROFILE={ProfileVersion}");

        output.WriteLine(
            $"RUNTIME_BASE_EXPECTED={Catalog.Length}");

        output.WriteLine(
            $"RUNTIME_BASE_VALID={valid}");

        output.WriteLine(
            $"RUNTIME_BASE_INVALID={invalid}");

        output.WriteLine(
            $"RUNTIME_UNEXPECTED_DLLS={unexpected}");

        output.WriteLine(
            $"RUNTIME_BASE_VALID_BYTES={bytes}");

        bool success =
            invalid == 0 &&
            unexpected == 0;

        output.WriteLine(
            verifyHash
                ? $"RUNTIME_BASE_INTEGRITY=" +
                    (success ? "PASS" : "FAIL")
                : $"RUNTIME_BASE_INVENTORY=" +
                    (success ? "PASS" : "FAIL"));

        return success ? 0 : 1;
    }

    internal static bool IsQuery(string[] args)
    {
        if (RuntimeExtensions.IsQuery(args))
            return true;

        return args.Length == 2 &&
            args[1] is "help" or "list" or
                "base" or "summary" or "verify"
            || args.Length == 3 &&
                args[1] == "info";
    }

    private static void Help(TextWriter output)
    {
        output.WriteLine("runtime help");
        output.WriteLine("runtime list");
        output.WriteLine("runtime base");
        output.WriteLine("runtime summary");
        output.WriteLine("runtime info NAME");
        output.WriteLine("runtime verify");

        output.WriteLine("runtime inspect FILE");
        output.WriteLine("runtime dependencies FILE");
        output.WriteLine("runtime closure FILE");

        output.WriteLine("runtime extensions");
        output.WriteLine("runtime profile [NAME ...]");
        output.WriteLine("  Atomically set all enabled extensions.");
        output.WriteLine("  No names: restore Base Runtime profile.");
        output.WriteLine("runtime register ID FILE");
        output.WriteLine("runtime enable NAME");
        output.WriteLine("runtime disable NAME");
        output.WriteLine("runtime unregister NAME");
        output.WriteLine("runtime verify-extensions");

        output.WriteLine(
            "Extension host activation: multiple Zero-Copy pilot");
    }

    public static int Execute(
        string[] args,
        TextWriter output)
    {
        if (args.Length == 1 ||
            (args.Length == 2 &&
                args[1] == "help"))
        {
            Help(output);
            return 0;
        }

        if (args.Length == 3 &&
            args[1] == "inspect")
        {
            return AssemblyMetadata.Describe(
                args[2], output);
        }

        if (RuntimeExtensions.IsCommand(args))
            return Packages.Execute(args, output);

        if (!IsQuery(args))
            throw new ArgumentException(
                "Invalid runtime command.");

        string root = RuntimeDirectory();

        switch (args[1])
        {
            case "list":
            case "base":
                return Inventory(
                    root, false, true, output);

            case "summary":
                return Inventory(
                    root, false, false, output);

            case "verify":
                return Inventory(
                    root, true, true, output);

            case "info":
            {
                Entry entry = Find(args[2]);

                string state =
                    Inspect(root, entry, true);

                Describe(entry, state, output);

                output.WriteLine(
                    $"SHA256={entry.Sha256}");

                return state == "VERIFIED" ? 0 : 1;
            }

            default:
                throw new ArgumentException(
                    "Unknown runtime command.");
        }
    }
}
