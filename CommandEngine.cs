using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EVIX;

internal static class CommandEngine
{
    private const string Version = "0.0.4";
    private static int status;
    private static bool exiting;

    private sealed record Token(
        string Value, bool Operator);

    private sealed class Stage
    {
        public List<string> Words { get; } = new();
        public string? Input;
        public string? Output;
        public bool Append;
    }

    private sealed class Job
    {
        public string Condition = ";";
        public List<Stage> Stages { get; } = new();
    }

    public static int Main(string[] args)
    {
        try
        {
            return RunSession(args);
        }
        finally
        {
            ProcessJobs.CloseSession();
        }
    }

    private static int RunSession(string[] args)
    {
        if (args.Length > 0)
        {
            if (args[0] == "-c")
                return args.Length == 2
                    ? Evaluate(args[1]) : 2;

            return ExecuteBinary(
                args, null,
                Console.OpenStandardOutput());
        }

        Console.WriteLine($"EVIX.Android {Version}");
        Console.WriteLine("Type help for available commands.");

        while (!exiting)
        {
            if (!Console.IsInputRedirected)
                Console.Write("evix> ");

            string? line = Console.ReadLine();

            if (line is null)
                break;

            status = Evaluate(line);
        }

        return status;
    }

    private static List<Token> Lex(string line)
    {
        List<Token> result = new();
        StringBuilder word = new();
        char quote = '\0';

        void Flush()
        {
            if (word.Length == 0)
                return;

            result.Add(new Token(word.ToString(), false));
            word.Clear();
        }

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];

            if (c == '\\' && quote != '\'')
            {
                if (i + 1 >= line.Length)
                    throw new FormatException("Incomplete escape.");

                word.Append(c);
                word.Append(line[++i]);
                continue;
            }

            if (quote != '\0')
            {
                word.Append(c);

                if (c == quote)
                    quote = '\0';

                continue;
            }

            if (c == '\'' || c == '"')
            {
                quote = c;
                word.Append(c);
                continue;
            }

            if (char.IsWhiteSpace(c))
            {
                Flush();
                continue;
            }

            if (";|&<>".Contains(c))
            {
                Flush();

                string op = c.ToString();

                if (i + 1 < line.Length &&
                    line[i + 1] == c &&
                    "|&>".Contains(c))
                {
                    op += line[++i];
                }

                if (op == "&")
                    throw new FormatException(
                        "Background execution not implemented.");

                result.Add(new Token(op, true));
                continue;
            }

