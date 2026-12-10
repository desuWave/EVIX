using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace EVIX;

internal static class Clipboard
{
    internal const int Limit = 262144;

    private static readonly UTF8Encoding Utf8 =
        new(false, true);

    internal sealed class Capture : MemoryStream
    {
        private void Reserve(int count)
        {
            if (count < 0 ||
                Position > Limit - (long)count)
            {
                throw new InvalidDataException(
                    "ECP capture exceeds 262144 bytes.");
            }
        }

        public override void Write(
            byte[] buffer, int offset, int count)
        {
            Reserve(count);

            base.Write(buffer, offset, count);
        }

        public override void Write(
            ReadOnlySpan<byte> buffer)
        {
            Reserve(buffer.Length);

            base.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            Reserve(1);

            base.WriteByte(value);
        }

        public override void SetLength(long value)
        {
            if (value < 0 || value > Limit)
                throw new InvalidDataException(
                    "Invalid ECP capture length.");

            base.SetLength(value);
        }
    }

    public static bool IsCommand(string name)
    {
        return name is "ecp" or "evix-clipboard-set";
    }

    private static byte[] ReadInput(Stream input)
    {
        using MemoryStream data = new();

        byte[] buffer = new byte[8192];

        while (true)
        {
            int received = input.Read(
                buffer, 0,
                Math.Min(
                    buffer.Length,
                    Limit + 1 - (int)data.Length));

            if (received == 0)
                break;

            data.Write(buffer, 0, received);

            if (data.Length > Limit)
                throw new InvalidDataException(
                    "ECP input exceeds 262144 bytes.");
        }

        return data.ToArray();
    }

    public static int Execute(
        string[] args, Stream? input)
    {
        string? endpoint =
            Environment.GetEnvironmentVariable(
                "EVIX_CLIPBOARD_SOCKET");

        if (string.IsNullOrEmpty(endpoint))
            throw new InvalidOperationException(
                "EVIX clipboard bridge unavailable.");

        if (!Path.IsPathFullyQualified(endpoint))
            throw new InvalidOperationException(
                "Invalid clipboard endpoint.");

        byte[] data;

        if (args.Length > 1)
        {
            if (input is not null)
                throw new ArgumentException(
                    "Use text arguments or input, not both.");

            data = Utf8.GetBytes(
                string.Join(" ", args.Skip(1)));
        }
        else
        {
            if (input is null)
                throw new ArgumentException(
                    "Usage: ecp TEXT or COMMAND | ecp");

            data = ReadInput(input);
        }

        if (data.Length > Limit)
            throw new InvalidDataException(
                "ECP input exceeds 262144 bytes.");

        // Reject malformed UTF-8 instead of silently
        // replacing invalid sequences.
        Utf8.GetCharCount(data);

        using Socket socket = new(
            AddressFamily.Unix,
            SocketType.Stream,
            ProtocolType.Unspecified);

        socket.ReceiveTimeout = 10000;
        socket.SendTimeout = 10000;

        socket.Connect(
            new UnixDomainSocketEndPoint(endpoint));

        using NetworkStream channel =
            new(socket, ownsSocket: false);

        byte[] header = new byte[8];

        header[0] = (byte)'E';
        header[1] = (byte)'C';
        header[2] = (byte)'P';
        header[3] = (byte)'1';

        BinaryPrimitives.WriteInt32BigEndian(
            header.AsSpan(4), data.Length);

        channel.Write(header);
        channel.Write(data);
        channel.Flush();

        int response = channel.ReadByte();

        if (response != 0)
            throw new IOException(
                "Android clipboard request failed: " +
                response);

        return 0;
    }
}
