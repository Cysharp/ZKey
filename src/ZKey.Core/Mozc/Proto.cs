using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace ZKey.Mozc;

// Just enough protobuf wire format to talk to mozc.commands.Command.
// Spike code: replace with a real codec once the message set is settled.
sealed class ProtoWriter
{
    readonly ArrayBufferWriter<byte> buffer = new();

    public ReadOnlySpan<byte> WrittenSpan => buffer.WrittenSpan;

    public byte[] ToArray() => buffer.WrittenSpan.ToArray();

    public void WriteVarint(int field, ulong value)
    {
        WriteRawVarint((ulong)field << 3);
        WriteRawVarint(value);
    }

    public void WriteString(int field, string value)
    {
        var length = Encoding.UTF8.GetByteCount(value);
        WriteRawVarint(((ulong)field << 3) | 2);
        WriteRawVarint((ulong)length);
        Encoding.UTF8.GetBytes(value, buffer.GetSpan(length));
        buffer.Advance(length);
    }

    public void WriteMessage(int field, ProtoWriter message)
    {
        var bytes = message.WrittenSpan;
        WriteRawVarint(((ulong)field << 3) | 2);
        WriteRawVarint((ulong)bytes.Length);
        buffer.Write(bytes);
    }

    void WriteRawVarint(ulong value)
    {
        var span = buffer.GetSpan(10);
        var i = 0;
        while (value >= 128)
        {
            span[i++] = (byte)(value | 128);
            value >>= 7;
        }
        span[i++] = (byte)value;
        buffer.Advance(i);
    }
}

ref struct ProtoReader(ReadOnlySpan<byte> data)
{
    const int WireVarint = 0;
    const int WireFixed64 = 1;
    const int WireBytes = 2;
    const int WireStartGroup = 3;
    const int WireEndGroup = 4;
    const int WireFixed32 = 5;

    ReadOnlySpan<byte> rest = data;

    public int Field { get; private set; }
    public int WireType { get; private set; }

    // Advances to the next field. The caller must consume it with a Read* method or Skip.
    public bool Next()
    {
        if (rest.IsEmpty) return false;
        var tag = ReadVarint();
        Field = (int)(tag >> 3);
        WireType = (int)(tag & 7);
        return true;
    }

    public ulong ReadVarint()
    {
        var result = 0UL;
        var shift = 0;
        while (true)
        {
            var b = rest[0];
            rest = rest[1..];
            result |= (ulong)(b & 127) << shift;
            if (b < 128) return result;
            shift += 7;
        }
    }

    public ReadOnlySpan<byte> ReadBytes()
    {
        var length = (int)ReadVarint();
        var value = rest[..length];
        rest = rest[length..];
        return value;
    }

    public string ReadString() => Encoding.UTF8.GetString(ReadBytes());

    // Returns the body of a proto2 group and consumes its end tag.
    public ReadOnlySpan<byte> ReadGroup()
    {
        var groupField = Field;
        var start = rest;
        while (true)
        {
            var beforeTag = rest;
            if (!Next()) throw new InvalidDataException("Unterminated group.");
            if (WireType == WireEndGroup && Field == groupField)
            {
                return start[..(start.Length - beforeTag.Length)];
            }
            Skip();
        }
    }

    public void Skip()
    {
        switch (WireType)
        {
            case WireVarint: ReadVarint(); break;
            case WireFixed64: rest = rest[8..]; break;
            case WireBytes: ReadBytes(); break;
            case WireStartGroup: ReadGroup(); break;
            case WireFixed32: rest = rest[4..]; break;
            default: throw new InvalidDataException($"Unexpected wire type {WireType}.");
        }
    }
}
