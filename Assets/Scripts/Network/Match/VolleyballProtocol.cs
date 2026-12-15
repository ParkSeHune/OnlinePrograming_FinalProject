using System;
using System.Buffers.Binary;
using System.Text;
using UnityEngine;

internal enum VolleyballPhase : byte { Waiting, Countdown, Rally, PointPause, Finished }
internal enum VolleyballHit : byte { None, Bump, Spike }

[Flags]
internal enum VolleyballAction : byte { None = 0, Jump = 1, Spike = 2 }

internal struct VolleyballInput
{
    public sbyte Horizontal;
    public sbyte Forward;
    public VolleyballAction Actions;
}

internal struct VolleyballState
{
    public uint Tick;
    public VolleyballPhase Phase;
    public ushort PhaseMilliseconds;
    public byte LeftScore, RightScore, ServerSide, LeftSets, RightSets;
    public ushort Rally, HitNumber;
    public VolleyballHit Hit;
    public byte HitterSide;
    public Vector3 Left, Right, Ball, BallVelocity;

    public Vector3 Player(int side) => side == 0 ? Left : Right;
    public bool SetComplete => LeftScore == VolleyballCourt.PointsPerSet || RightScore == VolleyballCourt.PointsPerSet;
    public int SetNumber => LeftSets + RightSets + (SetComplete ? 0 : 1);
    public int Sets(int side) => side == 0 ? LeftSets : RightSets;

    public static VolleyballState Interpolate(VolleyballState from, VolleyballState to, float t)
    {
        if (from.Rally != to.Rally) return to;
        to.Left = Vector3.Lerp(from.Left, to.Left, t);
        to.Right = Vector3.Lerp(from.Right, to.Right, t);
        to.Ball = Vector3.Lerp(from.Ball, to.Ball, t);
        return to;
    }
}

internal static class VolleyballProtocol
{
    public const ushort Ready = 260, Input = 261, State = 262;
    public const ushort Rematch = 263, RematchStatus = 264;
    public const byte Version = 2;
    public const int TickRate = 60;
    const int CommonLength = 38;
    const int StateLength = 104;

    public static byte[] MakeRequest(string matchId) => MakeBody(matchId, CommonLength);

    public static bool Matches(byte[] body, string matchId) =>
        body.Length >= CommonLength && body[0] == Version && matchId != null && body[37] == 0 &&
        string.Equals(Encoding.ASCII.GetString(body, 1, 36), matchId, StringComparison.OrdinalIgnoreCase);

    public static byte[] MakeInput(string matchId, uint sequence, VolleyballInput input)
    {
        var body = MakeBody(matchId, 45);
        BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(38), sequence);
        body[42] = unchecked((byte)input.Horizontal);
        body[43] = unchecked((byte)input.Forward);
        body[44] = (byte)input.Actions;
        return body;
    }

    public static bool TryReadState(byte[] body, string matchId, out VolleyballState state)
    {
        state = default;
        if (body.Length != StateLength || !Matches(body, matchId) ||
            body[45] > VolleyballCourt.PointsPerSet || body[46] > VolleyballCourt.PointsPerSet ||
            body[102] > VolleyballCourt.SetsToWin || body[103] > VolleyballCourt.SetsToWin ||
            body[42] > (byte)VolleyballPhase.Finished || body[47] > 1 ||
            body[52] > (byte)VolleyballHit.Spike || body[53] > 1)
            return false;

        state = new VolleyballState
        {
            Tick = BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(38)),
            Phase = (VolleyballPhase)body[42],
            PhaseMilliseconds = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(43)),
            LeftScore = body[45],
            RightScore = body[46],
            ServerSide = body[47],
            Rally = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(48)),
            HitNumber = BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(50)),
            Hit = (VolleyballHit)body[52],
            HitterSide = body[53],
            Left = ReadVector(body, 54),
            Right = ReadVector(body, 66),
            Ball = ReadVector(body, 78),
            BallVelocity = ReadVector(body, 90),
            LeftSets = body[102],
            RightSets = body[103]
        };
        return IsFinite(state.Left) && IsFinite(state.Right) && IsFinite(state.Ball) && IsFinite(state.BallVelocity);
    }

    static byte[] MakeBody(string matchId, int length)
    {
        var body = new byte[length];
        body[0] = Version;
        Encoding.ASCII.GetBytes(matchId, 0, 36, body, 1);
        return body;
    }

    static Vector3 ReadVector(byte[] body, int offset) =>
        new Vector3(ReadFloat(body, offset), ReadFloat(body, offset + 4), ReadFloat(body, offset + 8));

    static float ReadFloat(byte[] body, int offset) =>
        BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(offset)));

    static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
}
