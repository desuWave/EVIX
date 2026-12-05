using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace EVIX;

internal sealed class Terminal : IDisposable
{
    private const int O_RDWR = 2;
    private const int O_NOCTTY = 0x100;
    private const int O_CLOEXEC = 0x80000;

    private const uint TIOCGWINSZ = 0x5413;
    private const uint TIOCSWINSZ = 0x5414;

    private const short POLLIN = 0x001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowSize
    {
        public ushort Rows;
        public ushort Columns;
        public ushort XPixel;
        public ushort YPixel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollDescriptor
    {
        public int Fd;
        public short Events;
        public short Returned;
    }

    [DllImport("libc.so", SetLastError = true)]
    private static extern int posix_openpt(int flags);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int grantpt(int fd);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int unlockpt(int fd);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int ptsname_r(
        int fd, byte[] buffer, nuint length);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int open(
        string path, int flags);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int isatty(int fd);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int ioctl(
        int fd, nuint request, ref WindowSize size);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int poll(
        ref PollDescriptor descriptor,
        nuint count, int timeout);

    private readonly SafeFileHandle master;
    private readonly SafeFileHandle slave;

    public FileStream Master { get; }
    public FileStream Slave { get; }
    public string SlavePath { get; }

    private static IOException Error(string operation)
    {
        return new IOException(
            $"{operation}: errno={Marshal.GetLastPInvokeError()}");
    }

    private static int Check(int result, string operation)
    {
        if (result < 0)
            throw Error(operation);

        return result;
    }

    private static SafeFileHandle Own(int fd)
    {
        return new SafeFileHandle(
            new IntPtr(fd), ownsHandle: true);
    }

    private static int Descriptor(SafeFileHandle handle)
    {
        return handle.DangerousGetHandle().ToInt32();
    }

    public Terminal()
    {
        master = Own(Check(
            posix_openpt(
                O_RDWR | O_NOCTTY | O_CLOEXEC),
            "posix_openpt"));

        SafeFileHandle? localSlave = null;
        FileStream? localMasterStream = null;
        FileStream? localSlaveStream = null;

        try
        {
            int fd = Descriptor(master);

            Check(grantpt(fd), "grantpt");
            Check(unlockpt(fd), "unlockpt");

            byte[] name = new byte[256];

            int result = ptsname_r(
                fd, name, (nuint)name.Length);

            if (result != 0)
                throw new IOException(
                    $"ptsname_r: result={result}");

            int end = Array.IndexOf(name, (byte)0);

            if (end <= 0)
                throw new IOException(
                    "Invalid PTY slave path.");

            SlavePath = Encoding.UTF8.GetString(
                name, 0, end);

            localSlave = Own(Check(
                open(
                    SlavePath,
                    O_RDWR | O_NOCTTY | O_CLOEXEC),
                "open PTY slave"));

            localMasterStream = new FileStream(
                master, FileAccess.ReadWrite, 1, false);

            localSlaveStream = new FileStream(
                localSlave, FileAccess.ReadWrite, 1, false);

            slave = localSlave;
            Master = localMasterStream;
            Slave = localSlaveStream;
        }
        catch
        {
            localSlaveStream?.Dispose();
            localMasterStream?.Dispose();
            localSlave?.Dispose();
            master.Dispose();
            throw;
        }
    }

    public bool IsTerminal =>
        isatty(Descriptor(slave)) == 1;

    public void Resize(ushort rows, ushort columns)
    {
        if (rows == 0 || columns == 0)
            throw new ArgumentOutOfRangeException(
                "Terminal dimensions must be positive.");

        WindowSize size = new()
        {
            Rows = rows,
            Columns = columns
        };

        Check(
            ioctl(
                Descriptor(master),
                TIOCSWINSZ,
                ref size),
            "TIOCSWINSZ");
    }

    public (ushort Rows, ushort Columns) Size()
    {
        WindowSize size = new();

        Check(
            ioctl(
                Descriptor(slave),
                TIOCGWINSZ,
                ref size),
            "TIOCGWINSZ");

        return (size.Rows, size.Columns);
    }

    private static void Send(
        Stream stream, string text)
    {
        stream.Write(Encoding.UTF8.GetBytes(text));
        stream.Flush();
    }

    private static void Receive(
        SafeFileHandle handle,
        Stream stream,
        string expected)
    {
        byte[] buffer = new byte[256];

        StringBuilder text = new();

        long deadline =
            Environment.TickCount64 + 3000;

        while (Environment.TickCount64 < deadline)
        {
            PollDescriptor descriptor = new()
            {
                Fd = Descriptor(handle),
                Events = POLLIN
            };

            int ready = poll(
                ref descriptor, 1, 200);

            if (ready < 0 &&
                Marshal.GetLastPInvokeError() == 4)
            {
                continue;
            }

            Check(ready, "poll");

            if (ready == 0)
                continue;

            if ((descriptor.Returned & POLLIN) == 0)
                throw new IOException(
                    "Unexpected PTY event.");

            int count = stream.Read(
                buffer, 0, buffer.Length);

            if (count == 0)
                break;

            text.Append(
                Encoding.UTF8.GetString(
                    buffer, 0, count));

            if (text.ToString().Contains(
                expected, StringComparison.Ordinal))
            {
                return;
            }

            if (text.Length > 4096)
                break;
        }

        throw new IOException(
            "PTY transfer verification failed.");
    }

    public static int Probe(TextWriter output)
    {
        using Terminal terminal = new();

        output.WriteLine(
            $"PTY_SLAVE={terminal.SlavePath}");

        if (!terminal.IsTerminal)
            throw new IOException(
                "Slave is not a terminal.");

        output.WriteLine("PTY_ISATTY=PASS");

        terminal.Resize(24, 80);

        if (terminal.Size() != (24, 80))
            throw new IOException(
                "Initial terminal dimensions differ.");

        output.WriteLine("PTY_SIZE=24x80");

        terminal.Resize(40, 120);

        if (terminal.Size() != (40, 120))
            throw new IOException(
                "Terminal resize failed.");

        output.WriteLine("PTY_RESIZE=40x120");

        Send(
            terminal.Master,
            "EVIX_MASTER_TO_SLAVE\n");

        Receive(
            terminal.slave,
            terminal.Slave,
            "EVIX_MASTER_TO_SLAVE");

        output.WriteLine("PTY_MASTER_TO_SLAVE=PASS");

        Send(
            terminal.Slave,
            "EVIX_SLAVE_TO_MASTER\n");

        Receive(
            terminal.master,
            terminal.Master,
            "EVIX_SLAVE_TO_MASTER");

        output.WriteLine("PTY_SLAVE_TO_MASTER=PASS");

        return 0;
    }

    public int Attach(
        string[] command,
        string input,
        TextWriter output)
    {
        if (command.Length == 0)
            throw new ArgumentException(
                "Missing terminal executable.");

        string launcher = Path.Combine(
            AppContext.BaseDirectory,
            "evix-pty");

        if (!File.Exists(launcher))
            throw new FileNotFoundException(
                "Native PTY launcher missing.",
                launcher);

        System.Diagnostics.ProcessStartInfo start = new()
        {
            FileName = launcher,
            UseShellExecute = false
        };

        start.ArgumentList.Add(SlavePath);

        foreach (string argument in command)
            start.ArgumentList.Add(argument);

        using System.Diagnostics.Process process =
            System.Diagnostics.Process.Start(start)
            ?? throw new InvalidOperationException(
                "Cannot start PTY process.");

        try
        {
            if (input.Length > 0)
                Send(Master, input);

            byte[] buffer = new byte[4096];

            Decoder decoder = Encoding.UTF8.GetDecoder();

            char[] characters = new char[4096];

            long deadline =
                Environment.TickCount64 + 15000;

            while (true)
            {
                if (Environment.TickCount64 >= deadline)
                    throw new TimeoutException(
                        "PTY process deadline exceeded.");

                PollDescriptor descriptor = new()
                {
                    Fd = Descriptor(master),
                    Events = POLLIN
                };

                int ready = poll(
                    ref descriptor, 1, 100);

                if (ready < 0 &&
                    Marshal.GetLastPInvokeError() == 4)
                {
                    continue;
                }

                Check(ready, "poll");

                if (ready > 0 &&
                    (descriptor.Returned & POLLIN) != 0)
                {
                    int count = Master.Read(
                        buffer, 0, buffer.Length);

                    if (count == 0)
                        break;

                    int decoded = decoder.GetChars(
                        buffer, 0, count,
                        characters, 0, false);

                    output.Write(
                        characters, 0, decoded);

                    output.Flush();

                    continue;
                }

                if (process.HasExited)
                    break;
            }

            process.WaitForExit();

            int remaining = decoder.GetChars(
                Array.Empty<byte>(), 0, 0,
                characters, 0, true);

            if (remaining > 0)
                output.Write(
                    characters, 0, remaining);

            output.Flush();

            return process.ExitCode;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit();
            }
        }
    }

