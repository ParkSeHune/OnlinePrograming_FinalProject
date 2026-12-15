using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

internal static class RoomProtocol
{
    public const ushort Create = 250, Created = 251, List = 252, Listings = 253, Join = 254, Rejected = 255;
    public const int TitleBytes = 60, PasswordBytes = 32;
    const int TitleField = TitleBytes + 1, PasswordField = PasswordBytes + 1;
    public const int RowSize = 42 + TitleField;

    public static byte[] CreateBody(string title, bool locked, string password)
    {
        var body = new byte[1 + TitleField + PasswordField];
        body[0] = locked ? (byte)1 : (byte)0;
        Encoding.UTF8.GetBytes(title, 0, title.Length, body, 1);
        if (locked) Encoding.UTF8.GetBytes(password, 0, password.Length, body, 1 + TitleField);
        return body;
    }

    public static byte[] JoinBody(uint listingId, string password)
    {
        var body = new byte[4 + PasswordField];
        BinaryPrimitives.WriteUInt32LittleEndian(body, listingId);
        Encoding.UTF8.GetBytes(password, 0, password.Length, body, 4);
        return body;
    }

    internal readonly struct Row
    {
        public readonly uint Id;
        public readonly int Number;
        public readonly string Host, Title;
        public readonly bool Locked;

        public Row(byte[] body, int offset)
        {
            Id = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(offset));
            Number = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset + 4)) + 1;
            Host = PlazaConnection.ReadString(body, offset + 8);
            if (body[offset + 41] > 1) throw new InvalidDataException("Invalid room type");
            Locked = body[offset + 41] != 0;
            Title = PlazaConnection.ReadString(body, offset + 42, TitleField);
        }
    }
}
