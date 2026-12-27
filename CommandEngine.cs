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

    private static bool ValidScriptDigest(string value)
        => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static bool ScriptDigestMatches(byte[] bytes, string expected)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))
            .Equals(expected, StringComparison.OrdinalIgnoreCase);

    // EVS: validate the entire file before performing any command.
    // A digest supplied by the invoking operator authorizes exact script bytes.
    // Each privileged batch also binds its exact manifest bytes.
    private static int Script(string[] args, TextWriter output)
    {
        if (args.Length is not (3 or 4) || (args[1] != "verify" && args[1] != "run"))
            throw new ArgumentException("Usage: script verify|run FILE [SHA256]");
        string? authorizedHash = args.Length == 4 ? args[3] : null;
        if (authorizedHash != null && !ValidScriptDigest(authorizedHash))
            throw new ArgumentException("EVS_AUTHORIZATION_HASH_INVALID");

        var body = new List<(int Line, Job Job)>();
        var cleanup = new List<(int Line, Job Job)>();
        bool final = false;
        int lineNumber = 0;
        var path = Path.GetFullPath(args[2]);
        try
        {
            using var file = File.OpenRead(path);
            if (file.Length > 1048576)
                throw new FormatException("Script exceeds 1 MiB.");
            byte[] scriptBytes = new byte[checked((int)file.Length)];
            file.ReadExactly(scriptBytes);
            if (file.ReadByte() != -1)
                throw new FormatException("Script changed during read.");
            if (authorizedHash != null &&
                !ScriptDigestMatches(scriptBytes, authorizedHash))
                throw new FormatException("EVS_AUTHORIZATION_HASH_MISMATCH");
            using var reader = new StreamReader(
                new MemoryStream(scriptBytes, false), new UTF8Encoding(false, true), false);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                if (lineNumber > 4096 || line.Length > 65536)
                    throw new FormatException("Script limit exceeded.");
                line = line.Trim();
                if (lineNumber == 1) line = line.TrimStart('\uFEFF');
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line == "@finally")
                {
                    if (final) throw new FormatException("Duplicate @finally.");
                    final = true;
                    continue;
                }
                var jobs = Parse(Lex(line));
                // One job per line in v1; no masked errors or pipelines.
                if (jobs.Count != 1 || jobs[0].Stages.Count != 1)
                    throw new FormatException("EVS v1 requires one command per line.");
                var word = jobs[0].Stages[0].Words[0];
                // Literal command names prevent expansion into session controls.
                if (!System.Text.RegularExpressions.Regex.IsMatch(word, "^[a-z][a-z0-9-]*$") ||
                    word is "script" or "exit" or "terminal" or "cat" or "run" ||
                    ProcessJobs.IsCommand(word) || Terminal.IsSessionCommand(word) ||
                    Clipboard.IsCommand(word))
                    throw new FormatException("Unsupported EVS command: " + word);
                var stage = jobs[0].Stages[0];
                if (word is "qualify" or "ptyrun")
                    throw new FormatException("Unsupported EVS command: " + word);
                if (word == "batch")
                {
                    if (authorizedHash == null)
                        throw new FormatException("EVS_BATCH_AUTHORIZATION_REQUIRED");
                    if (stage.Words.Count != 3 ||
                        stage.Input != null || stage.Output != null ||
                        !System.Text.RegularExpressions.Regex.IsMatch(
                            stage.Words[1], @"\A[A-Za-z0-9_./-]+\z") ||
                        !Path.IsPathFullyQualified(stage.Words[1]) ||
                        !ValidScriptDigest(stage.Words[2]))
                        throw new FormatException("EVS_BATCH_LITERAL_PATH_AND_HASH_REQUIRED");
                }
                (final ? cleanup : body).Add((lineNumber, jobs[0]));
            }
            if (body.Count == 0) throw new FormatException("Empty script.");
            if (final && cleanup.Count == 0) throw new FormatException("Empty @finally.");
        }
        catch (Exception ex)
        {
            output.WriteLine($"SCRIPT_SYNTAX=FAIL LINE={lineNumber} ERROR={ex.Message}");
            return 2;
        }
        output.WriteLine($"SCRIPT_SYNTAX=PASS BODY={body.Count} FINALLY={cleanup.Count}");
        if (args[1] == "verify") return 0;
        int primary = 0, secondary = 0;
        int Run((int Line, Job Job) item)
        {
            output.WriteLine($"SCRIPT_LINE={item.Line}");
            int result;
            try
            {
                var stage = item.Job.Stages[0];
                result = stage.Words[0] == "batch"
                    ? RunBatch(new[] { "batch", stage.Words[1] }, output,
                        out _, stage.Words[2])
                    : ExecuteJob(item.Job);
            }
            catch (Exception ex) { output.WriteLine($"SCRIPT_ERROR={ex.Message}"); result = 2; }
            status = result;
            output.WriteLine($"SCRIPT_LINE_EXIT={result}");
            return result;
        }
        status = 0;
        try
        {
            foreach (var item in body)
            {
                primary = Run(item);
                if (primary != 0) break;
            }
        }
        finally
        {
            foreach (var item in cleanup)
            {
                int result = Run(item);
                if (secondary == 0) secondary = result;
            }
        }
        output.WriteLine($"SCRIPT_BODY_EXIT={primary}");
        output.WriteLine($"SCRIPT_FINALLY_EXIT={secondary}");
        int code = primary != 0 ? primary : secondary;
        output.WriteLine($"SCRIPT_EXIT={code}");
        return code;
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
            if ((stage.Arguments[0] is "terminal" or "script") &&
                (stages.Length != 1 ||
                 stage.Input is not null ||
                 stage.Output is not null))
            {
                throw new FormatException(
                    "Terminal or script cannot use pipelines or redirection.");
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
                || name == "epkg" || name == "runtime" || name == "space")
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

    private sealed record Space(
        string Parent,
        double X,
        double Y,
        double Z,
        double Alpha,
        double RX = 0,
        double RY = 0,
        double RZ = 0,
        double SX = 1,
        double SY = 1,
        double SZ = 1,
        double[]? Vertices = null,
        int[]? Triangles = null,
        string Color = "FFFFFFFF",
        double[]? UV = null,
        int TextureWidth = 0,
        int TextureHeight = 0,
        string? Texture = null,
        double Rate = 1,
        double Offset = 0,
        double VX = 0,
        double VY = 0,
        double VZ = 0,
        string? LiveSource = null,
        int LiveWidth = 0,
        int LiveHeight = 0,
        double[]? LiveCamera = null);

    private const int SpaceLimit = 4096;
    private const int ProfileLimit = 16;

    private static Dictionary<string, Space> spaces =
        new(StringComparer.Ordinal);

    private static readonly
        Dictionary<string, Dictionary<string, Space>>
        spaceProfiles = new(StringComparer.Ordinal)
        {
            ["default"] = new(StringComparer.Ordinal)
        };

    private static string SpaceName(string name)
    {
        if (name.Length is < 1 or > 64 ||
            !name.All(c =>
                char.IsAsciiLetterOrDigit(c) ||
                c == '_' || c == '-'))
            throw new ArgumentException(
                "Invalid space or profile name.");

        return name;
    }

    private static double SpaceNumber(string text)
    {
        if (!double.TryParse(
                text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out double value) ||
            !double.IsFinite(value))
            throw new ArgumentException(
                "Expected a finite number.");

        return value;
    }

    private static Space FindSpace(string name)
    {
        return spaces.TryGetValue(name, out Space? space)
            ? space
            : throw new ArgumentException(
                "Unknown space: " + name);
    }

    private static void RequireParent(string parent)
    {
        if (parent != "root")
            _ = FindSpace(parent);
    }

    private static bool InsideSpace(
        string name,
        string ancestor)
    {
        while (name != "root")
        {
            if (name == ancestor)
                return true;

            name = FindSpace(name).Parent;
        }

        return ancestor == "root";
    }

    private static Dictionary<string, Space>
        CopySpaces(Dictionary<string, Space> source)
    {
        return new(source, StringComparer.Ordinal);
    }

    private const int SpaceStateLimit =
        32 * 1024 * 1024;

    private sealed record SpaceState(
        int Version,
        Dictionary<string, Space> Active,
        Dictionary<string, Dictionary<string, Space>>
            Profiles);

    private static void ValidateSpaceMap(
        Dictionary<string, Space> map)
    {
        if (map is null || map.Count > SpaceLimit)
            throw new InvalidDataException(
                "Invalid space map.");

        long totalVertices = 0;
        long totalTriangles = 0;
        long totalTextureBytes = 0;

        foreach (var item in map)
        {
            string name = SpaceName(item.Key);
            Space value = item.Value;

            if (name == "root" ||
                value is null ||
                value.Parent is null ||
                !double.IsFinite(value.X) ||
                !double.IsFinite(value.Y) ||
                !double.IsFinite(value.Z) ||
                !double.IsFinite(value.Alpha) ||
                value.Alpha < 0 ||
                value.Alpha > 1 ||
                !double.IsFinite(value.RX) ||
                !double.IsFinite(value.RY) ||
                !double.IsFinite(value.RZ) ||
                !double.IsFinite(value.SX) ||
                !double.IsFinite(value.SY) ||
                !double.IsFinite(value.SZ) ||
                value.SX <= 0 ||
                value.SY <= 0 ||
                value.SZ <= 0)
            {
                throw new InvalidDataException(
                    "Invalid stored space.");
            }

            SpaceName(value.Parent);

            ValidateMesh(value);
            ValidateTexture(value);
            ValidateClock(value);
            ValidateLive(value);

            totalTextureBytes +=
                (value.Texture?.Length ?? 0) / 2;

            if (totalTextureBytes > 1048576)
                throw new InvalidDataException("Space map texture limit exceeded.");

            totalVertices += (value.Vertices?.Length ?? 0) / 3;
            totalTriangles += (value.Triangles?.Length ?? 0) / 3;

            if (totalVertices > 16384 || totalTriangles > 32768)
                throw new InvalidDataException("Space map geometry limit exceeded.");

            string current = name;
            int depth = 0;

            while (current != "root")
            {
                if (++depth > map.Count ||
                    !map.TryGetValue(
                        current, out Space? node) ||
                    node is null ||
                    node.Parent is null)
                {
                    throw new InvalidDataException(
                        "Invalid stored space hierarchy.");
                }

                current = node.Parent;
            }
        }
    }

    private static void ValidateSpaceState(
        SpaceState state)
    {
        if (state.Version != 1 ||
            state.Profiles is null ||
            state.Profiles.Count > ProfileLimit ||
            !state.Profiles.ContainsKey("default") ||
            state.Profiles.ContainsKey("factory"))
        {
            throw new InvalidDataException(
                "Invalid interspace state.");
        }

        ValidateSpaceMap(state.Active);

        foreach (var profile in state.Profiles)
        {
            SpaceName(profile.Key);
            ValidateSpaceMap(profile.Value);
        }
    }

    private static void RejectSpaceLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null ||
            Directory.Exists(path))
        {
            throw new IOException(
                "Invalid interspace storage path.");
        }
    }

    private static SpaceState ReadSpaceState(
        string path)
    {
        RejectSpaceLink(path);

        if (!File.Exists(path))
        {
            return new SpaceState(
                1,
                new(StringComparer.Ordinal),
                new(StringComparer.Ordinal)
                {
                    ["default"] =
                        new(StringComparer.Ordinal)
                });
        }

        using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);

        if (stream.Length <= 0 ||
            stream.Length > SpaceStateLimit)
        {
            throw new InvalidDataException(
                "Invalid interspace state size.");
        }

        SpaceState state =
            System.Text.Json.JsonSerializer
                .Deserialize<SpaceState>(stream)
            ?? throw new InvalidDataException(
                "Invalid interspace state.");

        ValidateSpaceState(state);

        return state;
    }

    private static void WriteSpaceState(
        string path)
    {
        SpaceState state = new(
            1, spaces, spaceProfiles);

        ValidateSpaceState(state);

        byte[] data =
            System.Text.Json.JsonSerializer
                .SerializeToUtf8Bytes(state);

        if (data.Length > SpaceStateLimit)
            throw new IOException(
                "Interspace storage limit reached.");

        string temporary =
            path + "." +
            Guid.NewGuid().ToString("N") +
            ".tmp";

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

            RejectSpaceLink(path);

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

    private static int PersistentInterspace(
        string[] args, TextWriter output)
    {
        string action =
            args.Length > 1 ? args[1] : "help";

        if (action == "help")
            return Interspace(args, output);

        string home =
            Environment.GetEnvironmentVariable("HOME")
            ?? throw new IOException(
                "EVIX HOME unavailable.");

        if (!Path.IsPathFullyQualified(home) ||
            !Directory.Exists(home))
        {
            throw new IOException(
                "Invalid EVIX HOME.");
        }

        string path = Path.Combine(
            home, ".evix-interspace.json");

        string lockPath = path + ".lock";

        RejectSpaceLink(lockPath);

        using FileStream lease = new(
            lockPath,
            FileMode.OpenOrCreate,
            FileAccess.ReadWrite,
            FileShare.None);

        SpaceState state = ReadSpaceState(path);

        spaces = state.Active;

        spaceProfiles.Clear();

        foreach (var profile in state.Profiles)
        {
            spaceProfiles.Add(
                profile.Key, profile.Value);
        }

        using StringWriter report = new();

        int result = Interspace(args, report);

        if (result != 0)
            return result;

        if (action is not ("list" or "profiles" or "compose" or "matrix" or "geometry" or "textureinfo" or "render" or "lit" or "time" or "at" or "view" or "liveinfo" or "stream"))
            WriteSpaceState(path);

        output.Write(report.ToString());

        return 0;
    }
    private static (double Sin, double Cos)
        SpaceAngle(double degrees)
    {
        double angle =
            Math.IEEERemainder(degrees, 360);

        return angle switch
        {
            0 => (0, 1),
            90 => (1, 0),
            -90 => (-1, 0),
            180 or -180 => (0, -1),

            _ => (
                Math.Sin(angle * Math.PI / 180),
                Math.Cos(angle * Math.PI / 180))
        };
    }

    // Row-major 3x4 affine matrix.
    // Local transform: T * Rz * Ry * Rx * S.
    private static double[] LocalMatrix(Space s)
    {
        var (ax, bx) = SpaceAngle(s.RX);
        var (ay, by) = SpaceAngle(s.RY);
        var (az, bz) = SpaceAngle(s.RZ);

        return new double[]
        {
            bz * by * s.SX,
            (bz * ay * ax - az * bx) * s.SY,
            (bz * ay * bx + az * ax) * s.SZ,
            s.X,

            az * by * s.SX,
            (az * ay * ax + bz * bx) * s.SY,
            (az * ay * bx - bz * ax) * s.SZ,
            s.Y,

            -ay * s.SX,
            by * ax * s.SY,
            by * bx * s.SZ,
            s.Z
        };
    }

    private static double[] MultiplySpaceMatrix(
        double[] parent,
        double[] child)
    {
        double[] result = new double[12];

        for (int row = 0; row < 3; row++)
        {
            int r = row * 4;

            for (int column = 0;
                 column < 4; column++)
            {
                result[r + column] =
                    parent[r] * child[column] +
                    parent[r + 1] * child[4 + column] +
                    parent[r + 2] * child[8 + column];

                if (column == 3)
                    result[r + column] += parent[r + 3];

                if (!double.IsFinite(result[r + column]))
                    throw new OverflowException(
                        column == 3
                            ? "World coordinate overflow."
                            : "World matrix overflow.");

                if (result[r + column] == 0)
                    result[r + column] = 0;
            }
        }

        return result;
    }

    private static int OrientSpace(
        string[] args, TextWriter output)
    {
        if (args.Length != 9)
            throw new ArgumentException(
                "Usage: space orient NAME RX RY RZ SX SY SZ");

        string name = args[2];

        Space space = FindSpace(name);

        double rx = SpaceNumber(args[3]);
        double ry = SpaceNumber(args[4]);
        double rz = SpaceNumber(args[5]);

        double sx = SpaceNumber(args[6]);
        double sy = SpaceNumber(args[7]);
        double sz = SpaceNumber(args[8]);

        if (sx <= 0 || sy <= 0 || sz <= 0)
            throw new ArgumentException(
                "Scale must be positive.");

        spaces[name] = space with
        {
            RX = rx,
            RY = ry,
            RZ = rz,
            SX = sx,
            SY = sy,
            SZ = sz
        };

        output.WriteLine("ORIENTED=" + name);

        return 0;
    }
    private const int MeshVertexLimit = 1024;
    private const int MeshTriangleLimit = 2048;

    private const int TextureDimensionLimit = 256;

    private static void ValidateTexture(Space s)
    {
        if (s.UV is not null)
        {
            if (s.Vertices is null ||
                s.UV.Length !=
                    s.Vertices.Length / 3 * 2)
            {
                throw new InvalidDataException(
                    "Invalid UV dimensions.");
            }

            foreach (double value in s.UV)
            {
                if (!double.IsFinite(value) ||
                    value < 0 || value > 1)
                {
                    throw new InvalidDataException(
                        "UV coordinate outside 0..1.");
                }
            }
        }

        if (s.Texture is null)
        {
            if (s.TextureWidth != 0 ||
                s.TextureHeight != 0)
            {
                throw new InvalidDataException(
                    "Invalid empty texture.");
            }

            return;
        }

        if (s.Vertices is null || s.UV is null)
            throw new InvalidDataException(
                "Texture requires geometry and UV.");

        if (s.TextureWidth < 1 ||
            s.TextureHeight < 1 ||
            s.TextureWidth > TextureDimensionLimit ||
            s.TextureHeight > TextureDimensionLimit)
        {
            throw new InvalidDataException(
                "Invalid texture dimensions.");
        }

        int required =
            s.TextureWidth * s.TextureHeight * 8;

        if (s.Texture.Length != required ||
            !s.Texture.All(char.IsAsciiHexDigit) ||
            s.Texture != s.Texture.ToUpperInvariant())
        {
            throw new InvalidDataException(
                "Invalid texture RGBA data.");
        }
    }

    private static int TextureInteger(string value)
    {
        return int.Parse(
            value,
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture);
    }

    private static int TextureCommand(
        string[] args, TextWriter output)
    {
        int required = args[1] switch
        {
            "uv" => 4,
            "texture" => 6,
            "texel" => 6,
            "untexture" => 3,
            "textureinfo" => 3,
            _ => throw new ArgumentException(
                "Invalid texture command.")
        };

        if (args.Length != required)
            throw new ArgumentException(
                "Invalid texture arguments.");

        string name = args[2];

        Space current = FindSpace(name);

        if (args[1] == "textureinfo")
        {
            output.WriteLine(
                $"TEXTURE={name} WIDTH={current.TextureWidth} HEIGHT={current.TextureHeight}");

            if (current.UV is not null)
            {
                output.WriteLine(
                    $"UV={name} VALUES=" +
                    string.Join(",", current.UV.Select(
                        value => value.ToString(
                            "R",
                            System.Globalization
                                .CultureInfo.InvariantCulture))));
            }

            if (current.Texture is not null)
            {
                byte[] pixels =
                    Convert.FromHexString(
                        current.Texture);

                output.WriteLine(
                    $"RGBA_BYTES={pixels.Length}");

                output.WriteLine(
                    "TEXTURE_SHA256=" +
                    Convert.ToHexString(
                        System.Security.Cryptography.SHA256
                            .HashData(pixels))
                        .ToLowerInvariant());

                output.WriteLine(
                    "RGBA=" + current.Texture);
            }

            return 0;
        }

        if (current.Vertices is null)
            throw new InvalidOperationException(
                "Texture requires geometry.");

        Space proposed = current;

        switch (args[1])
        {
            case "uv":
            {
                if (args[3].Length > 65536)
                    throw new ArgumentException(
                        "UV input limit exceeded.");

                string[] values =
                    args[3].Split(',');

                if (values.Length !=
                    current.Vertices.Length / 3 * 2)
                {
                    throw new InvalidDataException(
                        "Invalid UV dimensions.");
                }

                proposed = current with
                {
                    UV = values.Select(
                        SpaceNumber).ToArray()
                };

                break;
            }

            case "texture":
            {
                int width =
                    TextureInteger(args[3]);

                int height =
                    TextureInteger(args[4]);

                if (width < 1 ||
                    height < 1 ||
                    width > TextureDimensionLimit ||
                    height > TextureDimensionLimit)
                {
                    throw new InvalidDataException(
                        "Invalid texture dimensions.");
                }

                if (args[5].Length !=
                    width * height * 8)
                {
                    throw new InvalidDataException(
                        "Invalid texture RGBA data.");
                }

                proposed = current with
                {
                    TextureWidth = width,
                    TextureHeight = height,
                    Texture = args[5].ToUpperInvariant()
                };

                break;
            }

            case "texel":
            {
                if (current.Texture is null)
                    throw new InvalidOperationException(
                        "No texture assigned.");

                int x = TextureInteger(args[3]);
                int y = TextureInteger(args[4]);

                if (x < 0 ||
                    y < 0 ||
                    x >= current.TextureWidth ||
                    y >= current.TextureHeight)
                {
                    throw new ArgumentException(
                        "Texel outside texture.");
                }

                string rgba =
                    args[5].ToUpperInvariant();

                if (rgba.Length != 8 ||
                    !rgba.All(char.IsAsciiHexDigit))
                {
                    throw new InvalidDataException(
                        "Invalid texel RGBA.");
                }

                int offset =
                    (y * current.TextureWidth + x) * 8;

                proposed = current with
                {
                    Texture =
                        current.Texture[..offset] +
                        rgba +
                        current.Texture[(offset + 8)..]
                };

                break;
            }

            case "untexture":
            {
                proposed = current with
                {
                    TextureWidth = 0,
                    TextureHeight = 0,
                    Texture = null,
                    LiveSource = null,
                    LiveWidth = 0,
                    LiveHeight = 0,
                    LiveCamera = null
                };

                break;
            }
        }

        ValidateTexture(proposed);

        spaces[name] = proposed;

        output.WriteLine(
            $"TEXTURE_UPDATED={name}");

        return 0;
    }
    private static void ValidateMesh(Space s)
    {
        if (s.Color is null ||
            s.Color.Length != 8 ||
            !s.Color.All(char.IsAsciiHexDigit) ||
            s.Color != s.Color.ToUpperInvariant())
        {
            throw new InvalidDataException(
                "Invalid RGBA material.");
        }

        if (s.Vertices is null &&
            s.Triangles is null)
        {
            if (s.Color != "FFFFFFFF")
                throw new InvalidDataException(
                    "Material without geometry.");

            return;
        }

        if (s.Vertices is null ||
            s.Triangles is null ||
            s.Vertices.Length < 9 ||
            s.Vertices.Length % 3 != 0 ||
            s.Vertices.Length / 3 > MeshVertexLimit ||
            s.Triangles.Length < 3 ||
            s.Triangles.Length % 3 != 0 ||
            s.Triangles.Length / 3 > MeshTriangleLimit)
        {
            throw new InvalidDataException(
                "Invalid mesh dimensions.");
        }

        foreach (double value in s.Vertices)
        {
            if (!double.IsFinite(value))
                throw new InvalidDataException(
                    "Nonfinite mesh coordinate.");
        }

        int vertices = s.Vertices.Length / 3;

        for (int i = 0;
             i < s.Triangles.Length;
             i += 3)
        {
            int a = s.Triangles[i];
            int b = s.Triangles[i + 1];
            int c = s.Triangles[i + 2];

            if (a < 0 || a >= vertices ||
                b < 0 || b >= vertices ||
                c < 0 || c >= vertices ||
                a == b || b == c || a == c)
            {
                throw new InvalidDataException(
                    "Invalid triangle indices.");
            }
        }
    }

    private static int ModifyGeometry(
        string[] args, TextWriter output)
    {
        int required = args[1] switch
        {
            "mesh" => 5,
            "material" => 4,
            "unmesh" => 3,
            _ => throw new ArgumentException(
                "Invalid geometry command.")
        };

        if (args.Length != required)
            throw new ArgumentException(
                "Invalid geometry arguments.");

        string name = args[2];
        Space current = FindSpace(name);
        Space proposed;

        switch (args[1])
        {
            case "mesh":
            {
                if (args[3].Length > 65536 ||
                    args[4].Length > 65536)
                {
                    throw new ArgumentException(
                        "Mesh input limit exceeded.");
                }

                string[] coordinates =
                    args[3].Split(',');

                string[] indices =
                    args[4].Split(',');

                if (coordinates.Length >
                        MeshVertexLimit * 3 ||
                    indices.Length >
                        MeshTriangleLimit * 3)
                {
                    throw new ArgumentException(
                        "Mesh resource limit exceeded.");
                }

                double[] vertices = coordinates
                    .Select(SpaceNumber).ToArray();

                int[] triangles = indices.Select(
                    value => int.Parse(
                        value,
                        System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture))
                    .ToArray();

                proposed = current with
                {
                    Vertices = vertices,
                    Triangles = triangles,
                    UV = null,
                    TextureWidth = 0,
                    TextureHeight = 0,
                    Texture = null,
                    LiveSource = null,
                    LiveWidth = 0,
                    LiveHeight = 0,
                    LiveCamera = null
                };

                break;
            }

            case "material":
            {
                if (current.Vertices is null)
                    throw new InvalidOperationException(
                        "Material requires geometry.");

                proposed = current with
                {
                    Color = args[3].ToUpperInvariant()
                };

                break;
            }

            default:
            {
                proposed = current with
                {
                    Vertices = null,
                    Triangles = null,
                    Color = "FFFFFFFF",
                    UV = null,
                    TextureWidth = 0,
                    TextureHeight = 0,
                    Texture = null,
                    LiveSource = null,
                    LiveWidth = 0,
                    LiveHeight = 0,
                    LiveCamera = null
                };

                break;
            }
        }

        ValidateMesh(proposed);
        ValidateTexture(proposed);

        spaces[name] = proposed;

        output.WriteLine(
            $"GEOMETRY_UPDATED={name}");

        return 0;
    }

    private static void WriteWorldGeometry(
        string name,
        Space s,
        double[] matrix,
        double alpha,
        TextWriter output)
    {
        if (s.Vertices is null ||
            s.Triangles is null)
            return;

        output.WriteLine(
            FormattableString.Invariant(
                $"MESH={name} VERTICES={s.Vertices.Length / 3} TRIANGLES={s.Triangles.Length / 3} RGBA={s.Color} ALPHA={alpha:R}"));

        for (int i = 0;
             i < s.Vertices.Length;
             i += 3)
        {
            double x = s.Vertices[i];
            double y = s.Vertices[i + 1];
            double z = s.Vertices[i + 2];

            double wx =
                matrix[0] * x +
                matrix[1] * y +
                matrix[2] * z +
                matrix[3];

            double wy =
                matrix[4] * x +
                matrix[5] * y +
                matrix[6] * z +
                matrix[7];

            double wz =
                matrix[8] * x +
                matrix[9] * y +
                matrix[10] * z +
                matrix[11];

            if (!double.IsFinite(wx) ||
                !double.IsFinite(wy) ||
                !double.IsFinite(wz))
            {
                throw new OverflowException(
                    "World vertex overflow.");
            }

            output.WriteLine(
                FormattableString.Invariant(
                    $"VERTEX={name}:{i / 3} XYZ={wx:R},{wy:R},{wz:R}"));
        }

        output.WriteLine(
            $"TRIANGLES={name} INDICES=" +
            string.Join(",", s.Triangles));
    }
    private static double RenderEdge(
        double ax, double ay,
        double bx, double by,
        double px, double py)
    {
        // Evaluate shared edges using identical
        // arithmetic and canonical endpoint order.
        bool reverse =
            ax > bx ||
            (ax == bx && ay > by);

        if (reverse)
        {
            (ax, bx) = (bx, ax);
            (ay, by) = (by, ay);
        }

        double edge =
            (bx - ax) * (py - ay) -
            (by - ay) * (px - ax);

        return reverse ? -edge : edge;
    }

    private static bool RenderInside(
        double edge,
        double ax, double ay,
        double bx, double by)
    {
        return edge > 0 ||
            (edge == 0 &&
                (by < ay ||
                    (by == ay && bx > ax)));
    }

    private static byte RenderByte(double value)
    {
        return (byte)Math.Round(
            Math.Clamp(value, 0, 1) * 255,
            MidpointRounding.AwayFromZero);
    }

    // Orthographic world-to-camera transform.
    // Camera rotation uses the existing Euler order.
    private static double[] RenderCamera(
        string[] args, int width, int height)
    {
        if (args.Length == 4)
        {
            return new double[]
            {
                1, 0, 0, 0,
                0, 1, 0, 0,
                0, 0, 1, 0
            };
        }

        double x = SpaceNumber(args[4]);
        double y = SpaceNumber(args[5]);
        double z = SpaceNumber(args[6]);

        double rx = SpaceNumber(args[7]);
        double ry = SpaceNumber(args[8]);
        double rz = SpaceNumber(args[9]);

        double zoom = SpaceNumber(args[10]);

        if (zoom < 0.000001 ||
            zoom > 1000000)
        {
            throw new ArgumentException(
                "Camera zoom outside supported range.");
        }

        if (Math.Abs(x) > 1e9 ||
            Math.Abs(y) > 1e9 ||
            Math.Abs(z) > 1e9)
        {
            throw new ArgumentException(
                "Camera position limit exceeded.");
        }

        Space camera = new(
            "root", 0, 0, 0, 1,
            rx, ry, rz);

        double[] rotation = LocalMatrix(camera);

        // Invert the rotation by transposition.
        double[] view =
        {
            rotation[0], rotation[4], rotation[8], 0,
            rotation[1], rotation[5], rotation[9], 0,
            rotation[2], rotation[6], rotation[10], 0
        };

        for (int row = 0; row < 3; row++)
        {
            int r = row * 4;

            view[r + 3] =
                -(view[r] * x +
                  view[r + 1] * y +
                  view[r + 2] * z);
        }

        // Zoom affects the image plane,
        // but does not rescale camera depth.
        for (int i = 0; i < 8; i++)
            view[i] *= zoom;

        view[3] += width / 2.0;
        view[7] += height / 2.0;

        return view;
    }
    private readonly record struct RenderVertex(
        double X,
        double Y,
        double Z,
        double U,
        double V);

    private static RenderVertex IntersectNear(
        RenderVertex a,
        RenderVertex b,
        double near)
    {
        // Canonical endpoint order preserves
        // consistent shared-edge intersections.
        if (a.Z > b.Z)
            (a, b) = (b, a);

        double t =
            (near - a.Z) / (b.Z - a.Z);

        return new RenderVertex(
            a.X + (b.X - a.X) * t,
            a.Y + (b.Y - a.Y) * t,
            near,
            a.U + (b.U - a.U) * t,
            a.V + (b.V - a.V) * t);
    }

    private static (
        double[] Vertices,
        int[] Triangles,
        double[]? UV)
        ProjectRenderMesh(
            double[] vertices,
            int[] triangles,
            double[]? uv,
            int width,
            int height,
            double focal,
            double near)
    {
        List<double> projected = new();
        List<double> mapped = new();
        List<int> indices = new();

        RenderVertex ReadVertex(int index)
        {
            return new RenderVertex(
                vertices[index * 3],
                vertices[index * 3 + 1],
                vertices[index * 3 + 2],
                uv is null ? 0 : uv[index * 2],
                uv is null ? 0 : uv[index * 2 + 1]);
        }

        for (int i = 0;
             i < triangles.Length; i += 3)
        {
            RenderVertex[] input =
            {
                ReadVertex(triangles[i]),
                ReadVertex(triangles[i + 1]),
                ReadVertex(triangles[i + 2])
            };

            List<RenderVertex> clipped = new(4);

            RenderVertex previous = input[2];

            bool previousInside =
                previous.Z >= near;

            foreach (RenderVertex current in input)
            {
                bool currentInside =
                    current.Z >= near;

                if (previousInside != currentInside)
                {
                    RenderVertex intersection =
                        IntersectNear(
                            previous, current, near);

                    if (clipped.Count == 0 ||
                        clipped[^1] != intersection)
                    {
                        clipped.Add(intersection);
                    }
                }

                if (currentInside &&
                    (clipped.Count == 0 ||
                     clipped[^1] != current))
                {
                    clipped.Add(current);
                }

                previous = current;
                previousInside = currentInside;
            }

            if (clipped.Count > 1 &&
                clipped[0] == clipped[^1])
            {
                clipped.RemoveAt(clipped.Count - 1);
            }

            if (clipped.Count < 3)
                continue;

            int first = projected.Count / 3;

            foreach (RenderVertex v in clipped)
            {
                double x =
                    width / 2.0 +
                    focal * v.X / v.Z;

                double y =
                    height / 2.0 +
                    focal * v.Y / v.Z;

                if (!double.IsFinite(x) ||
                    !double.IsFinite(y) ||
                    Math.Abs(x) > 1e9 ||
                    Math.Abs(y) > 1e9)
                {
                    throw new OverflowException(
                        "Projected coordinate limit exceeded.");
                }

                projected.Add(x);
                projected.Add(y);
                projected.Add(v.Z);

                if (uv is not null)
                {
                    mapped.Add(v.U);
                    mapped.Add(v.V);
                }
            }

            // Clipped triangles can become quads.
            // Reuse the existing triangle rasterizer.
            for (int k = 1;
                 k + 1 < clipped.Count; k++)
            {
                indices.Add(first);
                indices.Add(first + k);
                indices.Add(first + k + 1);
            }
        }

        return (
            projected.ToArray(),
            indices.ToArray(),
            uv is null ? null : mapped.ToArray());
    }
    private static double RenderIllumination(
        double[] vertices,
        int a,
        int b,
        int c,
        bool perspective,
        int width,
        int height,
        double focal,
        double zoom,
        double ambient,
        double intensity,
        double lx,
        double ly,
        double lz)
    {
        (double X, double Y, double Z)
            CameraVertex(int index)
        {
            double x = vertices[index];
            double y = vertices[index + 1];
            double z = vertices[index + 2];

            if (perspective)
            {
                return (
                    (x - width / 2.0) * z / focal,
                    (y - height / 2.0) * z / focal,
                    z);
            }

            return (x / zoom, y / zoom, z);
        }

        var va = CameraVertex(a);
        var vb = CameraVertex(b);
        var vc = CameraVertex(c);

        double ux = vb.X - va.X;
        double uy = vb.Y - va.Y;
        double uz = vb.Z - va.Z;

        double vx = vc.X - va.X;
        double vy = vc.Y - va.Y;
        double vz = vc.Z - va.Z;

        double us = Math.Max(
            Math.Abs(ux),
            Math.Max(Math.Abs(uy), Math.Abs(uz)));

        double vs = Math.Max(
            Math.Abs(vx),
            Math.Max(Math.Abs(vy), Math.Abs(vz)));

        if (us == 0 || vs == 0)
            return ambient;

        ux /= us;
        uy /= us;
        uz /= us;

        vx /= vs;
        vy /= vs;
        vz /= vs;

        // Surface normal from the cross product.
        double nx = uy * vz - uz * vy;
        double ny = uz * vx - ux * vz;
        double nz = ux * vy - uy * vx;

        double ns = Math.Max(
            Math.Abs(nx),
            Math.Max(Math.Abs(ny), Math.Abs(nz)));

        if (ns == 0)
            return ambient;

        nx /= ns;
        ny /= ns;
        nz /= ns;

        double length = Math.Sqrt(
            nx * nx +
            ny * ny +
            nz * nz);

        double dot =
            (nx * lx +
             ny * ly +
             nz * lz) / length;

        if (!double.IsFinite(dot))
            throw new OverflowException(
                "Invalid surface illumination.");

        // Two-sided illumination preserves
        // winding-independent surface rendering.
        return Math.Clamp(
            ambient +
            intensity * Math.Min(1, Math.Abs(dot)),
            0, 1);
    }
    private static void ValidateClock(Space s)
    {
        if (!double.IsFinite(s.Rate) ||
            s.Rate < 0 ||
            s.Rate > 1000000)
        {
            throw new InvalidDataException(
                "Clock rate outside supported range.");
        }

        if (!double.IsFinite(s.Offset) ||
            !double.IsFinite(s.VX) ||
            !double.IsFinite(s.VY) ||
            !double.IsFinite(s.VZ))
        {
            throw new InvalidDataException(
                "Invalid temporal parameters.");
        }
    }

    private static double LocalTime(
        Space s, double parentTime)
    {
        double time =
            parentTime * s.Rate + s.Offset;

        if (!double.IsFinite(time))
            throw new OverflowException(
                "Local time overflow.");

        return time == 0 ? 0 : time;
    }

    private static Space TemporalPose(
        Space s, double time)
    {
        double x = s.X + s.VX * time;
        double y = s.Y + s.VY * time;
        double z = s.Z + s.VZ * time;

        if (!double.IsFinite(x) ||
            !double.IsFinite(y) ||
            !double.IsFinite(z))
        {
            throw new OverflowException(
                "Temporal position overflow.");
        }

        return s with
        {
            X = x,
            Y = y,
            Z = z
        };
    }

    private static int ModifyClock(
        string[] args, TextWriter output)
    {
        int required =
            args[1] == "clock" ? 5 : 6;

        if (args.Length != required)
            throw new ArgumentException(
                "Invalid temporal arguments.");

        string name = args[2];

        Space current = FindSpace(name);

        Space proposed =
            args[1] == "clock"
                ? current with
                {
                    Rate = SpaceNumber(args[3]),
                    Offset = SpaceNumber(args[4])
                }
                : current with
                {
                    VX = SpaceNumber(args[3]),
                    VY = SpaceNumber(args[4]),
                    VZ = SpaceNumber(args[5])
                };

        ValidateClock(proposed);

        spaces[name] = proposed;

        output.WriteLine(
            $"TEMPORAL_UPDATED={name}");

        return 0;
    }

    private static int ReportSpaceTime(
        string[] args, TextWriter output)
    {
        if (args.Length is not (3 or 4))
            throw new ArgumentException(
                "Usage: space time TIME [NAME]");

        double rootTime = SpaceNumber(args[2]);

        string[] names = args.Length == 4
            ? new[] { args[3] }
            : spaces.Keys
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToArray();

        using StringWriter report = new();

        foreach (string name in names)
        {
            List<Space> chain = new();

            string current = name;

            _ = FindSpace(name);

            while (current != "root")
            {
                if (chain.Count >= spaces.Count)
                    throw new InvalidDataException(
                        "Invalid temporal hierarchy.");

                Space node = FindSpace(current);

                chain.Add(node);

                current = node.Parent;
            }

            double time = rootTime;

            for (int i = chain.Count - 1;
                 i >= 0; i--)
            {
                time = LocalTime(chain[i], time);
            }

            Space selected = FindSpace(name);

            Space pose = TemporalPose(
                selected, time);

            report.WriteLine(
                FormattableString.Invariant(
                    $"TIME={name} VALUE={time:R} RATE={selected.Rate:R} OFFSET={selected.Offset:R} XYZ={pose.X:R},{pose.Y:R},{pose.Z:R}"));
        }

        report.WriteLine(
            $"TIMED_SPACES={names.Length}");

        output.Write(report.ToString());

        return 0;
    }

    private static int RenderAtTime(
        string[] args, TextWriter output)
    {
        if (args.Length is not (5 or 12 or 13))
            throw new ArgumentException(
                "Usage: space at TIME WIDTH HEIGHT [CAMERA]");

        double time = SpaceNumber(args[2]);

        string[] renderArgs =
            new string[args.Length - 1];

        renderArgs[0] = "space";
        renderArgs[1] = "render";

        Array.Copy(
            args, 3,
            renderArgs, 2,
            args.Length - 3);

        return RenderSpaces(
            renderArgs, output, time);
    }
    private static int ViewSpace(
        string[] args, TextWriter output)
    {
        if (args.Length is not (6 or 13 or 14))
            throw new ArgumentException(
                "Usage: space view SOURCE TIME WIDTH HEIGHT [CAMERA]");

        string source = args[2];

        _ = FindSpace(source);

        double time = SpaceNumber(args[3]);

        string[] renderArgs =
            new[] { "space", "render" }
                .Concat(args.Skip(4))
                .ToArray();

        return RenderSpaces(
            renderArgs,
            output,
            time,
            source);
    }

    private static int CaptureSpace(
        string[] args, TextWriter output)
    {
        if (args.Length is not (7 or 14 or 15))
            throw new ArgumentException(
                "Usage: space capture TARGET SOURCE WIDTH HEIGHT TIME [CAMERA]");

        string target = args[2];
        string source = args[3];

        Space destination = FindSpace(target);

        _ = FindSpace(source);

        if (destination.Vertices is null ||
            destination.Triangles is null ||
            destination.UV is null)
        {
            throw new InvalidOperationException(
                "Capture target requires geometry and UV.");
        }

        int width = TextureInteger(args[4]);
        int height = TextureInteger(args[5]);

        double time = SpaceNumber(args[6]);

        string[] renderArgs =
            new[]
            {
                "space",
                "render",
                args[4],
                args[5]
            }
            .Concat(args.Skip(7))
            .ToArray();

        byte[]? captured = null;

        int result = RenderSpaces(
            renderArgs,
            TextWriter.Null,
            time,
            source,
            frame => captured = frame);

        if (result != 0 || captured is null)
            throw new InvalidOperationException(
                "Frame capture failed.");

        Space proposed = destination with
        {
            TextureWidth = width,
            TextureHeight = height,
            Texture = Convert.ToHexString(captured)
        };

        ValidateMesh(proposed);
        ValidateTexture(proposed);

        spaces[target] = proposed;

        output.WriteLine(
            $"CAPTURED={source} TARGET={target}");

        output.WriteLine(
            $"CAPTURE_WIDTH={width}");

        output.WriteLine(
            $"CAPTURE_HEIGHT={height}");

        output.WriteLine(
            $"CAPTURE_BYTES={captured.Length}");

        output.WriteLine(
            "CAPTURE_SHA256=" +
            Convert.ToHexString(
                System.Security.Cryptography.SHA256
                    .HashData(captured))
                .ToLowerInvariant());

        return 0;
    }
    // All nested render passes share one budget.
    // The cache exists only during a frame.
    private sealed class RenderSession
    {
        public int Passes;
        public long Work;
        public int Fragments;

        public readonly Dictionary<string, byte[]>
            Textures = new(StringComparer.Ordinal);

        public readonly HashSet<string>
            Active = new(StringComparer.Ordinal);
    }

    private static void ValidateLive(Space s)
    {
        if (s.LiveSource is null)
        {
            if (s.LiveWidth != 0 ||
                s.LiveHeight != 0 ||
                s.LiveCamera is not null)
            {
                throw new InvalidDataException(
                    "Invalid empty live binding.");
            }

            return;
        }

        SpaceName(s.LiveSource);

        if (s.LiveSource == "root")
            throw new InvalidDataException(
                "Live source cannot be root.");

        if (s.Vertices is null ||
            s.Triangles is null ||
            s.UV is null)
        {
            throw new InvalidDataException(
                "Live target requires geometry and UV.");
        }

        if (s.LiveWidth < 1 ||
            s.LiveHeight < 1 ||
            s.LiveWidth > 128 ||
            s.LiveHeight > 128)
        {
            throw new InvalidDataException(
                "Invalid live texture dimensions.");
        }

        if (s.LiveCamera is null)
            return;

        double[] camera = s.LiveCamera;

        if (camera.Length is not (7 or 8) ||
            camera.Any(x => !double.IsFinite(x)))
        {
            throw new InvalidDataException(
                "Invalid live camera.");
        }

        for (int i = 0; i < 3; i++)
        {
            if (Math.Abs(camera[i]) > 1e9)
                throw new InvalidDataException(
                    "Camera position limit exceeded.");
        }

        if (camera[6] < 0.000001 ||
            camera[6] > 1000000)
        {
            throw new InvalidDataException(
                "Invalid live camera scale.");
        }

        if (camera.Length == 8 &&
            (camera[7] < 0.000001 ||
             camera[7] > 1e9))
        {
            throw new InvalidDataException(
                "Invalid live camera near plane.");
        }
    }

    private static bool WithinLiveScope(
        string name,
        string scope)
    {
        string current = name;

        for (int i = 0;
             i <= spaces.Count; i++)
        {
            if (current == scope)
                return true;

            if (current == "root")
                return false;

            if (!spaces.TryGetValue(
                    current, out var node))
                return false;

            current = node.Parent;
        }

        throw new InvalidDataException(
            "Invalid live hierarchy.");
    }

    private static void ValidateLiveGraph()
    {
        string[] linked = spaces
            .Where(item =>
                item.Value.LiveSource is not null)
            .Select(item => item.Key)
            .ToArray();

        if (linked.Length > 16)
            throw new InvalidOperationException(
                "Live binding limit exceeded.");

        HashSet<string> active =
            new(StringComparer.Ordinal);

        HashSet<string> completed =
            new(StringComparer.Ordinal);

        void Visit(string name)
        {
            if (completed.Contains(name))
                return;

            if (!active.Add(name))
                throw new InvalidOperationException(
                    "Cyclic live texture dependency.");

            string source =
                FindSpace(name).LiveSource!;

            foreach (string dependency in linked)
            {
                if (WithinLiveScope(
                        dependency, source))
                {
                    Visit(dependency);
                }
            }

            active.Remove(name);

            completed.Add(name);
        }

        foreach (string name in linked)
            Visit(name);
    }

    private static int LiveTextureCommand(
        string[] args,
        TextWriter output)
    {
        bool binding = args[1] == "live";

        if (binding)
        {
            if (args.Length is not (6 or 13 or 14))
                throw new ArgumentException(
                    "Usage: space live TARGET SOURCE WIDTH HEIGHT [CAMERA]");
        }
        else if (args.Length != 3)
        {
            throw new ArgumentException(
                "Invalid live texture arguments.");
        }

        string name = args[2];

        Space current = FindSpace(name);

        if (args[1] == "liveinfo")
        {
            if (current.LiveSource is null)
            {
                output.WriteLine(
                    $"LIVE={name} SOURCE=NONE");

                return 0;
            }

            output.WriteLine(
                $"LIVE={name} SOURCE={current.LiveSource} WIDTH={current.LiveWidth} HEIGHT={current.LiveHeight}");

            if (current.LiveCamera is not null)
            {
                output.WriteLine(
                    "LIVE_CAMERA=" +
                    string.Join(",",
                        current.LiveCamera.Select(
                            value => value.ToString(
                                "R",
                                System.Globalization
                                    .CultureInfo.InvariantCulture))));
            }

            return 0;
        }

        if (args[1] == "unlive")
        {
            spaces[name] = current with
            {
                LiveSource = null,
                LiveWidth = 0,
                LiveHeight = 0,
                LiveCamera = null
            };

            output.WriteLine(
                $"LIVE_REMOVED={name}");

            return 0;
        }

        string source = args[3];

        _ = FindSpace(source);

        Space proposed = current with
        {
            LiveSource = source,

            LiveWidth =
                TextureInteger(args[4]),

            LiveHeight =
                TextureInteger(args[5]),

            LiveCamera =
                args.Length == 6
                    ? null
                    : args.Skip(6)
                        .Select(SpaceNumber)
                        .ToArray()
        };

        ValidateLive(proposed);

        spaces[name] = proposed;

        try
        {
            ValidateLiveGraph();
        }
        catch
        {
            spaces[name] = current;
            throw;
        }

        output.WriteLine(
            $"LIVE_BOUND={name} SOURCE={source}");

        return 0;
    }

    private static byte[] RenderLiveTexture(
        string name,
        Space s,
        double rootTime,
        RenderSession session)
    {
        if (session.Textures.TryGetValue(
                name, out var cached))
        {
            return cached;
        }

        if (!session.Active.Add(name))
            throw new InvalidOperationException(
                "Cyclic live texture dependency.");

        try
        {
            string source = s.LiveSource!;

            _ = FindSpace(source);

            string[] renderArgs =
            {
                "space",
                "render",
                s.LiveWidth.ToString(
                    System.Globalization
                        .CultureInfo.InvariantCulture),
                s.LiveHeight.ToString(
                    System.Globalization
                        .CultureInfo.InvariantCulture)
            };

            if (s.LiveCamera is not null)
            {
                renderArgs = renderArgs
                    .Concat(s.LiveCamera.Select(
                        value => value.ToString(
                            "R",
                            System.Globalization
                                .CultureInfo.InvariantCulture)))
                    .ToArray();
            }

            byte[]? captured = null;

            int result = RenderSpaces(
                renderArgs,
                TextWriter.Null,
                rootTime,
                source,
                frame => captured = frame,
                session);

            if (result != 0 || captured is null)
                throw new InvalidOperationException(
                    "Live frame generation failed.");

            session.Textures.Add(
                name, captured);

            return captured;
        }
        finally
        {
            session.Active.Remove(name);
        }
    }
    private static int StreamSpaces(
        string[] args,
        TextWriter output)
    {
        if (args.Length is not (7 or 14 or 15))
            throw new ArgumentException(
                "Usage: space stream WIDTH HEIGHT START STEP COUNT [CAMERA]");

        int width = TextureInteger(args[2]);
        int height = TextureInteger(args[3]);

        double start = SpaceNumber(args[4]);
        double step = SpaceNumber(args[5]);

        int count = TextureInteger(args[6]);

        if (width < 1 ||
            height < 1 ||
            width > 128 ||
            height > 128)
        {
            throw new ArgumentException(
                "Invalid render dimensions.");
        }

        if (count < 1 || count > 64)
            throw new ArgumentException(
                "Frame count outside 1..64.");

        int frameBytes = width * height * 4;

        long totalBytes =
            (long)frameBytes * count;

        if (totalBytes > 4194304)
            throw new InvalidOperationException(
                "Frame sequence byte limit exceeded.");

        double[] times = new double[count];

        for (int i = 0; i < count; i++)
        {
            double time = start + step * i;

            if (!double.IsFinite(time))
                throw new OverflowException(
                    "Frame sequence time overflow.");

            times[i] = time == 0 ? 0 : time;
        }

        string[] renderArgs =
            new[]
            {
                "space",
                "render",
                args[2],
                args[3]
            }
            .Concat(args.Skip(7))
            .ToArray();

        // Buffer the complete finite sequence.
        // Failed sequences publish no partial data.
        using StringWriter report = new();

        report.WriteLine(
            "STREAM_FORMAT=EVIX_RGBA_BASE64_V1");

        report.WriteLine(
            $"STREAM_WIDTH={width}");

        report.WriteLine(
            $"STREAM_HEIGHT={height}");

        report.WriteLine(
            $"STREAM_COUNT={count}");

        report.WriteLine(
            $"STREAM_FRAME_BYTES={frameBytes}");

        report.WriteLine(
            $"STREAM_TOTAL_BYTES={totalBytes}");

        using var sequenceHash =
            System.Security.Cryptography.IncrementalHash
                .CreateHash(
                    System.Security.Cryptography
                        .HashAlgorithmName.SHA256);

        for (int i = 0; i < count; i++)
        {
            byte[]? frame = null;

            // Reuse the qualified renderer.
            // Every frame receives a new render session.
            int result = RenderSpaces(
                renderArgs,
                TextWriter.Null,
                times[i],
                null,
                pixels => frame = pixels);

            if (result != 0 ||
                frame is null ||
                frame.Length != frameBytes)
            {
                throw new InvalidOperationException(
                    "Frame sequence generation failed.");
            }

            sequenceHash.AppendData(frame);

            string hash =
                Convert.ToHexString(
                    System.Security.Cryptography.SHA256
                        .HashData(frame))
                    .ToLowerInvariant();

            report.WriteLine(
                FormattableString.Invariant(
                    $"FRAME={i} TIME={times[i]:R} SHA256={hash} RGBA_BASE64={Convert.ToBase64String(frame)}"));
        }

        report.WriteLine(
            "STREAM_SHA256=" +
            Convert.ToHexString(
                sequenceHash.GetHashAndReset())
                .ToLowerInvariant());

        report.WriteLine(
            "STREAM_END=COMPLETE");

        output.Write(report.ToString());

        return 0;
    }
    private static int RenderSpaces(
        string[] args,
        TextWriter output,
        double? rootTime = null,
        string? scope = null,
        Action<byte[]>? receiveFrame = null,
        RenderSession? session = null)
    {
        bool lighting = args[1] == "lit";

        double ambient = 1;
        double intensity = 0;
        double lx = 0;
        double ly = 0;
        double lz = 1;

        if (lighting)
        {
            if (args.Length is not (9 or 16 or 17))
                throw new ArgumentException(
                    "Usage: space lit WIDTH HEIGHT [CAMERA] AMBIENT LX LY LZ INTENSITY");

            ambient = SpaceNumber(args[^5]);
            lx = SpaceNumber(args[^4]);
            ly = SpaceNumber(args[^3]);
            lz = SpaceNumber(args[^2]);
            intensity = SpaceNumber(args[^1]);

            if (ambient < 0 || ambient > 1 ||
                intensity < 0 || intensity > 1)
            {
                throw new ArgumentException(
                    "Light intensity outside 0..1.");
            }

            double scale = Math.Max(
                Math.Abs(lx),
                Math.Max(Math.Abs(ly), Math.Abs(lz)));

            if (scale == 0)
                throw new ArgumentException(
                    "Light direction cannot be zero.");

            lx /= scale;
            ly /= scale;
            lz /= scale;

            double length = Math.Sqrt(
                lx * lx +
                ly * ly +
                lz * lz);

            lx /= length;
            ly /= length;
            lz /= length;

            args = args[..^5];
        }

        if (args.Length is not (4 or 11 or 12))
            throw new ArgumentException(
                "Usage: space render WIDTH HEIGHT [CX CY CZ RX RY RZ ZOOM | CX CY CZ RX RY RZ FOCAL NEAR]");

        int width = TextureInteger(args[2]);
        int height = TextureInteger(args[3]);

        if (width < 1 || height < 1 ||
            width > 128 || height > 128)
        {
            throw new ArgumentException(
                "Invalid render dimensions.");
        }

        bool perspective = args.Length == 12;

        double focal = 1;
        double near = 1;
        double[] view;

        if (perspective)
        {
            focal = SpaceNumber(args[10]);
            near = SpaceNumber(args[11]);

            if (focal < 0.000001 ||
                focal > 1000000)
            {
                throw new ArgumentException(
                    "Camera focal length outside supported range.");
            }

            if (near < 0.000001 ||
                near > 1e9)
            {
                throw new ArgumentException(
                    "Camera near plane outside supported range.");
            }

            string[] cameraArgs = args[..11];

            cameraArgs[10] = "1";

            // Camera coordinates before projection.
            view = RenderCamera(cameraArgs, 0, 0);
        }
        else
        {
            view = RenderCamera(args, width, height);
        }

        session ??= new RenderSession();

        if (++session.Passes > 9)
            throw new InvalidOperationException(
                "Live render pass limit exceeded.");

        var fragments =
            new List<(
                double Z,
                int Order,
                double R,
                double G,
                double B,
                double A)>?[width * height];

        int triangleCount = 0;
        int fragmentCount = 0;
        // Work budget is shared by all render passes.

        foreach (string name in spaces.Keys
            .OrderBy(x => x, StringComparer.Ordinal))
        {
            Space s = FindSpace(name);

            if (s.Vertices is null ||
                s.Triangles is null)
                continue;

            List<Space> chain = new();

            string current = name;

            while (current != "root")
            {
                if (chain.Count >= spaces.Count)
                    throw new InvalidDataException(
                        "Invalid render hierarchy.");

                Space node = FindSpace(current);

                chain.Add(node);

                current = node.Parent;
            }

            double[] matrix =
            {
                1, 0, 0, 0,
                0, 1, 0, 0,
                0, 0, 1, 0
            };

            // Select a subtree without changing
            // inherited world transforms or clocks.
            if (scope is not null &&
                name != scope &&
                !chain.Any(node => node.Parent == scope))
            {
                continue;
            }

            double inheritedAlpha = 1;

            double time = rootTime ?? 0;

            for (int i = chain.Count - 1;
                 i >= 0; i--)
            {
                Space node = chain[i];

                if (rootTime.HasValue)
                {
                    time = LocalTime(node, time);

                    node = TemporalPose(node, time);
                }

                matrix = MultiplySpaceMatrix(
                    matrix,
                    LocalMatrix(node));

                inheritedAlpha *= node.Alpha;
            }

            matrix = MultiplySpaceMatrix(view, matrix);

            byte[] material =
                Convert.FromHexString(s.Color);

            double materialAlpha =
                inheritedAlpha * material[3] / 255.0;

            if (materialAlpha == 0)
                continue;

            int textureWidth = s.TextureWidth;
            int textureHeight = s.TextureHeight;

            byte[]? texture;

            if (s.LiveSource is not null)
            {
                texture = RenderLiveTexture(
                    name,
                    s,
                    rootTime ?? 0,
                    session);

                textureWidth = s.LiveWidth;
                textureHeight = s.LiveHeight;
            }
            else
            {
                texture = s.Texture is null
                    ? null
                    : Convert.FromHexString(s.Texture);
            }

            double[] vertices =
                new double[s.Vertices.Length];

            for (int i = 0;
                 i < vertices.Length; i += 3)
            {
                double x = s.Vertices[i];
                double y = s.Vertices[i + 1];
                double z = s.Vertices[i + 2];

                for (int axis = 0;
                     axis < 3; axis++)
                {
                    int r = axis * 4;

                    double value =
                        matrix[r] * x +
                        matrix[r + 1] * y +
                        matrix[r + 2] * z +
                        matrix[r + 3];

                    if (!double.IsFinite(value) ||
                        Math.Abs(value) > 1e9)
                    {
                        throw new OverflowException(
                            "Render coordinate limit exceeded.");
                    }

                    vertices[i + axis] = value;
                }
            }

            int[] triangles = s.Triangles;
            double[]? renderUV = s.UV;

            if (perspective)
            {
                (vertices, triangles, renderUV) =
                    ProjectRenderMesh(
                        vertices,
                        triangles,
                        renderUV,
                        width,
                        height,
                        focal,
                        near);
            }

            for (int t = 0;
                 t < triangles.Length; t += 3)
            {
                int order = triangleCount++;

                int ia = triangles[t];
                int ib = triangles[t + 1];
                int ic = triangles[t + 2];

                int a = ia * 3;
                int b = ib * 3;
                int c = ic * 3;

                double area = RenderEdge(
                    vertices[a], vertices[a + 1],
                    vertices[b], vertices[b + 1],
                    vertices[c], vertices[c + 1]);

                if (area == 0)
                    continue;

                double illumination = lighting
                    ? RenderIllumination(
                        vertices,
                        a, b, c,
                        perspective,
                        width,
                        height,
                        focal,
                        !perspective && args.Length == 11
                            ? SpaceNumber(args[10])
                            : 1,
                        ambient,
                        intensity,
                        lx, ly, lz)
                    : 1;

                // Both triangle orientations
                // are accepted.
                if (area < 0)
                {
                    (ib, ic) = (ic, ib);
                    (b, c) = (c, b);
                    area = -area;
                }

                double ax = vertices[a];
                double ay = vertices[a + 1];

                double bx = vertices[b];
                double by = vertices[b + 1];

                double cx = vertices[c];
                double cy = vertices[c + 1];

                int minX = (int)Math.Max(
                    0, Math.Ceiling(
                        Math.Min(ax, Math.Min(bx, cx)) - 0.5));

                int minY = (int)Math.Max(
                    0, Math.Ceiling(
                        Math.Min(ay, Math.Min(by, cy)) - 0.5));

                int maxX = (int)Math.Min(
                    width - 1, Math.Floor(
                        Math.Max(ax, Math.Max(bx, cx)) - 0.5));

                int maxY = (int)Math.Min(
                    height - 1, Math.Floor(
                        Math.Max(ay, Math.Max(by, cy)) - 0.5));

                if (minX > maxX || minY > maxY)
                    continue;

                session.Work +=
                    (long)(maxX - minX + 1) *
                    (maxY - minY + 1);

                if (session.Work > 4000000)
                    throw new InvalidOperationException(
                        "Render work limit exceeded.");

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        double px = x + 0.5;
                        double py = y + 0.5;

                        double ea = RenderEdge(
                            bx, by, cx, cy, px, py);

                        double eb = RenderEdge(
                            cx, cy, ax, ay, px, py);

                        double ec = RenderEdge(
                            ax, ay, bx, by, px, py);

                        if (!RenderInside(
                                ea, bx, by, cx, cy) ||
                            !RenderInside(
                                eb, cx, cy, ax, ay) ||
                            !RenderInside(
                                ec, ax, ay, bx, by))
                            continue;

                        double wa = ea / area;
                        double wb = eb / area;
                        double wc = ec / area;

                        double z;

                        if (perspective)
                        {
                            wa /= vertices[a + 2];
                            wb /= vertices[b + 2];
                            wc /= vertices[c + 2];

                            double reciprocalDepth =
                                wa + wb + wc;

                            if (reciprocalDepth <= 0 ||
                                !double.IsFinite(
                                    reciprocalDepth))
                            {
                                throw new OverflowException(
                                    "Invalid perspective depth.");
                            }

                            z = 1 / reciprocalDepth;

                            wa *= z;
                            wb *= z;
                            wc *= z;
                        }
                        else
                        {
                            z =
                                wa * vertices[a + 2] +
                                wb * vertices[b + 2] +
                                wc * vertices[c + 2];
                        }

                        double r = material[0] / 255.0;
                        double g = material[1] / 255.0;
                        double blue = material[2] / 255.0;
                        double alpha = materialAlpha;

                        if (texture is not null &&
                            renderUV is not null)
                        {
                            double u =
                                wa * renderUV[ia * 2] +
                                wb * renderUV[ib * 2] +
                                wc * renderUV[ic * 2];

                            double v =
                                wa * renderUV[ia * 2 + 1] +
                                wb * renderUV[ib * 2 + 1] +
                                wc * renderUV[ic * 2 + 1];

                            int tx = Math.Min(
                                textureWidth - 1,
                                (int)(Math.Clamp(u, 0, 1) *
                                    textureWidth));

                            int ty = Math.Min(
                                textureHeight - 1,
                                (int)(Math.Clamp(v, 0, 1) *
                                    textureHeight));

                            int offset =
                                (ty * textureWidth + tx) * 4;

                            r *= texture[offset] / 255.0;
                            g *= texture[offset + 1] / 255.0;
                            blue *= texture[offset + 2] / 255.0;
                            alpha *= texture[offset + 3] / 255.0;
                        }

                        r *= illumination;
                        g *= illumination;
                        blue *= illumination;

                        if (alpha == 0)
                            continue;

                        fragmentCount++;

                        if (++session.Fragments > 262144)
                            throw new InvalidOperationException(
                                "Render fragment limit exceeded.");

                        int index = y * width + x;

                        fragments[index] ??= new();

                        fragments[index]!.Add(
                            (z, order, r, g, blue, alpha));
                    }
                }
            }
        }

        byte[] rgba = new byte[width * height * 4];

        int visiblePixels = 0;

        for (int i = 0;
             i < fragments.Length; i++)
        {
            var pixel = fragments[i];

            if (pixel is null)
                continue;

            // Larger Z is farther from the viewer.
            // Equal depths use deterministic triangle order.
            pixel.Sort((a, b) =>
            {
                int depth = b.Z.CompareTo(a.Z);

                return depth != 0
                    ? depth
                    : a.Order.CompareTo(b.Order);
            });

            double r = 0;
            double g = 0;
            double blue = 0;
            double alpha = 0;

            foreach (var f in pixel)
            {
                double remaining = 1 - f.A;

                r = f.R * f.A + r * remaining;
                g = f.G * f.A + g * remaining;
                blue = f.B * f.A + blue * remaining;

                alpha = f.A + alpha * remaining;
            }

            if (alpha > 0)
            {
                byte finalAlpha = RenderByte(alpha);

                if (finalAlpha == 0)
                    continue;

                rgba[i * 4] = RenderByte(r / alpha);
                rgba[i * 4 + 1] = RenderByte(g / alpha);
                rgba[i * 4 + 2] = RenderByte(blue / alpha);
                rgba[i * 4 + 3] = finalAlpha;

                visiblePixels++;
            }
        }

        if (receiveFrame is not null)
        {
            receiveFrame(rgba);

            return 0;
        }

        output.WriteLine(
            $"FRAME_WIDTH={width}");

        output.WriteLine(
            $"FRAME_HEIGHT={height}");

        output.WriteLine(
            $"FRAME_BYTES={rgba.Length}");

        output.WriteLine(
            $"RENDER_TRIANGLES={triangleCount}");

        output.WriteLine(
            $"RENDER_FRAGMENTS={fragmentCount}");

        output.WriteLine(
            $"VISIBLE_PIXELS={visiblePixels}");

        output.WriteLine(
            "FRAME_SHA256=" +
            Convert.ToHexString(
                System.Security.Cryptography.SHA256
                    .HashData(rgba))
                .ToLowerInvariant());

        for (int y = 0; y < height; y++)
        {
            output.WriteLine(
                $"ROW={y} RGBA=" +
                Convert.ToHexString(
                    rgba.AsSpan(
                        y * width * 4,
                        width * 4)));
        }

        return 0;
    }
    private static int ComposeSpaces(
        string[] args, TextWriter output)
    {
        if (args.Length is < 2 or > 3)
            throw new ArgumentException(
                "Usage: space compose [NAME]");

        IEnumerable<string> selected =
            args.Length == 3
                ? new[] { args[2] }
                : spaces.Keys.OrderBy(
                    x => x, StringComparer.Ordinal);

        // A report is published only after
        // all selected compositions succeed.
        using StringWriter report = new();

        int count = 0;

        foreach (string name in selected)
        {
            Space selectedSpace = FindSpace(name);

            if (args[1] == "geometry" &&
                selectedSpace.Vertices is null)
                continue;

            List<Space> chain = new();

            string current = name;

            while (current != "root")
            {
                if (chain.Count >= spaces.Count)
                    throw new InvalidDataException(
                        "Invalid composition hierarchy.");

                Space node = FindSpace(current);

                chain.Add(node);

                current = node.Parent;
            }

            double[] matrix =
            {
                1, 0, 0, 0,
                0, 1, 0, 0,
                0, 0, 1, 0
            };

            double alpha = 1;

            for (int i = chain.Count - 1;
                 i >= 0; i--)
            {
                Space node = chain[i];

                matrix = MultiplySpaceMatrix(
                    matrix, LocalMatrix(node));

                alpha *= node.Alpha;
            }

            double x = matrix[3];
            double y = matrix[7];
            double z = matrix[11];

            report.WriteLine(
                FormattableString.Invariant(
                    $"WORLD={name} DEPTH={chain.Count} XYZ={x:R},{y:R},{z:R} ALPHA={alpha:R}"));

            if (args[1] == "geometry")
            {
                WriteWorldGeometry(
                    name, selectedSpace,
                    matrix, alpha, report);
            }

            if (args[1] == "matrix")
            {
                report.WriteLine(
                    $"MATRIX={name} VALUES=" +
                    string.Join(",", matrix.Select(
                        value => value.ToString(
                            "R",
                            System.Globalization
                                .CultureInfo.InvariantCulture))));
            }

            count++;
        }

        report.WriteLine(
            $"COMPOSED_SPACES={count}");

        output.Write(report.ToString());

        return 0;
    }
    private static int Interspace(
        string[] args, TextWriter output)
    {
        switch (args.Length > 1 ? args[1] : "help")
        {
            case "uv":
            case "texture":
            case "texel":
            case "untexture":
            case "textureinfo":
                return TextureCommand(args, output);

            case "mesh":
            case "material":
            case "unmesh":
                return ModifyGeometry(args, output);

            case "clock":
            case "motion":
                return ModifyClock(args, output);

            case "time":
                return ReportSpaceTime(args, output);

            case "live":
            case "unlive":
            case "liveinfo":
                return LiveTextureCommand(
                    args, output);

            case "view":
                return ViewSpace(args, output);

            case "capture":
                return CaptureSpace(args, output);

            case "stream":
                return StreamSpaces(args, output);

            case "at":
                return RenderAtTime(args, output);

            case "lit":
            case "render":
                return RenderSpaces(args, output);

            case "geometry":
                return ComposeSpaces(args, output);

            case "orient":
                return OrientSpace(args, output);

            case "matrix":
            case "compose":
                return ComposeSpaces(args, output);

            case "create" when args.Length == 4:
            {
                string name = SpaceName(args[2]);
                string parent = SpaceName(args[3]);

                RequireParent(parent);

                if (name == "root" ||
                    spaces.ContainsKey(name))
                    throw new InvalidOperationException(
                        "Space already exists or is reserved.");

                if (spaces.Count >= SpaceLimit)
                    throw new InvalidOperationException(
                        "Space resource limit reached.");

                spaces.Add(name,
                    new Space(parent, 0, 0, 0, 1));

                output.WriteLine("CREATED=" + name);
                return 0;
            }

            case "nest" when args.Length == 4:
            {
                string name = args[2];
                string parent = args[3];

                Space space = FindSpace(name);
                RequireParent(parent);

                if (InsideSpace(parent, name))
                    throw new InvalidOperationException(
                        "Cyclic nesting rejected.");

                spaces[name] = space with
                {
                    Parent = parent
                };

                output.WriteLine("NESTED=" + name);
                return 0;
            }

            case "transform" when args.Length == 7:
            {
                string name = args[2];
                Space space = FindSpace(name);

                double x = SpaceNumber(args[3]);
                double y = SpaceNumber(args[4]);
                double z = SpaceNumber(args[5]);
                double alpha = SpaceNumber(args[6]);

                if (alpha < 0 || alpha > 1)
                    throw new ArgumentException(
                        "Alpha must be within 0..1.");

                spaces[name] = space with
                {
                    X = x,
                    Y = y,
                    Z = z,
                    Alpha = alpha
                };

                output.WriteLine("TRANSFORMED=" + name);
                return 0;
            }

            case "clear" when args.Length == 3:
            case "remove" when args.Length == 3:
            {
                string target = args[2];
                bool remove = args[1] == "remove";

                if (remove && target == "root")
                    throw new InvalidOperationException(
                        "Logical root cannot be removed.");

                RequireParent(target);

                string[] selected = spaces.Keys
                    .Where(name =>
                        InsideSpace(name, target) &&
                        (remove || name != target))
                    .ToArray();

                foreach (string name in selected)
                    spaces.Remove(name);

                output.WriteLine(
                    $"REMOVED_SPACES={selected.Length}");

                return 0;
            }

            case "save" when args.Length == 3:
            {
                string name = SpaceName(args[2]);

                if (name == "factory")
                    throw new InvalidOperationException(
                        "Factory recovery state is immutable.");

                if (!spaceProfiles.ContainsKey(name) &&
                    spaceProfiles.Count >= ProfileLimit)
                    throw new InvalidOperationException(
                        "Profile resource limit reached.");

                spaceProfiles[name] = CopySpaces(spaces);

                output.WriteLine("PROFILE_SAVED=" + name);
                return 0;
            }

            case "apply" when args.Length == 3:
            {
                string name = SpaceName(args[2]);

                if (name == "factory")
                {
                    spaces = new(StringComparer.Ordinal);
                }
                else
                {
                    if (!spaceProfiles.TryGetValue(
                            name, out var saved))
                        throw new ArgumentException(
                            "Unknown profile.");

                    spaces = CopySpaces(saved);
                }

                output.WriteLine("PROFILE_APPLIED=" + name);
                return 0;
            }

            case "profiles" when args.Length == 2:
            {
                output.WriteLine("PROFILE=factory");

                foreach (string name in spaceProfiles.Keys
                    .OrderBy(x => x, StringComparer.Ordinal))
                    output.WriteLine("PROFILE=" + name);

                return 0;
            }

            case "list" when args.Length == 2:
            {
                foreach (var item in spaces
                    .OrderBy(x => x.Key, StringComparer.Ordinal))
                {
                    Space s = item.Value;

                    output.WriteLine(
                        FormattableString.Invariant(
                            $"SPACE={item.Key} PARENT={s.Parent} XYZ={s.X:R},{s.Y:R},{s.Z:R} ALPHA={s.Alpha:R}"));
                }

                output.WriteLine(
                    $"SPACE_COUNT={spaces.Count}");

                return 0;
            }

            case "help" when args.Length <= 2:
                output.WriteLine(
                    "space create NAME PARENT\n" +
                    "space nest NAME PARENT\n" +
                    "space transform NAME X Y Z ALPHA\n" +
                    "space clear NAME | root\n" +
                    "space remove NAME\n" +
                    "space save PROFILE\n" +
                    "space apply PROFILE\n" +
                    "space list | profiles\n" +
                    "space compose [NAME]\n" +
                    "space matrix [NAME]\n" +
                    "space mesh NAME XYZ_LIST INDEX_LIST\n" +
                    "space material NAME RRGGBBAA\n" +
                    "space unmesh NAME\n" +
                    "space geometry [NAME]\n" +
                    "space uv NAME UV_LIST\n" +
                    "space texture NAME WIDTH HEIGHT RGBA_HEX\n" +
                    "space texel NAME X Y RRGGBBAA\n" +
                    "space untexture NAME\n" +
                    "space textureinfo NAME\n" +
                    "space render WIDTH HEIGHT\n" +
                    "space clock NAME RATE OFFSET\n" +
                    "space motion NAME VX VY VZ\n" +
                    "space time TIME [NAME]\n" +
                    "space at TIME WIDTH HEIGHT [CAMERA]\n" +
                    "space stream WIDTH HEIGHT START STEP COUNT [CAMERA]\n" +
                    "space view SOURCE TIME WIDTH HEIGHT [CAMERA]\n" +
                    "space live TARGET SOURCE WIDTH HEIGHT [CAMERA]\n" +
                    "space unlive TARGET\n" +
                    "space liveinfo TARGET\n" +
                    "space capture TARGET SOURCE WIDTH HEIGHT TIME [CAMERA]\n" +
                    "space render WIDTH HEIGHT CX CY CZ RX RY RZ ZOOM\n" +
                    "space render WIDTH HEIGHT CX CY CZ RX RY RZ FOCAL NEAR\n" +
                    "space lit WIDTH HEIGHT AMBIENT LX LY LZ INTENSITY\n" +
                    "space lit WIDTH HEIGHT CX CY CZ RX RY RZ ZOOM AMBIENT LX LY LZ INTENSITY\n" +
                    "space lit WIDTH HEIGHT CX CY CZ RX RY RZ FOCAL NEAR AMBIENT LX LY LZ INTENSITY\n" +
                    "space orient NAME RX RY RZ SX SY SZ\n" +
                    "STATE_SCOPE=EVIX_HOME");
                return 0;

            default:
                throw new ArgumentException(
                    "Invalid space command.");
        }
    }
    // Local, explicitly invoked trusted batches only.
    private static int RunBatch(string[] args, TextWriter output) =>
        RunBatch(args, output, out _);

    private static int RunBatch(string[] args, TextWriter output, out string reason,
        string? authorizedManifestHash = null)
    {
        reason = "INFRASTRUCTURE";
        if (args.Length != 2)
            throw new ArgumentException("Usage: batch FILE");

        string manifestText;
        if (authorizedManifestHash == null)
            manifestText = File.ReadAllText(args[1]);
        else
        {
            using var manifest = File.OpenRead(args[1]);
            if (manifest.Length > 1048576)
                throw new FormatException("EVS_BATCH_MANIFEST_LIMIT");
            byte[] bytes = new byte[checked((int)manifest.Length)];
            manifest.ReadExactly(bytes);
            if (manifest.ReadByte() != -1 ||
                !ScriptDigestMatches(bytes, authorizedManifestHash))
                throw new FormatException("EVS_BATCH_MANIFEST_HASH_MISMATCH");
            manifestText = new UTF8Encoding(false, true).GetString(bytes);
            if (manifestText.StartsWith('\uFEFF'))
                manifestText = manifestText[1..];
        }
        using var document = System.Text.Json.JsonDocument.Parse(manifestText);
        var batch = document.RootElement;
        string directory = Path.GetFullPath(
            batch.GetProperty("Directory").GetString()!);
        string protectedFile = Path.GetFullPath(
            batch.GetProperty("ProtectedFile").GetString()!);
        string expected = batch.GetProperty("ExpectedHash").GetString()!;
        var steps = batch.GetProperty("Steps").EnumerateArray()
            .Select(step => (
                Command: step.GetProperty("Command").GetString()!,
                Args: step.GetProperty("Args").EnumerateArray()
                    .Select(x => x.GetString()!).ToArray(),
                Seconds: step.GetProperty("Seconds").GetInt32()))
            .ToArray();

        if (steps.Length == 0 || expected.Length != 64 ||
            !expected.All(Uri.IsHexDigit) ||
            steps.Any(x => string.IsNullOrWhiteSpace(x.Command) ||
                x.Args.Any(a => a is null) ||
                x.Seconds <= 0 || x.Seconds > 3600))
            throw new ArgumentException("INVALID_BATCH");

        string Hash()
        {
            using var stream = File.OpenRead(protectedFile);
            return Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(stream));
        }

        string logs = Path.Combine(directory,
            "batch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(logs);
        output.WriteLine("BATCH_LOGS=" + logs);
        int result = 0;
        int executed = 0;
        foreach (var step in steps)
        {
            if (!string.Equals(Hash(), expected,
                StringComparison.OrdinalIgnoreCase))
            {
                reason = "INTEGRITY";
                result = 125;
                break;
            }

            var start = new ProcessStartInfo(step.Command)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in step.Args)
                start.ArgumentList.Add(argument);

            string log = Path.Combine(logs, $"step-{executed:D3}");
            using var stdout = File.Create(log + ".stdout");
            using var stderr = File.Create(log + ".stderr");
            using var process = Process.Start(start)
                ?? throw new InvalidOperationException("START_FAILED");
            executed++;
            process.StandardInput.Close();
            var read = process.StandardOutput.BaseStream.CopyToAsync(stdout);
            var error = process.StandardError.BaseStream.CopyToAsync(stderr);
            bool finished = process.WaitForExit(checked(step.Seconds * 1000));
            if (!finished)
            {
                if (!process.HasExited)
                    process.Kill(true);
                if (!process.WaitForExit(5000))
                    throw new TimeoutException("PROCESS_STOP_FAILED");
            }

            if (!Task.WaitAll(new[] { read, error }, 5000))
                throw new TimeoutException("LOG_DRAIN_FAILED");

            bool intact = string.Equals(Hash(), expected,
                StringComparison.OrdinalIgnoreCase);
            reason = !intact ? "INTEGRITY" : !finished ? "TIMEOUT" : "PROCESS";
            result = !intact ? 125 : finished ? process.ExitCode : 124;
            if (result != 0)
                break;
        }

        output.WriteLine($"BATCH_STEPS={steps.Length}");
        output.WriteLine($"BATCH_EXECUTED={executed}");
        output.WriteLine($"BATCH_EXIT={result}");
        output.WriteLine($"BATCH_REASON={reason}");
        output.WriteLine($"BATCH_RESULT={(result == 0 ? "PASS" : "FAIL")}");
        return result;
    }

    private sealed record Criterion(
        string Name, double Weight, double Scale,
        Func<ReadOnlySpan<double>, double> Measure);

    private sealed class Evaluator
    {
        private readonly Criterion[] criteria;
        private readonly double totalWeight;
        private readonly Func<ReadOnlySpan<double>, bool>? admissible;

        public Evaluator(Criterion[] criteria,
            Func<ReadOnlySpan<double>, bool>? admissible = null)
        {
            if (criteria.Length == 0 || criteria.Any(c =>
                !double.IsFinite(c.Weight) || !double.IsFinite(c.Scale) ||
                c.Weight <= 0 || c.Scale <= 0))
                throw new ArgumentException("Invalid criteria.");
            this.criteria = criteria.ToArray();
            this.admissible = admissible;
            totalWeight = this.criteria.Sum(c => c.Weight);
            if (!double.IsFinite(totalWeight))
                throw new ArgumentException("Invalid total weight.");
        }

        public double Score(ReadOnlySpan<double> state)
        {
            if (admissible is not null && !admissible(state))
                return double.PositiveInfinity;
            double score = 0;
            foreach (var c in criteria)
            {
                double raw = c.Measure(state);
                if (!double.IsFinite(raw) || raw < 0)
                    return double.PositiveInfinity;
                score += (raw / c.Scale) * (c.Weight / totalWeight);
            }
            return score;
        }
    }

    private sealed record Result(
        double[] State, double InitialScore, double Score,
        int Iterations, int Accepted, int Rejected,
        int StrategyChanges, string StopReason, bool Monotonic);

    private sealed class Optimizer
    {
        public Result Run(double[] initial, Evaluator evaluator,
            double initialStep, double resolution, int maxIterations)
        {
            double[] best = (double[])initial.Clone();
            double initialScore = evaluator.Score(best);
            if (!double.IsFinite(initialScore))
                throw new ArgumentException("Initial reference is invalid.", nameof(initial));
            double bestScore = initialScore;
            double step = initialStep;
            double[] candidate = (double[])best.Clone();
            int accepted = 0, rejected = 0, changes = 0, iterations = 0;
            bool monotonic = true;
            string stop = "ITERATION_LIMIT";
            for (int i = 1; i <= maxIterations; i++)
            {
                iterations = i;
                int winnerDimension = -1;
                double winnerValue = 0;
                double winnerScore = bestScore;
                for (int dimension = 0; dimension < best.Length; dimension++)
                {
                    for (int direction = -1; direction <= 1; direction += 2)
                    {
                        candidate[dimension] = best[dimension] + direction * step;
                        double score = evaluator.Score(candidate);
                        if (double.IsFinite(score) && score < winnerScore)
                        {
                            winnerDimension = dimension;
                            winnerValue = candidate[dimension];
                            winnerScore = score;
                        }
                        candidate[dimension] = best[dimension];
                    }
                }
                int count = best.Length * 2;
                if (winnerDimension >= 0)
                {
                    monotonic &= winnerScore < bestScore;
                    best[winnerDimension] = winnerValue;
                    candidate[winnerDimension] = winnerValue;
                    bestScore = winnerScore;
                    accepted++;
                    rejected += count - 1;
                }
                else
                {
                    rejected += count;
                    changes++;
                    step /= 2;
                    if (step < resolution)
                    {
                        stop = "RESOLUTION_LIMIT";
                        break;
                    }
                }
            }
            return new Result(best, initialScore, bestScore, iterations,
                accepted, rejected, changes, stop, monotonic);
        }
    }

    private static int RunMessageSequence(string sequencePath, string executable, TextWriter output)
    {
        sequencePath = Path.GetFullPath(sequencePath);
        executable = Path.GetFullPath(executable);
        string parent = Path.GetDirectoryName(sequencePath)!;
        using var guard = new FileStream(sequencePath + ".lock", FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        byte[] plan = File.ReadAllBytes(sequencePath);
        string Digest(byte[] bytes) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        string HashFile(string path) => Digest(File.ReadAllBytes(path));
        bool Present(string path) => File.Exists(path) || Directory.Exists(path) ||
            new FileInfo(path).LinkTarget is not null;
        string[] names = System.Text.Json.JsonSerializer.Deserialize<string[]>(plan)
            ?? throw new ArgumentException("SEQUENCE_REQUIRED");
        if (names.Length == 0 || names.Length > 1024 ||
            names.Any(n => string.IsNullOrEmpty(n) ||
                !n.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-' || ch == '_')) ||
            names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new ArgumentException("SEQUENCE_INVALID");
        string[] dirs = names.Select(n => Path.Combine(parent, n)).ToArray();
        string Receipt(string dir) => Path.Combine(dir, "completed.sha256");
        string Active(string dir) => Path.Combine(dir, "execution.active");
        string Request(string dir) => Path.Combine(dir, "request.json");
        string Response(string dir) => Path.Combine(dir, "engineering-response.json");
        string Manifest(string dir) => Path.Combine(dir, "adapter.sha256");
        string Evidence(string dir) => string.Join("\n", Digest(plan), Path.GetFileName(dir),
            HashFile(Request(dir)), HashFile(Response(dir)), HashFile(Manifest(dir))) + "\n";
        string ActiveEvidence(string dir) => string.Join("\n", Digest(plan),
            Path.GetFileName(dir), HashFile(Request(dir)), HashFile(Manifest(dir))) + "\n";
        void CheckActive(string dir)
        {
            if (!Present(Active(dir))) return;
            if (!File.Exists(Active(dir)) ||
                (File.GetAttributes(Active(dir)) & FileAttributes.ReparsePoint) != 0 ||
                File.ReadAllText(Active(dir)) != ActiveEvidence(dir))
                throw new InvalidOperationException("EXECUTION_RECORD_INVALID");
        }
        void CheckPlan()
        {
            if (!File.ReadAllBytes(sequencePath).SequenceEqual(plan))
                throw new InvalidOperationException("SEQUENCE_CHANGED");
        }
        void CheckReceipt(string dir, string? prepared = null)
        {
            string evidencePath = prepared ?? Receipt(dir);
            foreach (string file in new[] { evidencePath, Request(dir), Response(dir), Manifest(dir) })
                if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("COMPLETION_FILE_INVALID");
            if (File.ReadAllText(evidencePath) != Evidence(dir))
                throw new InvalidOperationException("COMPLETION_INTEGRITY_FAILURE");
            if (CompareBatches(new[] { "qualify", "message-check", dir, executable, Manifest(dir) }, TextWriter.Null) != 0)
                throw new InvalidOperationException("COMPLETION_RESPONSE_INVALID");
        }
        int completed = 0;
        string? pending = null;
        string? pendingDir = null;
        bool gap = false;
        foreach (string dir in dirs)
        {
            if (!Directory.Exists(dir) || (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("SEQUENCE_WORKSPACE_INVALID");
            bool receipt = Present(Receipt(dir)), response = Present(Response(dir));
            var prepared = Directory.GetFileSystemEntries(dir, "completed.sha256.tmp-*");
            if (prepared.Length != 0)
            {
                if (prepared.Length != 1 || receipt || !response || gap || pending != null)
                    throw new InvalidOperationException("PREPARED_EVIDENCE_CONFLICT");
                string suffix = Path.GetFileName(prepared[0])["completed.sha256.tmp-".Length..];
                if (!Guid.TryParseExact(suffix, "N", out _))
                    throw new InvalidOperationException("PREPARED_EVIDENCE_NAME");
                CheckReceipt(dir, prepared[0]);
                CheckActive(dir);
                pending = prepared[0];
                pendingDir = dir;
                gap = true;
                continue;
            }
            if (Present(Active(dir)) && !receipt)
                throw new InvalidOperationException("EXECUTION_STATE_UNCERTAIN");
            if (receipt != response)
                throw new InvalidOperationException("INCOMPLETE_EVIDENCE");
            if (!receipt) { gap = true; continue; }
            if (gap) throw new InvalidOperationException("NONCONTIGUOUS_COMPLETION");
            CheckReceipt(dir);
            CheckActive(dir);
            completed++;
        }
        CheckPlan();
        for (int j = 0; j < completed; j++)
        {
            CheckReceipt(dirs[j]);
            CheckActive(dirs[j]);
            if (Present(Active(dirs[j]))) File.Delete(Active(dirs[j]));
        }
        if (pending != null)
        {
            CheckPlan();
            for (int j = 0; j < completed; j++) CheckReceipt(dirs[j]);
            CheckReceipt(pendingDir!, pending);
            CheckActive(pendingDir!);
            File.Move(pending, Receipt(pendingDir!), false);
            CheckReceipt(pendingDir!);
            CheckActive(pendingDir!);
            if (Present(Active(pendingDir!))) File.Delete(Active(pendingDir!));
            completed++;
            output.WriteLine("SEQUENCE_RECOVERED=" + Path.GetFileName(pendingDir!));
        }
        output.WriteLine("SEQUENCE_SKIPPED=" + completed);
        for (int i = completed; i < dirs.Length; i++)
        {
            CheckPlan();
            for (int j = 0; j < i; j++) CheckReceipt(dirs[j]);
            string dir = dirs[i];
            if (Present(Receipt(dir)) || Present(Response(dir)))
                throw new InvalidOperationException("SEQUENCE_UNEXPECTED_EVIDENCE");
            if (Present(Active(dir)))
                throw new InvalidOperationException("EXECUTION_STATE_UNCERTAIN");
            int preflight = CompareBatches(new[] { "qualify", "message-preflight", dir, executable, Manifest(dir) }, output);
            if (preflight != 0) return preflight;
            string requestHash = HashFile(Request(dir));
            string manifestHash = HashFile(Manifest(dir));
            using (var intent = new FileStream(Active(dir), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                intent.Write(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", Digest(plan),
                    names[i], requestHash, manifestHash) + "\n"));
                intent.Flush(true);
            }
            int code = CompareBatches(new[] { "qualify", "message", dir, executable, Manifest(dir) }, output);
            if (code != 0) return code;
            CheckPlan();
            if (requestHash != HashFile(Request(dir)) || manifestHash != HashFile(Manifest(dir)))
                throw new InvalidOperationException("SEQUENCE_INPUT_CHANGED");
            for (int j = 0; j < i; j++) CheckReceipt(dirs[j]);
            string temp = Receipt(dir) + ".tmp-" + Guid.NewGuid().ToString("N");
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
                {
                    stream.Write(System.Text.Encoding.UTF8.GetBytes(Evidence(dir)));
                    stream.Flush(true);
                }
                File.Move(temp, Receipt(dir), false);
            }
            CheckReceipt(dir);
            CheckActive(dir);
            File.Delete(Active(dir));
            output.WriteLine("SEQUENCE_COMPLETED=" + names[i]);
        }
        CheckPlan();
        foreach (string dir in dirs) CheckReceipt(dir);
        output.WriteLine("SEQUENCE_RESULT=PASS");
        return 0;
    }

    private static int CompareBatches(string[] args, TextWriter output)
    {
        if (args.Length == 4 && args[1] == "sequence")
            return RunMessageSequence(args[2], args[3], output);

        if (args.Length == 5 && (args[1] == "message" || args[1] == "message-check" || args[1] == "message-preflight"))
        {
            string directory = Path.GetFullPath(args[2]);
            string executable = Path.GetFullPath(args[3]);
            string manifestPath = Path.GetFullPath(args[4]);
            string[] artifacts = {
                "Program.cs", "Dispatch.csproj", "EVI.NLE.Compact.dll", "memory.nle.br",
                "bin/Release/net8.0/Dispatch.dll",
                "bin/Release/net8.0/Dispatch.deps.json",
                "bin/Release/net8.0/Dispatch.runtimeconfig.json"
            };
            byte[] manifestBytes = File.ReadAllBytes(manifestPath);
            var hashes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string line in System.Text.Encoding.UTF8.GetString(manifestBytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                string entry = line.TrimEnd('\r');
                if (entry.Length < 67 || entry.Substring(64, 2) != "  " ||
                    !entry[..64].All(Uri.IsHexDigit) ||
                    !artifacts.Contains(entry[66..], StringComparer.Ordinal) ||
                    !hashes.TryAdd(entry[66..], entry[..64]))
                    throw new ArgumentException("ADAPTER_MANIFEST_INVALID");
            }
            if (hashes.Count != artifacts.Length)
                throw new ArgumentException("ADAPTER_MANIFEST_INCOMPLETE");
            bool Intact()
            {
                if (!File.ReadAllBytes(manifestPath).SequenceEqual(manifestBytes))
                    return false;
                foreach (string artifact in artifacts)
                {
                    string file = Path.Combine(directory, artifact);
                    if (!File.Exists(file) || (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        return false;
                    using var data = File.OpenRead(file);
                    if (!string.Equals(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)),
                        hashes[artifact], StringComparison.OrdinalIgnoreCase))
                        return false;
                }
                return true;
            }
            if (!Intact())
                throw new ArgumentException("ADAPTER_INTEGRITY_PRECHECK");
            string expectedHash = hashes["memory.nle.br"];
            string request = Path.Combine(directory, "request.json");
            string response = Path.Combine(directory, "engineering-response.json");
            using var input = File.OpenRead(request);
            if (input.Length > 1024 * 1024)
                throw new ArgumentException("REQUEST_SIZE_LIMIT");
            using var document = System.Text.Json.JsonDocument.Parse(input);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                throw new ArgumentException("REQUEST_OBJECT_REQUIRED");
            var fields = root.EnumerateObject().ToArray();
            string[] required = { "Id", "Conversation", "Speaker", "Language", "Text" };
            if (fields.Length != required.Length ||
                fields.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length ||
                required.Any(name => !root.TryGetProperty(name, out var value) ||
                    value.ValueKind != System.Text.Json.JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(value.GetString())))
                throw new ArgumentException("REQUEST_CONTRACT_MISMATCH");
            string id = root.GetProperty("Id").GetString()!;
            if (args[1] == "message-check")
                return CompareBatches(new[] { "qualify", "response", id, response }, output);
            string adapter = Path.Combine(directory, "bin", "Release", "net8.0", "Dispatch.dll");
            if (!File.Exists(adapter) || !File.Exists(executable))
                throw new ArgumentException("ADAPTER_EXECUTABLE_REQUIRED");
            if (args[1] == "message-preflight")
                return 0;
            string manifest = Path.Combine(directory, "dispatch-" + Guid.NewGuid().ToString("N") + ".json");
            var batch = new
            {
                Directory = directory,
                ProtectedFile = Path.Combine(directory, "memory.nle.br"),
                ExpectedHash = expectedHash,
                Steps = new[] { new { Command = executable, Args = new[] { adapter }, Seconds = 300 } }
            };
            using (var stream = new FileStream(manifest, FileMode.CreateNew, FileAccess.Write))
                System.Text.Json.JsonSerializer.Serialize(stream, batch);
            output.WriteLine("DISPATCH_MANIFEST=" + manifest);
            int messageResult;
            try
            {
                messageResult = CompareBatches(new[] { "qualify", "dispatch", manifest, id, response }, output);
            }
            finally
            {
                if (!Intact())
                    throw new InvalidOperationException("ADAPTER_INTEGRITY_POSTCHECK");
            }
            output.WriteLine("ADAPTER_INTEGRITY=PASS");
            output.WriteLine("MESSAGE_RESULT=" + (messageResult == 0 ? "CORRELATED" : "NOT_QUALIFIED"));
            return messageResult;
        }

        if (args.Length == 5 && args[1] == "dispatch")
        {
            string manifest = Path.GetFullPath(args[2]);
            string response = Path.GetFullPath(args[4]);
            using var batchDocument = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(manifest));
            string directory = Path.GetFullPath(batchDocument.RootElement.GetProperty("Directory").GetString()!);
            if (!string.Equals(Path.GetDirectoryName(response),
                Path.TrimEndingDirectorySeparator(directory), StringComparison.Ordinal))
                throw new ArgumentException("RESPONSE_WORKSPACE_MISMATCH");
            if (File.Exists(response) || Directory.Exists(response) ||
                new FileInfo(response).LinkTarget is not null)
                throw new ArgumentException("RESPONSE_ALREADY_EXISTS");
            int code = RunBatch(new[] { "batch", manifest }, output, out string reason);
            if (code != 0 || reason != "PROCESS")
            {
                output.WriteLine("DISPATCH_RESPONSE=NOT_QUALIFIED");
                return code == 0 ? 1 : code;
            }
            if (!File.Exists(response) ||
                (File.GetAttributes(response) & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("FRESH_RESPONSE_REQUIRED");
            int validation = CompareBatches(new[] { "qualify", "response", args[3], response }, output);
            output.WriteLine("DISPATCH_RESPONSE=" + (validation == 0 ? "CORRELATED" : "NOT_QUALIFIED"));
            return validation;
        }

        if (args.Length == 4 && args[1] == "response")
        {
            using var stream = File.OpenRead(args[3]);
            if (stream.Length > 16 * 1024 * 1024)
                throw new ArgumentException("RESPONSE_SIZE_LIMIT");
            using var document = System.Text.Json.JsonDocument.Parse(stream);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                throw new ArgumentException("RESPONSE_OBJECT_REQUIRED");
            var fields = root.EnumerateObject().ToArray();
            if (fields.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length)
                throw new ArgumentException("RESPONSE_DUPLICATE_FIELD");
            foreach (string name in new[] { "MessageId", "Status", "Action" })
                if (!root.TryGetProperty(name, out var value) ||
                    value.ValueKind != System.Text.Json.JsonValueKind.String ||
                    string.IsNullOrWhiteSpace(value.GetString()))
                    throw new ArgumentException("RESPONSE_STRING_REQUIRED: " + name);
            foreach (string name in new[] { "Utterances", "Unresolved", "Content", "EvidenceIds" })
                if (!root.TryGetProperty(name, out var value) ||
                    value.ValueKind != System.Text.Json.JsonValueKind.Array)
                    throw new ArgumentException("RESPONSE_ARRAY_REQUIRED: " + name);
            if (!string.Equals(root.GetProperty("MessageId").GetString(), args[2], StringComparison.Ordinal))
                throw new ArgumentException("RESPONSE_MESSAGE_MISMATCH");
            output.WriteLine("RESPONSE_SCHEMA=PASS");
            output.WriteLine("RESPONSE_CORRELATION=PASS");
            output.WriteLine("RESPONSE_STATUS_JSON=" + root.GetProperty("Status").GetRawText().Replace("\r", "").Replace("\n", ""));
            output.WriteLine("RESPONSE_ACTION_JSON=" + root.GetProperty("Action").GetRawText().Replace("\r", "").Replace("\n", ""));
            output.WriteLine("RESPONSE_UNRESOLVED=" + root.GetProperty("Unresolved").GetArrayLength());
            output.WriteLine("SEMANTIC_QUALIFICATION=NOT_PERFORMED");
            return 0;
        }

        if (args.Length == 2 && args[1] == "selftest")
        {
            var selfEvaluator = new Evaluator(new Criterion[]
            {
                new("A", 3, 2, x => x[0]),
                new("B", 1, 4, x => x[1])
            }, x => x.Length == 2 && x[0] >= 0 && x[1] >= 0);
            void Check(bool condition, string name)
            {
                output.WriteLine(name + "=" + (condition ? "PASS" : "FAIL"));
                if (!condition)
                    throw new InvalidOperationException(name);
            }
            Check(selfEvaluator.Score(new double[] { 2, 4 }) == 1,
                "WEIGHTED_NORMALIZATION");
            Check(selfEvaluator.Score(new double[] { 0, 4 }) == 0.25 &&
                selfEvaluator.Score(new double[] { 2, 0 }) == 0.75,
                "WEIGHTED_PRIORITY");
            Check(double.IsPositiveInfinity(selfEvaluator.Score(new double[] { -1, 0 })),
                "ADMISSIBILITY");
            var selfResult = new Optimizer().Run(new double[] { 2, 4 },
                selfEvaluator, 1, 0.75, 16);
            Check(selfResult.Score == 0 && selfResult.State.SequenceEqual(new double[] { 0, 0 }) &&
                selfResult.Monotonic && selfResult.Accepted == 6,
                "MULTICRITERION_SEARCH");
            var invalid = new Evaluator(new Criterion[]
            {
                new("Invalid", 1, 1, x => double.NaN)
            });
            Check(double.IsPositiveInfinity(invalid.Score(new double[] { 0 })),
                "NONFINITE_REJECTION");
            output.WriteLine("IO989_SELFTEST=PASS");
            return 0;
        }

        if (args.Length != 3)
            throw new ArgumentException("Usage: qualify BASELINE CANDIDATE");

        string baseline = Path.GetFullPath(args[1]);
        string candidate = Path.GetFullPath(args[2]);
        if (baseline == candidate)
            throw new ArgumentException("DISTINCT_BATCHES_REQUIRED");

        (string Directory, string File, string Hash, string ManifestHash) ReadGuard(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            using var doc = System.Text.Json.JsonDocument.Parse(bytes);
            var root = doc.RootElement;
            return (Path.TrimEndingDirectorySeparator(Path.GetFullPath(root.GetProperty("Directory").GetString()!)),
                Path.GetFullPath(root.GetProperty("ProtectedFile").GetString()!),
                root.GetProperty("ExpectedHash").GetString()!,
                Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)));
        }

        bool Within(string path, string directory) =>
            path == directory || path.StartsWith(
                Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar,
                StringComparison.Ordinal);

        var referenceGuard = ReadGuard(baseline);
        var trialGuard = ReadGuard(candidate);
        if (Within(referenceGuard.Directory, trialGuard.Directory) ||
            Within(trialGuard.Directory, referenceGuard.Directory) ||
            !Within(referenceGuard.File, referenceGuard.Directory) ||
            !Within(trialGuard.File, trialGuard.Directory) ||
            referenceGuard.File == trialGuard.File)
        {
            output.WriteLine("DECISION=WORKSPACE_CONFLICT");
            return 1;
        }

        bool Matches(string path, string expected)
        {
            try
            {
                using var stream = File.OpenRead(path);
                return string.Equals(Convert.ToHexString(
                    System.Security.Cryptography.SHA256.HashData(stream)),
                    expected, StringComparison.OrdinalIgnoreCase);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        bool GuardsIntact() =>
            Matches(referenceGuard.File, referenceGuard.Hash) &&
            Matches(trialGuard.File, trialGuard.Hash) &&
            Matches(baseline, referenceGuard.ManifestHash) &&
            Matches(candidate, trialGuard.ManifestHash);

        if (!GuardsIntact())
        {
            output.WriteLine("DECISION=INTEGRITY_STOP");
            return 125;
        }

        (int Code, string Reason) Measure(string name, string file)
        {
            output.WriteLine("QUALIFICATION=" + name);
            int code;
            string reason;
            try
            {
                code = RunBatch(new[] { "batch", file }, output, out reason);
            }
            catch (Exception ex)
            {
                output.WriteLine("BATCH_ERROR=" + ex.GetType().Name);
                code = 1;
                reason = "INFRASTRUCTURE";
            }
            output.WriteLine($"{name}_EXIT={code}");
            output.WriteLine($"{name}_REASON={reason}");
            return (code, reason);
        }

        int Stop((int Code, string Reason) measurement)
        {
            if (!GuardsIntact() || measurement.Reason == "INTEGRITY")
            {
                output.WriteLine("DECISION=INTEGRITY_STOP");
                return 125;
            }
            if (measurement.Reason != "PROCESS")
            {
                output.WriteLine("DECISION=INFRASTRUCTURE_STOP");
                return measurement.Reason == "TIMEOUT" ? 124 : 1;
            }
            return 0;
        }

        var referenceMeasurement = Measure("BASELINE", baseline);
        int stopCode = Stop(referenceMeasurement);
        if (stopCode != 0)
            return stopCode;

        var trialMeasurement = Measure("CANDIDATE", candidate);
        stopCode = Stop(trialMeasurement);
        if (stopCode != 0)
            return stopCode;

        int reference = referenceMeasurement.Code;
        int trial = trialMeasurement.Code;

        int initialLoss = reference == 0 ? 0 : 1;
        int candidateLoss = trial == 0 ? 0 : 1;
        var evaluator = new Evaluator(
            new Criterion[] { new("DispatchFailure", 1, 1,
                state => state[0] == 0 ? initialLoss : candidateLoss) },
            state => state.Length == 1 && (state[0] == 0 || state[0] == 1));
        var result = new Optimizer().Run(new double[] { 0 },
            evaluator, 1, 0.75, 8);
        bool improved = result.State[0] == 1;
        output.WriteLine($"SELECTED_INDEX={result.State[0]}");
        output.WriteLine($"ACCEPTED={result.Accepted}");
        output.WriteLine($"REJECTED={result.Rejected}");
        output.WriteLine($"ITERATIONS={result.Iterations}");
        output.WriteLine($"STRATEGY_CHANGES={result.StrategyChanges}");
        output.WriteLine($"MONOTONIC={result.Monotonic}");
        output.WriteLine($"STOP_REASON={result.StopReason}");
        output.WriteLine($"INITIAL_LOSS={initialLoss}");
        output.WriteLine($"CANDIDATE_LOSS={candidateLoss}");
        output.WriteLine($"FINAL_LOSS={result.Score}");
        output.WriteLine("DECISION=" + (improved ? "IMPROVEMENT" :
            candidateLoss > initialLoss ? "REJECT" :
            initialLoss == 0 ? "KEEP_BASELINE" : "UNQUALIFIED"));
        output.WriteLine("AUTOMATIC_PROMOTION=NO");
        return improved || (initialLoss == 0 && candidateLoss == 0) ? 0 : 1;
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
                        "tstype tskey tsbytes epkg runtime space script ecp evix-clipboard-set batch qualify");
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

                case "space":
                    return PersistentInterspace(args, output);

                case "script":
                    return Script(args, output);

                case "batch":
                    return RunBatch(args, output);

                case "qualify":
                    return CompareBatches(args, output);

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