    public static int Run(
        string[] args, TextWriter output)
    {
        if (args.Length < 3)
            throw new ArgumentException(
                "Usage: ptyrun INPUT EXECUTABLE [ARGS]");

        using Terminal terminal = new();

        terminal.Resize(24, 80);

        return terminal.Attach(
            args.Skip(2).ToArray(),
            args[1].Length == 0
                ? ""
                : args[1] + "\n",
            output);
    }

    [DllImport("libc.so", SetLastError = true)]
    private static extern int tcgetattr(
        int fd, [Out] byte[] attributes);

    [DllImport("libc.so", SetLastError = true)]
    private static extern int tcsetattr(
        int fd, int action, byte[] attributes);

    [DllImport("libc.so")]
    private static extern void cfmakeraw(
        [In, Out] byte[] attributes);

    [DllImport("libc.so", SetLastError = true)]
    private static extern nint read(
        int fd, [Out] byte[] buffer, nuint count);

    private static bool ReadReady(int fd, int timeout)
    {
        PollDescriptor descriptor = new()
        {
            Fd = fd,
            Events = POLLIN
        };

        int result = poll(
            ref descriptor, 1, timeout);

        if (result < 0 &&
            Marshal.GetLastPInvokeError() == 4)
        {
            return false;
        }

        Check(result, "poll");

        return result > 0 &&
            (descriptor.Returned & POLLIN) != 0;
    }

