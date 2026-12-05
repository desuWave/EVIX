using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EVIX;

internal static class Program
{
    private const string Version = "0.0.1";

    private static int Main(string[] args)
    {
        if (args.Length > 0)
            return Execute(args);

        Console.WriteLine($"EVIX.Android {Version}");
        Console.WriteLine("Type help for available commands.");

        while (true)
        {
            if (!Console.IsInputRedirected)
                Console.Write("evix> ");

            string? line = Console.ReadLine();

            if (line is null)
                return 0;

            try
            {
                string[] tokens = Tokenize(line);

                if (tokens.Length == 0)
                    continue;

                if (tokens[0] == "exit")
                    return 0;

                Execute(tokens);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"EVIX: {ex.Message}");
            }
        }
    }

    private static string[] Tokenize(string line)
    {
        List<string> tokens = new();
        StringBuilder buffer = new();

        char quote = '\0';
        bool started = false;

        foreach (char c in line)
        {
            if (quote != '\0')
            {
                if (c == quote)
                    quote = '\0';
                else
                    buffer.Append(c);
            }
            else if (c == '"' || c == '\'')
            {
                quote = c;
                started = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (started)
                {
                    tokens.Add(buffer.ToString());
                    buffer.Clear();
                    started = false;
                }
            }
            else
            {
                buffer.Append(c);
                started = true;
            }
        }

        if (quote != '\0')
            throw new FormatException("Unclosed quotation.");

        if (started)
            tokens.Add(buffer.ToString());

        return tokens.ToArray();
    }

    private static string Required(
        string[] args, int index)
    {
        if (args.Length <= index)
            throw new ArgumentException(
                "Missing argument.");

        return args[index];
    }

    private static int Execute(string[] args)
    {
        try
        {
            switch (args[0])
            {
                case "help":
                    Console.WriteLine(
                        "help version info pwd cd ls cat " +
                        "echo mkdir touch run exit");
                    break;

                case "version":
                    Console.WriteLine(
                        $"EVIX.Android {Version}");
                    break;

                case "info":
                    Console.WriteLine(
                        $"OS: {RuntimeInformation.OSDescription}");
                    Console.WriteLine(
                        $"Architecture: " +
                        RuntimeInformation.ProcessArchitecture);
                    Console.WriteLine(
                        $"Runtime: " +
                        RuntimeInformation.FrameworkDescription);
                    Console.WriteLine(
                        $"Processors: {Environment.ProcessorCount}");
                    Console.WriteLine(
                        $"PID: {Environment.ProcessId}");
                    break;

                case "pwd":
                    Console.WriteLine(
                        Directory.GetCurrentDirectory());
                    break;

                case "cd":
                    Directory.SetCurrentDirectory(
                        Required(args, 1));
                    break;

                case "ls":
                    string path = args.Length > 1
                        ? args[1] : ".";

                    foreach (string entry in
                        Directory.EnumerateFileSystemEntries(path)
                            .OrderBy(x => x, StringComparer.Ordinal))
                    {
                        Console.WriteLine(
                            Path.GetFileName(entry) +
                            (Directory.Exists(entry) ? "/" : ""));
                    }
                    break;

                case "cat":
                    using (var stream = File.OpenRead(
                        Required(args, 1)))
                    {
                        stream.CopyTo(Console.OpenStandardOutput());
                    }
                    break;

                case "echo":
                    Console.WriteLine(
                        string.Join(" ", args.Skip(1)));
                    break;

                case "mkdir":
                    Directory.CreateDirectory(
                        Required(args, 1));
                    break;

                case "touch":
                    using (File.Open(
                        Required(args, 1),
                        FileMode.OpenOrCreate,
                        FileAccess.Write))
                    {
                    }
                    File.SetLastWriteTimeUtc(
                        args[1], DateTime.UtcNow);
                    break;

                case "run":
                    return RunExternal(args);

                case "exit":
                    return 0;

                default:
                    Console.Error.WriteLine(
                        $"Unknown command: {args[0]}");
                    return 127;
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"EVIX: {ex.Message}");
            return 1;
        }
    }

    private static int RunExternal(string[] args)
    {
        ProcessStartInfo start = new()
        {
            FileName = Required(args, 1),
            UseShellExecute = false
        };

        foreach (string argument in args.Skip(2))
            start.ArgumentList.Add(argument);

        using Process process =
            Process.Start(start)
            ?? throw new InvalidOperationException(
                "Cannot start process.");

        process.WaitForExit();

        return process.ExitCode;
    }
}
