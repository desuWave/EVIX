using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace EVIX;

internal static class CommandEngine
{
    private const string Version = "0.2.28";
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
            try
            {
                Terminal.CloseSessions();
            }
            finally
            {
                ProcessJobs.CloseSession();
            }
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

    private sealed class BytePipe
    {
        private readonly byte[] buffer = new byte[65536];

        private readonly object gate = new();

        private int head;
        private int tail;
        private int count;

        private bool readerClosed;
        private bool writerClosed;

        public Stream Reader { get; }
        public Stream Writer { get; }

        public BytePipe()
        {
            Reader = new Endpoint(this, true);
            Writer = new Endpoint(this, false);
        }

        private int Read(Span<byte> destination)
        {
            if (destination.Length == 0)
                return 0;

            lock (gate)
            {
                while (count == 0 &&
                       !writerClosed &&
                       !readerClosed)
                {
                    Monitor.Wait(gate);
                }

                if (readerClosed || count == 0)
                    return 0;

                int size = Math.Min(
                    destination.Length,
                    Math.Min(count, buffer.Length - head));

                buffer.AsSpan(head, size)
                    .CopyTo(destination);

                head = (head + size) % buffer.Length;
                count -= size;

                Monitor.PulseAll(gate);

                return size;
            }
        }

        private void Write(ReadOnlySpan<byte> source)
        {
            lock (gate)
            {
                while (!source.IsEmpty)
                {
                    while (count == buffer.Length &&
                           !readerClosed &&
                           !writerClosed)
                    {
                        Monitor.Wait(gate);
                    }

                    if (readerClosed || writerClosed)
                        throw new IOException(
                            "EVIX pipe closed.");

                    int size = Math.Min(
                        source.Length,
                        Math.Min(
                            buffer.Length - count,
                            buffer.Length - tail));

                    source[..size]
                        .CopyTo(buffer.AsSpan(tail, size));

                    tail = (tail + size) % buffer.Length;
                    count += size;

                    source = source[size..];

                    Monitor.PulseAll(gate);
                }
            }
        }

        private void Close(bool reader)
        {
            lock (gate)
            {
                if (reader)
                    readerClosed = true;
                else
                    writerClosed = true;

                Monitor.PulseAll(gate);
            }
        }

        private sealed class Endpoint : Stream
        {
            private readonly BytePipe pipe;
            private readonly bool reader;

            public Endpoint(BytePipe pipe, bool reader)
            {
                this.pipe = pipe;
                this.reader = reader;
            }

            public override bool CanRead => reader;

            public override bool CanWrite => !reader;

            public override bool CanSeek => false;

            public override long Length =>
                throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public override int Read(
                byte[] buffer, int offset, int count)
            {
                return Read(buffer.AsSpan(offset, count));
            }

            public override int Read(Span<byte> buffer)
            {
                if (!reader)
                    throw new NotSupportedException();

                return pipe.Read(buffer);
            }

            public override void Write(
                byte[] buffer, int offset, int count)
            {
                Write(buffer.AsSpan(offset, count));
            }

            public override void Write(
                ReadOnlySpan<byte> buffer)
            {
                if (reader)
                    throw new NotSupportedException();

                pipe.Write(buffer);
            }

            public override void Flush() { }

            public override long Seek(
                long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    pipe.Close(reader);

                base.Dispose(disposing);
            }
        }
    }

    private sealed record PreparedStage(
        string[] Arguments,
        string? Input,
        string? Output,
        bool Append);

    private static bool IsClipboardQuery(
        string[] args)
    {
        if (args.Length == 0)
            return false;

        if (args[0] == "runtime")
            return RuntimeInventory.IsQuery(args);

        if (args[0] == "epkg")
        {
            if (args.Length == 2 &&
                args[1] == "list")
                return true;

            if (args.Length == 3 &&
                args[1] is "verify" or "path" or "info")
                return true;

            return false;
        }

        return args[0] switch
        {
            "tslist" => args.Length == 1,

            "tsscreen" => args.Length == 2,

            "tscell" => args.Length == 4,

            _ => false
        };
    }

    private static bool IsSystemClipboardPipeline(
        PreparedStage[] stages)
    {
        if (stages.Length != 2)
            return false;

        PreparedStage producer = stages[0];
        PreparedStage consumer = stages[1];

        if (!IsClipboardQuery(producer.Arguments))
            return false;

        if (consumer.Arguments.Length != 1 ||
            !Clipboard.IsCommand(
                consumer.Arguments[0]))
            return false;

        return producer.Input is null &&
            producer.Output is null &&
            consumer.Input is null &&
            consumer.Output is null;
    }

    private static int ExecuteSystemClipboardPipeline(
        PreparedStage[] stages)
    {
        using Clipboard.Capture capture = new();

        int result = ExecuteBinary(
            stages[0].Arguments,
            null,
            capture);

        if (result != 0)
            return result;

        capture.Position = 0;

        return ExecuteBinary(
            stages[1].Arguments,
            capture,
            Stream.Null);
    }

