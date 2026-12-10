using System;
using System.Buffers.Binary;
using System.IO;

namespace NzbDrone.Core.MediaFiles.VideoHash
{
    /// <summary>
    /// The OpenSubtitles hash: file size plus the 64-bit sums of the first and last 64 KiB.
    /// It reads only 128 KiB per file, so it is fast on any disk or network share, and it is the
    /// same fingerprint Stash and StashDB use, so one hash serves duplicate detection and StashDB lookups.
    /// </summary>
    public static class OsHash
    {
        public const int ChunkSize = 64 * 1024;

        public static string Compute(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);

            return Compute(stream);
        }

        public static string Compute(Stream stream)
        {
            var length = stream.Length;

            if (length < ChunkSize)
            {
                // Same rule as Stash: files smaller than one chunk have no meaningful hash.
                return null;
            }

            var hash = unchecked((ulong)length);
            var buffer = new byte[ChunkSize];

            stream.Seek(0, SeekOrigin.Begin);
            ReadExactly(stream, buffer);
            hash = unchecked(hash + SumChunk(buffer));

            stream.Seek(Math.Max(0, length - ChunkSize), SeekOrigin.Begin);
            ReadExactly(stream, buffer);
            hash = unchecked(hash + SumChunk(buffer));

            return hash.ToString("x16");
        }

        private static ulong SumChunk(ReadOnlySpan<byte> buffer)
        {
            ulong sum = 0;

            for (var i = 0; i + 8 <= buffer.Length; i += 8)
            {
                sum = unchecked(sum + BinaryPrimitives.ReadUInt64LittleEndian(buffer.Slice(i, 8)));
            }

            return sum;
        }

        private static void ReadExactly(Stream stream, byte[] buffer)
        {
            var offset = 0;

            while (offset < buffer.Length)
            {
                var read = stream.Read(buffer, offset, buffer.Length - offset);

                if (read == 0)
                {
                    throw new EndOfStreamException("Unexpected end of file while hashing");
                }

                offset += read;
            }
        }
    }
}
