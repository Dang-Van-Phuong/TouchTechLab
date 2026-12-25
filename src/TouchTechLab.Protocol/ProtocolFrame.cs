using System.Buffers.Binary;
using System.Text.Json;

namespace TouchTechLab.Protocol;

public sealed class ProtocolFrame
{
    public const uint Magic = 0x54544C31; // "TTL1"
    public const byte CurrentVersion = 1;
    public const int HeaderSize = 24;
    public const int MaxPayloadBytes = 16 * 1024 * 1024; // 16 MiB

    public byte Version { get; init; } = CurrentVersion;
    public MessageType Type { get; init; }
    public byte Flags { get; init; }
    public long CorrelationId { get; init; }
    public byte[] Payload { get; init; } = Array.Empty<byte>();

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static ProtocolFrame FromJson<T>(MessageType type, T payload, long correlationId = 0)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        return new ProtocolFrame
        {
            Type = type,
            CorrelationId = correlationId,
            Payload = bytes
        };
    }

    public static ProtocolFrame FromBytes(MessageType type, byte[] payload, long correlationId = 0, byte flags = 1)
    {
        return new ProtocolFrame
        {
            Type = type,
            Flags = flags,
            CorrelationId = correlationId,
            Payload = payload
        };
    }

    public T DeserializeJson<T>()
    {
        return JsonSerializer.Deserialize<T>(Payload, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize payload for {Type} into {typeof(T).Name}.");
    }

    public byte[] ToWireBytes()
    {
        if (Payload.Length > MaxPayloadBytes)
        {
            throw new InvalidOperationException($"Payload size {Payload.Length} exceeds limit {MaxPayloadBytes}.");
        }

        var buffer = new byte[HeaderSize + Payload.Length];
        WriteHeader(buffer.AsSpan(0, HeaderSize), Type, Flags, CorrelationId, Payload);
        if (Payload.Length > 0)
        {
            Buffer.BlockCopy(Payload, 0, buffer, HeaderSize, Payload.Length);
        }
        return buffer;
    }

    public static async Task WriteAsync(Stream stream, ProtocolFrame frame, CancellationToken ct = default)
    {
        if (frame.Payload.Length > MaxPayloadBytes)
        {
            throw new InvalidOperationException($"Payload exceeds maximum frame size ({MaxPayloadBytes} bytes).");
        }

        var header = new byte[HeaderSize];
        WriteHeader(header, frame.Type, frame.Flags, frame.CorrelationId, frame.Payload);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        if (frame.Payload.Length > 0)
        {
            await stream.WriteAsync(frame.Payload, ct).ConfigureAwait(false);
        }
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<ProtocolFrame?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[HeaderSize];
        var gotHeader = await ReadExactOrEofAsync(stream, header, ct).ConfigureAwait(false);
        if (!gotHeader)
        {
            return null;
        }

        uint magic = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
        if (magic != Magic)
        {
            throw new InvalidDataException($"Invalid protocol magic 0x{magic:X8}.");
        }

        byte version = header[4];
        if (version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported protocol version {version}.");
        }

        var type = (MessageType)BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(5, 2));
        byte flags = header[7];
        long correlationId = BinaryPrimitives.ReadInt64BigEndian(header.AsSpan(8, 8));
        int payloadLength = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16, 4));
        uint expectedCrc = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20, 4));

        if (payloadLength < 0 || payloadLength > MaxPayloadBytes)
        {
            throw new InvalidDataException($"Invalid payload length {payloadLength}.");
        }

        var payload = payloadLength == 0 ? Array.Empty<byte>() : new byte[payloadLength];
        if (payloadLength > 0)
        {
            var gotPayload = await ReadExactOrEofAsync(stream, payload, ct).ConfigureAwait(false);
            if (!gotPayload)
            {
                throw new EndOfStreamException("Connection closed mid-frame.");
            }
        }

        uint actualCrc = ComputeChecksum(header.AsSpan(0, 20), payload);
        if (actualCrc != expectedCrc)
        {
            throw new InvalidDataException($"Frame checksum mismatch (expected 0x{expectedCrc:X8}, got 0x{actualCrc:X8}).");
        }

        return new ProtocolFrame
        {
            Version = version,
            Type = type,
            Flags = flags,
            CorrelationId = correlationId,
            Payload = payload
        };
    }

    private static void WriteHeader(Span<byte> header, MessageType type, byte flags, long correlationId, ReadOnlySpan<byte> payload)
    {
        BinaryPrimitives.WriteUInt32BigEndian(header.Slice(0, 4), Magic);
        header[4] = CurrentVersion;
        BinaryPrimitives.WriteUInt16BigEndian(header.Slice(5, 2), (ushort)type);
        header[7] = flags;
        BinaryPrimitives.WriteInt64BigEndian(header.Slice(8, 8), correlationId);
        BinaryPrimitives.WriteInt32BigEndian(header.Slice(16, 4), payload.Length);
        uint crc = ComputeChecksum(header.Slice(0, 20), payload);
        BinaryPrimitives.WriteUInt32BigEndian(header.Slice(20, 4), crc);
    }

    private static uint ComputeChecksum(ReadOnlySpan<byte> headerPrefix, ReadOnlySpan<byte> payload)
    {
        // Fast IEEE CRC32 without external dependencies
        uint crc = 0xFFFFFFFFu;
        crc = UpdateCrc32(crc, headerPrefix);
        crc = UpdateCrc32(crc, payload);
        return ~crc;
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[i] = c;
        }
        return table;
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static async Task<bool> ReadExactOrEofAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return totalRead == 0 ? false : throw new EndOfStreamException("Unexpected EOF while reading frame.");
            }
            totalRead += read;
        }
        return true;
    }
}