    private static int ReadBytes(
        int fd, byte[] buffer)
    {
        while (true)
        {
            nint count = read(
                fd, buffer, (nuint)buffer.Length);

            if (count >= 0)
                return (int)count;

            if (Marshal.GetLastPInvokeError() == 4)
                continue;

            throw Error("terminal read");
        }
    }

    private void SynchronizeSize()
    {
        WindowSize size = new();

        if (ioctl(0, TIOCGWINSZ, ref size) < 0 ||
            size.Rows == 0 ||
            size.Columns == 0)
        {
            return;
        }

        if (Size() != (size.Rows, size.Columns))
            Resize(size.Rows, size.Columns);
    }

    public static int Interactive(string[] args)
    {
        if (isatty(0) != 1 || isatty(1) != 1)
        {
            throw new InvalidOperationException(
                "Interactive terminal requires a TTY.");
        }

        string[] command = args.Length > 1
            ? args.Skip(1).ToArray()
            : new[] { "/system/bin/sh", "-i" };

        using Terminal terminal = new();

        terminal.Resize(24, 80);
        terminal.SynchronizeSize();

        return terminal.InteractiveSession(command);
    }

    private int InteractiveSession(string[] command)
    {
        byte[] saved = new byte[256];

        Check(
            tcgetattr(0, saved),
            "tcgetattr");

        byte[] raw = (byte[])saved.Clone();

        cfmakeraw(raw);

        string launcher = Path.Combine(
            AppContext.BaseDirectory,
            "evix-pty");

        System.Diagnostics.ProcessStartInfo start = new()
        {
            FileName = launcher,
            UseShellExecute = false
        };

        start.ArgumentList.Add(SlavePath);

        foreach (string argument in command)
            start.ArgumentList.Add(argument);

        Check(
            tcsetattr(0, 0, raw),
            "tcsetattr raw");

        try
        {
            using System.Diagnostics.Process process =
                System.Diagnostics.Process.Start(start)
                ?? throw new InvalidOperationException(
                    "Cannot start interactive process.");

            try
            {
                int masterFd = Descriptor(master);

                byte[] buffer = new byte[4096];

                Stream screen =
                    Console.OpenStandardOutput();

                bool inputOpen = true;

                long nextResize = 0;

                while (true)
                {
                    bool received = false;

                    if (ReadReady(masterFd, 20))
                    {
                        int count = ReadBytes(
                            masterFd, buffer);

                        if (count > 0)
                        {
                            screen.Write(
                                buffer, 0, count);

                            screen.Flush();
                            received = true;
                        }
                    }

                    if (process.HasExited)
                    {
                        if (received)
                            continue;

                        break;
                    }

                    if (inputOpen && ReadReady(0, 0))
                    {
                        int count = ReadBytes(0, buffer);

                        if (count == 0)
                        {
                            inputOpen = false;
                            Master.WriteByte(4);
                            Master.Flush();
                        }
                        else
                        {
                            Master.Write(
                                buffer, 0, count);

                            Master.Flush();
                        }
                    }

                    long now = Environment.TickCount64;

                    if (now >= nextResize)
                    {
                        SynchronizeSize();
                        nextResize = now + 250;
                    }
                }

                process.WaitForExit();

                return process.ExitCode;
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit();
                }
            }
        }
        finally
        {
            int restored;

            do
            {
                restored = tcsetattr(0, 0, saved);
            }
            while (restored < 0 &&
                   Marshal.GetLastPInvokeError() == 4);

            if (restored < 0)
            {
                Console.Error.WriteLine(
                    "EVIX: cannot restore terminal; run stty sane");
            }
        }
    }

    private const int SessionLimit = 8;
    private const int OutputLimit = 65536;

    private static readonly Dictionary<int, Session>
        sessions = new();

    private static int nextSession = 1;

    private sealed class Session : IDisposable
    {
        public readonly int Id;
        public readonly Terminal Pty;

        public readonly System.Diagnostics.Process Child;

        private readonly TerminalScreen screen =
            new(24, 80);

        private readonly object inputGate = new();

        private readonly Thread reader;

        public IDisposable? ComponentLease
        {
            get;
            set;
        }
        private readonly object gate = new();

        private readonly byte[] queue =
            new byte[OutputLimit];

        private int head;
        private int count;
        private long dropped;

        private volatile bool stopping;
        private string? readerError;

        public Session(int id, string[] command)
        {
            Id = id;
            Pty = new Terminal();

            System.Diagnostics.Process? child = null;

            try
            {
                Pty.Resize(24, 80);

                System.Diagnostics.ProcessStartInfo start = new()
                {
                    FileName = Path.Combine(
                        AppContext.BaseDirectory,
                        "evix-pty"),
                    UseShellExecute = false
                };

                start.ArgumentList.Add(Pty.SlavePath);

                foreach (string argument in command)
                    start.ArgumentList.Add(argument);

                child = System.Diagnostics.Process.Start(start)
                    ?? throw new InvalidOperationException(
                        "Cannot create terminal process.");

                Child = child;

                reader = new Thread(ReceiveOutput)
                {
                    IsBackground = true,
                    Name = $"EVIX-PTY-{id}"
                };

                screen.Response = SendResponse;

                reader.Start();
            }
            catch
            {
                if (child is not null)
                {
                    try
                    {
                        if (!child.HasExited)
                            child.Kill();

                        child.WaitForExit();
                    }
                    finally
                    {
                        child.Dispose();
                        Pty.Dispose();
                    }
                }
                else
                {
                    Pty.Dispose();
                }

                throw;
            }
        }

        private void ReceiveOutput()
        {
            byte[] buffer = new byte[4096];

            int fd = Descriptor(Pty.master);

            try
            {
                while (!stopping)
                {
                    PollDescriptor descriptor = new()
                    {
                        Fd = fd,
                        Events = POLLIN
                    };

                    int ready = poll(
                        ref descriptor, 1, 50);

                    if (ready < 0 &&
                        Marshal.GetLastPInvokeError() == 4)
                    {
                        continue;
                    }

                    Check(ready, "session poll");

                    if (ready > 0 &&
                        (descriptor.Returned & POLLIN) != 0)
                    {
                        int received = ReadBytes(
                            fd, buffer);

                        if (received == 0)
                            break;

                        lock (gate)
                        {
                            screen.Feed(
                                buffer.AsSpan(0, received));

                            for (int i = 0;
                                 i < received; i++)
                            {
                                if (count == queue.Length)
                                {
                                    head =
                                        (head + 1) %
                                        queue.Length;

                                    count--;
                                    dropped++;
                                }

                                queue[
                                    (head + count) %
                                    queue.Length] = buffer[i];

                                count++;
                            }
                        }

                        continue;
                    }

                    if (Child.HasExited)
                        break;

                    if (ready > 0)
                        throw new IOException(
                            "Unexpected session PTY event.");
                }
            }
            catch (Exception ex)
            {
                lock (gate)
                    readerError = ex.Message;
            }
        }

        public void ResizeScreen(
            ushort rows, ushort columns)
        {
            TerminalScreen.ValidateSize(
                rows, columns);

            lock (gate)
            {
                Pty.Resize(rows, columns);
                screen.Resize(rows, columns);
            }
        }

        public void ScreenSnapshot(TextWriter output)
        {
            lock (gate)
            {
                output.WriteLine(
                    $"SCREEN={Id} " +
                    $"ROWS={screen.Rows} " +
                    $"COLUMNS={screen.Columns} " +
                    $"CURSOR={screen.Row + 1}," +
                    $"{screen.Column + 1} " +
                    $"VISIBLE={screen.CursorVisible} " +
                    $"APP_CURSOR={screen.ApplicationCursor} " +
                    $"APP_KEYPAD={screen.ApplicationKeypad} " +
                    $"ALTERNATE={screen.AlternateScreen} " +
                    $"AUTOWRAP={screen.AutoWrap}");

                for (int row = 0;
                     row < screen.Rows; row++)
                {
                    output.WriteLine(
                        $"ROW={row + 1}|" +
                        screen.Line(row).TrimEnd());
                }

                if (readerError is not null)
                    throw new IOException(readerError);
            }
        }

        public void ScreenCell(
            int row, int column, TextWriter output)
        {
            lock (gate)
            {
                if (row < 1 || row > screen.Rows ||
                    column < 1 || column > screen.Columns)
                {
                    throw new ArgumentOutOfRangeException(
                        "Cell is outside the screen.");
                }

                TerminalScreen.Cell cell =
                    screen.At(row - 1, column - 1);

                output.WriteLine(
                    $"CELL={Id}:{row},{column} " +
                    $"U+{cell.Symbol.Value:X4} " +
                    $"FG={cell.Foreground} " +
                    $"BG={cell.Background} " +
                    $"ATTR={cell.Attributes}");

                if (cell.Width != 1 ||
                    cell.Combining is not null)
                {
                    string combining =
                        Convert.ToBase64String(
                            Encoding.UTF8.GetBytes(
                                cell.Combining ?? ""));

                    output.WriteLine(
                        $"GLYPH={Id}:{row},{column} " +
                        $"WIDTH={cell.Width} " +
                        $"COMBINING={combining}");
                }
            }
        }

        private void SendResponse(string response)
        {
            if (Child.HasExited || stopping)
                return;

            SendBytes(
                Encoding.UTF8.GetBytes(response));
        }

        private void SendBytes(byte[] data)
        {
            lock (inputGate)
            {
                Pty.Master.Write(data);
                Pty.Master.Flush();
            }
        }

        public void SendRaw(byte[] data)
        {
            if (Child.HasExited || stopping)
                throw new InvalidOperationException(
                    "Terminal process has exited.");

            if (data.Length > 1024)
                throw new ArgumentException(
                    "Input exceeds 1024 bytes.");

            if (data.Length != 0)
                SendBytes(data);
        }

        public void SendText(string value)
        {
            SendRaw(Encoding.UTF8.GetBytes(value));
        }

        public void SendKey(string name)
        {
            string encoded;

            lock (gate)
                encoded = screen.EncodeKey(name);

            SendRaw(Encoding.UTF8.GetBytes(encoded));
        }

        public void SendLine(string value)
        {
            if (Child.HasExited)
                throw new InvalidOperationException(
                    "Terminal process has exited.");

            byte[] data = Encoding.UTF8.GetBytes(
                value + "\n");

            if (data.Length > 1024)
                throw new ArgumentException(
                    "Input exceeds 1024 bytes.");

            SendBytes(data);
            // SendBytes flushes the input stream.
        }

        public void ReadOutput(TextWriter output)
        {
            byte[] result;
            long lost;
            string? error;

            lock (gate)
            {
                result = new byte[count];

                for (int i = 0; i < count; i++)
                {
                    result[i] = queue[
                        (head + i) % queue.Length];
                }

                head = 0;
                count = 0;

                lost = dropped;
                dropped = 0;
                error = readerError;
            }

            output.WriteLine(
                $"SESSION={Id} BYTES={result.Length} " +
                $"DROPPED={lost}");

            output.WriteLine(
                $"DATA={Convert.ToBase64String(result)}");

            if (error is not null)
                throw new IOException(error);
        }

        public void Describe(TextWriter output)
        {
            var size = Pty.Size();

            string state = Child.HasExited
                ? $"EXITED CODE={Child.ExitCode}"
                : "RUNNING";

            output.WriteLine(
                $"SESSION={Id} PID={Child.Id} {state} " +
                $"SIZE={size.Rows}x{size.Columns}");
        }

        public int Wait(int milliseconds)
        {
            long deadline =
                Environment.TickCount64 + milliseconds;

            if (!Child.WaitForExit(milliseconds))
                return 124;

            int remaining = (int)Math.Max(
                0, deadline - Environment.TickCount64);

            if (!reader.Join(remaining))
                return 124;

            lock (gate)
            {
                if (readerError is not null)
                    throw new IOException(readerError);
            }

            return Child.ExitCode;
        }

        public void Dispose()
        {
            using IDisposable? lease = ComponentLease;

            ComponentLease = null;

            DisposeCore();
        }

        private void DisposeCore()
        {
            stopping = true;

            try
            {
                if (!Child.HasExited)
                {
                    try
                    {
                        Child.Kill();
                    }
                    catch (InvalidOperationException)
                        when (Child.HasExited)
                    {
                    }
                }

                Child.WaitForExit();
            }
            finally
            {
                reader.Join();
                Child.Dispose();
                Pty.Dispose();
            }
        }
    }

    public static bool IsSessionCommand(string name)
    {
        return name is "tsnew" or "tslist" or
            "tssend" or "tsread" or "tsresize" or
            "tswait" or "tsclose" or
            "tsscreen" or "tscell" or
            "tstype" or "tskey" or "tsbytes";
    }

    private static Session FindSession(string[] args)
    {
        if (args.Length < 2 ||
            !int.TryParse(args[1], out int id) ||
            !sessions.TryGetValue(id, out Session? session))
        {
            throw new ArgumentException(
                "Expected a valid EVIX Session ID.");
        }

        return session;
    }

    public static int SessionCommand(
        string[] args, TextWriter output)
    {
        switch (args[0])
        {
            case "tsnew":
            {
                if (sessions.Count >= SessionLimit)
                    throw new InvalidOperationException(
                        "Terminal session limit reached.");

                if (nextSession == int.MaxValue)
                    throw new InvalidOperationException(
                        "Session ID space exhausted.");

                string[] command = args.Length > 1
                    ? args.Skip(1).ToArray()
                    : new[] { "/system/bin/sh", "-i" };

                int id = nextSession++;

                Session session = new(id, command);

                sessions.Add(id, session);

                session.Describe(output);

                return 0;
            }

            case "tslist":
                foreach (Session session in sessions.Values)
                    session.Describe(output);

                return 0;

            case "tssend":
                if (args.Length != 3)
                    throw new ArgumentException(
                        "Usage: tssend ID TEXT");

                FindSession(args).SendLine(args[2]);

                return 0;

            case "tsread":
                FindSession(args).ReadOutput(output);

                return 0;

            case "tstype":
                if (args.Length != 3)
                    throw new ArgumentException(
                        "Usage: tstype ID TEXT");

                FindSession(args).SendText(args[2]);

                return 0;

            case "tskey":
                if (args.Length != 3)
                    throw new ArgumentException(
                        "Usage: tskey ID KEY");

                FindSession(args).SendKey(args[2]);

                return 0;

            case "tsbytes":
                if (args.Length != 3)
                    throw new ArgumentException(
                        "Usage: tsbytes ID BASE64");

                if (args[2].Length > 1368)
                    throw new ArgumentException(
                        "Encoded input is too large.");

                FindSession(args).SendRaw(
                    Convert.FromBase64String(args[2]));

                return 0;

            case "tsscreen":
                if (args.Length != 2)
                    throw new ArgumentException(
                        "Usage: tsscreen ID");

                FindSession(args).ScreenSnapshot(output);
                return 0;

            case "tscell":
                if (args.Length != 4 ||
                    !int.TryParse(args[2], out int row) ||
                    !int.TryParse(args[3], out int column))
                {
                    throw new ArgumentException(
                        "Usage: tscell ID ROW COLUMN");
                }

                FindSession(args).ScreenCell(
                    row, column, output);

                return 0;

            case "tsresize":
                if (args.Length != 4 ||
                    !ushort.TryParse(args[2], out ushort rows) ||
                    !ushort.TryParse(args[3], out ushort columns))
                {
                    throw new ArgumentException(
                        "Usage: tsresize ID ROWS COLUMNS");
                }

                FindSession(args).ResizeScreen(
                    rows, columns);

                return 0;

            case "tswait":
            {
                int milliseconds = 10000;

                if (args.Length > 3 ||
                    (args.Length == 3 &&
                     !int.TryParse(
                         args[2], out milliseconds)) ||
                    milliseconds < 0 ||
                    milliseconds > 60000)
                {
                    throw new ArgumentException(
                        "Usage: tswait ID [0..60000 ms]");
                }

                return FindSession(args).Wait(milliseconds);
            }

            case "tsclose":
            {
                Session session = FindSession(args);

                sessions.Remove(session.Id);

                session.Dispose();

                output.WriteLine(
                    $"SESSION_CLOSED={session.Id}");

                return 0;
            }

            default:
                return 127;
        }
    }

    public static int OpenLeasedSession(
        string[] command,
        TextWriter output,
        IDisposable? lease)
    {
        try
        {
            int id = nextSession;

            int result =
                SessionCommand(command, output);

            if (result == 0)
            {
                sessions[id].ComponentLease = lease;

                // Ownership transferred to session.
                lease = null;
            }

            return result;
        }
        finally
        {
            lease?.Dispose();
        }
    }

    public static void CloseSessions()
    {
        foreach (Session session in sessions.Values)
        {
            try
            {
                session.Dispose();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(
                    $"EVIX session {session.Id}: {ex.Message}");
            }
        }

        sessions.Clear();
    }

    public void Dispose()
    {
        Slave.Dispose();
        Master.Dispose();
        slave.Dispose();
        master.Dispose();
    }
}
