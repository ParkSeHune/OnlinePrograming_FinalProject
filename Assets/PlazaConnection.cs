using System;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

// Ver6 TCP framing. The main thread polls only available bytes, including partial headers.
internal sealed class PlazaConnection : IDisposable
{
    readonly TcpClient client = new TcpClient { NoDelay = true, SendTimeout = 1000 };
    readonly byte[] incoming = new byte[8192];
    int buffered;
    NetworkStream stream;

    public async Task Connect(string host, int port)
    {
        var connecting = client.ConnectAsync(host, port);
        if (await Task.WhenAny(connecting, Task.Delay(5000)) != connecting)
            throw new TimeoutException();
        await connecting;
        stream = client.GetStream();
    }

    public void Send(ushort id, params byte[] body)
    {
        var packet = new byte[5 + body.Length];
        packet[0] = (byte)packet.Length;
        packet[1] = (byte)(packet.Length >> 8);
        packet[2] = (byte)id;
        packet[3] = (byte)(id >> 8);
        Buffer.BlockCopy(body, 0, packet, 5, body.Length);
        stream.Write(packet, 0, packet.Length);
    }

    public void Poll(Action<ushort, byte[]> handle)
    {
        if (stream == null || !client.Client.Poll(0, SelectMode.SelectRead)) return;
        int read = stream.Read(incoming, buffered, incoming.Length - buffered);
        if (read == 0) throw new EndOfStreamException();
        buffered += read;
        int start = 0;
        while (buffered - start >= 5)
        {
            int size = BitConverter.ToUInt16(incoming, start);
            if (size < 5 || size > incoming.Length) throw new InvalidDataException();
            if (size > buffered - start) break;
            ushort id = BitConverter.ToUInt16(incoming, start + 2);
            var body = new byte[size - 5];
            Buffer.BlockCopy(incoming, start + 5, body, 0, body.Length);
            handle(id, body);
            if (stream == null) return;
            start += size;
        }
        buffered -= start;
        if (buffered > 0) Buffer.BlockCopy(incoming, start, incoming, 0, buffered);
    }

    public static string ReadString(byte[] body, int offset, int size = 33)
    {
        int end = Array.IndexOf(body, (byte)0, offset, size);
        if (end < 0) throw new InvalidDataException();
        return Encoding.UTF8.GetString(body, offset, end - offset);
    }

    public void Dispose()
    {
        stream = null;
        client.Close();
    }
}
