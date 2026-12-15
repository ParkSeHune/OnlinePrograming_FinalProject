using System;
using System.Text;

internal static class RoomChatProtocol
{
    public const ushort Request = 221, Response = 222, Notify = 223;
    public const int MaxMessageBytes = 256;
    const int UserIdSize = 33;
    const int MessageSize = MaxMessageBytes + 1;

    public static bool TryEncode(string message, out byte[] body)
    {
        body = null;
        if (string.IsNullOrWhiteSpace(message) || message.IndexOf('\0') >= 0 ||
            Encoding.UTF8.GetByteCount(message) > MaxMessageBytes) return false;
        body = new byte[MessageSize];
        Encoding.UTF8.GetBytes(message, 0, message.Length, body, 0);
        return true;
    }

    public static bool TryDecode(byte[] body, out string sender, out string message)
    {
        sender = message = null;
        if (body.Length != UserIdSize + MessageSize) return false;
        int senderEnd = Array.IndexOf(body, (byte)0, 0, UserIdSize);
        int messageEnd = Array.IndexOf(body, (byte)0, UserIdSize, MessageSize);
        if (senderEnd <= 0 || messageEnd <= UserIdSize) return false;
        sender = Encoding.UTF8.GetString(body, 0, senderEnd);
        message = Encoding.UTF8.GetString(body, UserIdSize, messageEnd - UserIdSize);
        return true;
    }
}