    private static int ExecuteJob(Job job)
    {
        PreparedStage[] stages = job.Stages
            .Select(stage => new PreparedStage(
                stage.Words.Select(Expand).ToArray(),
                stage.Input is null
                    ? null : Expand(stage.Input),
                stage.Output is null
                    ? null : Expand(stage.Output),
                stage.Append))
            .ToArray();

        foreach (PreparedStage stage in stages)
        {
            if (stage.Arguments[0] == "terminal" &&
                (stages.Length != 1 ||
                 stage.Input is not null ||
                 stage.Output is not null))
            {
                throw new FormatException(
                    "Interactive terminal cannot use pipelines or redirection.");
            }
        }

        if (stages.Length == 1)
            return ExecuteStage(stages[0], null, null);

        // Package and session queries must remain
        // on the command controller thread.
        if (IsSystemClipboardPipeline(stages))
            return ExecuteSystemClipboardPipeline(
                stages);

        foreach (PreparedStage stage in stages)
        {
            string name = stage.Arguments[0];

            if (name is "cd" or "export" or "unset" or "exit"
                || ProcessJobs.IsCommand(name)
                || Terminal.IsSessionCommand(name)
                || name == "epkg" || name == "runtime")
            {
                throw new FormatException(
                    "State-changing command inside pipeline.");
            }
        }

        BytePipe[] pipes = Enumerable
            .Range(0, stages.Length - 1)
            .Select(_ => new BytePipe())
            .ToArray();

        Task<int>[] tasks = new Task<int>[stages.Length];

        for (int i = 0; i < stages.Length; i++)
        {
            int index = i;

            Stream? input = index == 0
                ? null : pipes[index - 1].Reader;

            Stream? output = index == stages.Length - 1
                ? null : pipes[index].Writer;

            tasks[index] = Task.Factory.StartNew(
                () => ExecuteStage(
                    stages[index], input, output),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
        }

        Task.WaitAll(tasks);

        return tasks[^1].Result;
    }

    private static int ExecuteStage(
        PreparedStage stage,
        Stream? pipeInput,
        Stream? pipeOutput)
    {
        try
        {
            if (stage.Input is not null)
                pipeInput?.Dispose();

            if (stage.Output is not null)
                pipeOutput?.Dispose();

            using FileStream? fileInput =
                stage.Input is null
                    ? null
                    : File.OpenRead(stage.Input);

            using FileStream? fileOutput =
                stage.Output is null
                    ? null
                    : File.Open(
                        stage.Output,
                        stage.Append
                            ? FileMode.Append
                            : FileMode.Create,
                        FileAccess.Write);

            Stream? input = fileInput ?? pipeInput;

            Stream output =
                (Stream?)fileOutput ??
                pipeOutput ??
                Console.OpenStandardOutput();

            int result = ExecuteBinary(
                stage.Arguments, input, output);

            output.Flush();

            return result;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"EVIX: {ex.Message}");

            return 1;
        }
        finally
        {
            pipeInput?.Dispose();
            pipeOutput?.Dispose();
        }
    }

    private static int ExecuteBinary(
        string[] args, Stream? input, Stream output)
    {
        try
        {
            if (Clipboard.IsCommand(args[0]))
                return Clipboard.Execute(args, input);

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
            : Task.Run(() =>
                FeedBinary(
                    input,
                    process.StandardInput.BaseStream));

        Task read = Task.Run(() =>
            process.StandardOutput.BaseStream
                .CopyTo(output));

        Task exited = process.WaitForExitAsync();

        try
        {
            List<Task> pending = new()
            {
                write, read, exited
            };

            while (pending.Count > 0)
            {
                Task finished = Task.WhenAny(pending)
                    .GetAwaiter().GetResult();

                pending.Remove(finished);

                finished.GetAwaiter().GetResult();

                if (ReferenceEquals(finished, exited))
                    input?.Dispose();
            }

            return process.ExitCode;
        }
        catch
        {
            input?.Dispose();

            if (!process.HasExited)
                process.Kill();

            process.WaitForExit();

            try
            {
                Task.WhenAll(write, read)
                    .GetAwaiter().GetResult();
            }
            catch
            {
            }

            throw;
        }
    }

    private static void FeedBinary(
        Stream source, Stream destination)
    {
        byte[] buffer = new byte[16384];

        try
        {
            while (true)
            {
                int count = source.Read(
                    buffer, 0, buffer.Length);

                if (count == 0)
                    break;

                try
                {
                    destination.Write(buffer, 0, count);
                    destination.Flush();
                }
                catch (IOException)
                {
                    break;
                }
            }
        }
        catch (ObjectDisposedException)
        {
            // Process exited while stdin was being read.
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
                        "false exit spawn jobs poll wait kill reap pty ptyrun terminal " +
                        "tsnew tslist tssend tsread tsresize tswait tsclose " +
                        "screen screenprobe tsscreen tscell " +
                        "tstype tskey tsbytes epkg runtime ecp evix-clipboard-set");
                    output.WriteLine(
                        "Operators: ; && || | < > >>");

                    output.WriteLine(
                        "Clipboard: ecp TEXT | COMMAND pipe ecp");

                    output.WriteLine(
                        "Clipboard input: ecp < FILE");

                    output.WriteLine(
                        "Clipboard alias: evix-clipboard-set");

                    output.WriteLine(
                        "System queries: epkg list/verify/path/info, " +
                        "tslist, tsscreen, tscell | ecp");
                    break;

                case "tstype":
                case "tskey":
                case "tsbytes":
                case "tsscreen":
                case "tscell":
                case "tsnew":
                case "tslist":
                case "tssend":
                case "tsread":
                case "tsresize":
                case "tswait":
                case "tsclose":
                    return Terminal.SessionCommand(
                        args, output);

                case "terminal":
                    return Terminal.Interactive(args);

                case "ptyrun":
                    return Terminal.Run(args, output);

                case "pty":
                    return Terminal.Probe(output);

                case "screen":
                    return TerminalScreen.Render(
                        args, output);

                case "screenprobe":
                    return TerminalScreen.Probe(output);

                case "runtime":
                    return RuntimeInventory.Execute(
                        args, output);

                case "epkg":
                    return Packages.Execute(
                        args, output);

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
