using System.Text;

namespace UsbArtifactInjector.Services;

internal sealed class EvtxAppender(string evtxPath)
{
    private const int HeaderSize = 4096;
    private const int ChunkSize = 65536;
    private static readonly byte[] ChunkSignature = "ElfChnk\0"u8.ToArray();

    public void AppendXmlEvent(string xml, DateTimeOffset timestamp, long eventRecordId)
    {
        if (!File.Exists(evtxPath))
        {
            throw new FileNotFoundException("Канал журнала не найден", evtxPath);
        }

        using var stream = new FileStream(
            evtxPath,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.None);
        if (stream.Length < HeaderSize + ChunkSize)
        {
            throw new InvalidOperationException("Некорректный формат EVTX");
        }

        var xmlBytes = Encoding.Unicode.GetBytes(xml + '\0');
        var record = BuildEventRecord(xmlBytes, timestamp, eventRecordId);
        var chunkIndex = FindLastChunkIndex(stream);
        var chunkOffset = HeaderSize + (long)chunkIndex * ChunkSize;

        stream.Seek(chunkOffset, SeekOrigin.Begin);
        var chunk = new byte[ChunkSize];
        _ = stream.Read(chunk, 0, ChunkSize);

        var freeOffset = BitConverter.ToInt32(chunk, 48);
        if (freeOffset <= 0 || freeOffset + record.Length > ChunkSize)
        {
            chunkIndex++;
            chunkOffset = HeaderSize + (long)chunkIndex * ChunkSize;
            if (chunkOffset + ChunkSize > stream.Length)
            {
                stream.SetLength(chunkOffset + ChunkSize);
            }

            chunk = CreateEmptyChunk((uint)chunkIndex + 1);
            freeOffset = 512;
        }

        Buffer.BlockCopy(record, 0, chunk, freeOffset, record.Length);
        var newFree = freeOffset + record.Length;
        BitConverter.TryWriteBytes(chunk.AsSpan(48, 4), newFree);
        BitConverter.TryWriteBytes(chunk.AsSpan(40, 4), BitConverter.ToInt32(chunk, 40) + 1);
        BitConverter.TryWriteBytes(chunk.AsSpan(24, 8), timestamp.ToFileTime());
        BitConverter.TryWriteBytes(chunk.AsSpan(16, 8), timestamp.ToFileTime());

        stream.Seek(chunkOffset, SeekOrigin.Begin);
        stream.Write(chunk, 0, ChunkSize);

        UpdateFileHeader(stream, chunkIndex, timestamp, eventRecordId);
    }

    private static void UpdateFileHeader(FileStream stream, int chunkIndex, DateTimeOffset timestamp, long eventRecordId)
    {
        stream.Seek(48, SeekOrigin.Begin);
        var numberOfChunks = ReadUInt32(stream, 48);
        if (chunkIndex + 1 > numberOfChunks)
        {
            WriteUInt32(stream, 48, (uint)(chunkIndex + 1));
        }

        WriteUInt64(stream, 88, eventRecordId);
        WriteUInt64(stream, 96, eventRecordId + 1);
        WriteUInt64(stream, 56, timestamp.ToFileTime());
    }

    private static byte[] BuildEventRecord(byte[] xmlBytes, DateTimeOffset timestamp, long eventRecordId)
    {
        var size = 32 + xmlBytes.Length;
        size = (size + 7) & ~7;
        var record = new byte[size];
        record[0] = 0x00;
        record[1] = 0x00;
        record[2] = 0x02;
        record[3] = 0x00;
        BitConverter.TryWriteBytes(record.AsSpan(4, 4), size);
        BitConverter.TryWriteBytes(record.AsSpan(8, 8), timestamp.ToFileTime());
        BitConverter.TryWriteBytes(record.AsSpan(16, 8), eventRecordId);
        BitConverter.TryWriteBytes(record.AsSpan(24, 4), xmlBytes.Length);
        Buffer.BlockCopy(xmlBytes, 0, record, 32, xmlBytes.Length);
        return record;
    }

    private static byte[] CreateEmptyChunk(uint chunkNumber)
    {
        var chunk = new byte[ChunkSize];
        ChunkSignature.CopyTo(chunk, 0);
        var now = DateTime.UtcNow.ToFileTime();
        BitConverter.TryWriteBytes(chunk.AsSpan(8, 8), now);
        BitConverter.TryWriteBytes(chunk.AsSpan(16, 8), now);
        BitConverter.TryWriteBytes(chunk.AsSpan(24, 8), now);
        BitConverter.TryWriteBytes(chunk.AsSpan(32, 4), chunkNumber);
        BitConverter.TryWriteBytes(chunk.AsSpan(40, 4), 0);
        BitConverter.TryWriteBytes(chunk.AsSpan(48, 4), 512);
        BitConverter.TryWriteBytes(chunk.AsSpan(52, 4), ChunkSize);
        return chunk;
    }

    private static int FindLastChunkIndex(FileStream stream)
    {
        stream.Seek(48, SeekOrigin.Begin);
        var count = ReadUInt32(stream, 48);
        return count == 0 ? 0 : (int)count - 1;
    }

    private static uint ReadUInt32(FileStream stream, long offset)
    {
        stream.Seek(offset, SeekOrigin.Begin);
        Span<byte> buf = stackalloc byte[4];
        _ = stream.Read(buf);
        return BitConverter.ToUInt32(buf);
    }

    private static void WriteUInt32(FileStream stream, long offset, uint value)
    {
        stream.Seek(offset, SeekOrigin.Begin);
        stream.Write(BitConverter.GetBytes(value));
    }

    private static void WriteUInt64(FileStream stream, long offset, long value)
    {
        stream.Seek(offset, SeekOrigin.Begin);
        stream.Write(BitConverter.GetBytes(value));
    }
}