            word.Append(c);
        }

        if (quote != '\0')
            throw new FormatException("Unclosed quotation.");

        Flush();
        return result;
    }

    private static string Expand(string raw)
    {
        StringBuilder value = new();
        char quote = '\0';

        for (int i = 0; i < raw.Length; i++)
        {
            char c = raw[i];

            if (c == '\\' && quote != '\'')
            {
                value.Append(raw[++i]);
                continue;
            }

            if (c == '\'' || c == '"')
            {
                if (quote == '\0')
                {
                    quote = c;
                    continue;
                }

                if (quote == c)
                {
                    quote = '\0';
                    continue;
                }
            }

            if (c == '$' && quote != '\'' &&
                i + 1 < raw.Length)
            {
                if (raw[i + 1] == '?')
                {
                    value.Append(status);
                    i++;
                    continue;
                }

                int start = i + 1;
                int end = start;

                if (char.IsLetter(raw[start]) ||
                    raw[start] == '_')
                {
                    while (end < raw.Length &&
                        (char.IsLetterOrDigit(raw[end]) ||
                         raw[end] == '_'))
                    {
                        end++;
                    }

                    string name = raw[start..end];

                    value.Append(
                        Environment.GetEnvironmentVariable(name));

                    i = end - 1;
                    continue;
                }
            }

            value.Append(c);
        }

        return value.ToString();
    }

    private static List<Job> Parse(List<Token> tokens)
    {
        List<Job> jobs = new();

        if (tokens.Count == 0)
            return jobs;

        Job job = new();
        Stage stage = new();

        void FinishStage()
        {
            if (stage.Words.Count == 0)
                throw new FormatException("Missing command.");

            job.Stages.Add(stage);
            stage = new Stage();
        }

        for (int i = 0; i < tokens.Count; i++)
        {
            Token token = tokens[i];

            if (!token.Operator)
            {
                stage.Words.Add(token.Value);
                continue;
            }

            switch (token.Value)
            {
                case "<":
                case ">":
                case ">>":
                    if (++i >= tokens.Count ||
                        tokens[i].Operator)
                    {
                        throw new FormatException(
                            "Missing redirection path.");
                    }

                    if (token.Value == "<")
                    {
                        if (stage.Input is not null)
                            throw new FormatException(
                                "Duplicate input redirection.");

                        stage.Input = tokens[i].Value;
                    }
                    else
                    {
                        if (stage.Output is not null)
                            throw new FormatException(
                                "Duplicate output redirection.");

                        stage.Output = tokens[i].Value;
                        stage.Append = token.Value == ">>";
                    }
                    break;

                case "|":
                    FinishStage();
                    break;

                case ";":
                case "&&":
                case "||":
                    FinishStage();
                    jobs.Add(job);

                    job = new Job
                    {
                        Condition = token.Value
                    };

                    if (i == tokens.Count - 1 &&
                        token.Value == ";")
                    {
                        return jobs;
                    }
                    break;
            }
        }

        FinishStage();
        jobs.Add(job);
        return jobs;
    }

    private static int Evaluate(string line)
    {
        try
        {
            List<Job> jobs = Parse(Lex(line));

            foreach (Job job in jobs)
            {
                if (exiting)
                    break;

                if (job.Condition == "&&" && status != 0)
                    continue;

                if (job.Condition == "||" && status == 0)
                    continue;

                status = ExecuteJob(job);
            }

            return status;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"EVIX: {ex.Message}");
            return status = 2;
        }
    }

    private static int ExecuteJob(Job job)
    {
        foreach (Stage stage in job.Stages)
        {
            string name = Expand(stage.Words[0]);

            if (job.Stages.Count > 1 &&
                (name is "cd" or "export" or "unset" or "exit"
                    || ProcessJobs.IsCommand(name)))
            {
                throw new FormatException(
                    "State-changing command inside pipeline.");
            }
        }

        MemoryStream? pipe = null;
        int result = 0;

        try
        {
            for (int i = 0; i < job.Stages.Count; i++)
            {
                Stage stage = job.Stages[i];

                string[] args = stage.Words
                    .Select(Expand).ToArray();

                bool piped = i + 1 < job.Stages.Count;

                using FileStream? fileInput =
                    stage.Input is null
                        ? null
                        : File.OpenRead(Expand(stage.Input));

                Stream? input = fileInput ?? (Stream?)pipe;

                using FileStream? fileOutput =
                    stage.Output is null
                        ? null
                        : File.Open(
                            Expand(stage.Output),
                            stage.Append
                                ? FileMode.Append
                                : FileMode.Create,
                            FileAccess.Write);

                MemoryStream? next = piped
                    ? new MemoryStream()
                    : null;

                try
                {
                    Stream output =
                        (Stream?)fileOutput ??
                        (Stream?)next ??
                        Console.OpenStandardOutput();

                    result = ExecuteBinary(
                        args, input, output);

                    output.Flush();

                    if (next is not null)
                        next.Position = 0;
                }
                catch
                {
                    next?.Dispose();
                    throw;
                }

                pipe?.Dispose();
                pipe = next;

                if (exiting)
                    break;
            }

            return result;
        }
        finally
        {
            pipe?.Dispose();
        }
    }

    private static int ExecuteBinary(
        string[] args, Stream? input, Stream output)
    {
        try
        {
            if (args[0] == "cat")
            {
                if (args.Length == 1)
                {
                    Stream source = input ??
                        Console.OpenStandardInput();

                    source.CopyTo(output);
                }
                else
                {
                    foreach (string path in args.Skip(1))
                    {
                        using FileStream source =
                            File.OpenRead(path);

                        source.CopyTo(output);
                    }
                }

                return 0;
            }

            if (args[0] == "run")
                return ExternalBinary(
                    args.Skip(1).ToArray(),
                    input, output);

            using StreamWriter writer = new(
                output,
                new UTF8Encoding(false),
                4096,
                leaveOpen: true);

            writer.AutoFlush = true;

            return Dispatch(args, null, writer);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"EVIX: {ex.Message}");

            return 1;
        }
    }

    private static int ExternalBinary(
        string[] args, Stream? input, Stream output)
    {
        ProcessStartInfo start = new()
        {
            FileName = Arg(args, 0),
            UseShellExecute = false,
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true
        };

        foreach (string arg in args.Skip(1))
            start.ArgumentList.Add(arg);

        using Process process = Process.Start(start)
            ?? throw new InvalidOperationException(
                "Cannot start process.");

        Task write = input is null
            ? Task.CompletedTask
            : FeedBinary(
                input,
                process.StandardInput.BaseStream);

        Task read = process.StandardOutput
            .BaseStream.CopyToAsync(output);

        try
        {
            Task.WhenAll(write, read)
                .GetAwaiter().GetResult();

            process.WaitForExit();

            return process.ExitCode;
        }
        catch
        {
            if (!process.HasExited)
                process.Kill();

            process.WaitForExit();
            throw;
        }
    }

    private static async Task FeedBinary(
        Stream source, Stream destination)
    {
        try
        {
            await source.CopyToAsync(destination);
            await destination.FlushAsync();
        }
        catch (IOException)
        {
            // Consumer may close stdin early.
        }
        finally
        {
            try
            {
                destination.Dispose();
            }
            catch (IOException)
            {
            }
        }
    }

    private static string Arg(string[] args, int index)
    {
        if (index >= args.Length)
            throw new ArgumentException("Missing argument.");

        return args[index];
    }

    private static int Dispatch(
        string[] args, string? input, TextWriter output)
    {
        try
        {
            if (ProcessJobs.IsCommand(args[0]))
                return ProcessJobs.Execute(args, output);

            switch (args[0])
            {
                case "help":
                    output.WriteLine(
                        "help version info pwd cd ls cat echo " +
                        "mkdir touch run export unset env true " +
                        "false exit spawn jobs poll wait kill reap");
                    output.WriteLine(
                        "Operators: ; && || | < > >>");
                    break;

                case "version":
                    output.WriteLine($"EVIX.Android {Version}");
                    break;

                case "info":
                    output.WriteLine(
                        $"OS: {RuntimeInformation.OSDescription}");
                    output.WriteLine(
                        $"Architecture: " +
                        RuntimeInformation.ProcessArchitecture);
                    output.WriteLine(
                        $"Runtime: " +
                        RuntimeInformation.FrameworkDescription);
                    output.WriteLine(
                        $"Processors: {Environment.ProcessorCount}");
                    output.WriteLine(
                        $"PID: {Environment.ProcessId}");
                    break;

                case "pwd":
                    output.WriteLine(
                        Directory.GetCurrentDirectory());
                    break;

                case "cd":
                    Directory.SetCurrentDirectory(
                        args.Length > 1
                            ? args[1]
                            : Environment.GetFolderPath(
                                Environment.SpecialFolder.UserProfile));
                    break;

                case "ls":
                    foreach (string entry in
                        Directory.EnumerateFileSystemEntries(
                            args.Length > 1 ? args[1] : ".")
                        .OrderBy(x => x, StringComparer.Ordinal))
                    {
                        output.WriteLine(
                            Path.GetFileName(entry) +
                            (Directory.Exists(entry) ? "/" : ""));
                    }
                    break;

                case "echo":
                    output.WriteLine(
                        string.Join(" ", args.Skip(1)));
                    break;

                case "cat":
                case "run":
                    throw new InvalidOperationException(
                        "Binary command dispatch required.");
                case "mkdir":
                    Directory.CreateDirectory(Arg(args, 1));
                    break;

                case "touch":
                    using (File.Open(
                        Arg(args, 1),
                        FileMode.OpenOrCreate,
                        FileAccess.Write))
                    {
                    }

                    File.SetLastWriteTimeUtc(
                        args[1], DateTime.UtcNow);
                    break;

                case "export":
                    string pair = Arg(args, 1);
                    int split = pair.IndexOf('=');

                    if (split <= 0)
                        throw new FormatException(
                            "Expected NAME=VALUE.");

                    Environment.SetEnvironmentVariable(
                        pair[..split], pair[(split + 1)..]);
                    break;

                case "unset":
                    Environment.SetEnvironmentVariable(
                        Arg(args, 1), null);
                    break;

                case "env":
                    foreach (string key in
                        Environment.GetEnvironmentVariables()
                        .Keys.Cast<string>()
                        .OrderBy(x => x, StringComparer.Ordinal))
                    {
                        output.WriteLine(
                            $"{key}=" +
                            Environment.GetEnvironmentVariable(key));
                    }
                    break;

                case "true":
                    return 0;

                case "false":
                    return 1;

                case "exit":
                    int code = args.Length > 1
                        ? int.Parse(args[1]) : status;

                    exiting = true;
                    return code;

                default:
                    Console.Error.WriteLine(
                        $"Unknown command: {args[0]}");
                    return 127;
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"EVIX: {ex.Message}");
            return 1;
        }
    }

}
