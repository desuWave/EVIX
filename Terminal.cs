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

    public void Dispose()
    {
        Slave.Dispose();
        Master.Dispose();
        slave.Dispose();
        master.Dispose();
    }
}
