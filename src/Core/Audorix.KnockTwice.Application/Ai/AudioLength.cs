using System.Buffers.Binary;

namespace Audorix.KnockTwice.Application.Ai;

/// <summary>
/// How long a recording is, read from the file itself (Phase 91): providers do not all say it, and
/// what a browser claims cannot be trusted with a limit. Knows what browsers record: WebM, Ogg and
/// MP4, and also WAV and MP3.
/// </summary>
public static class AudioLength
{
    /// <summary>Whole seconds, at least one. Estimated when the file does not say: rather too long than too short.</summary>
    public static int SecondsOf(byte[] content, string contentType)
    {
        ArgumentNullException.ThrowIfNull(content);
        return Whole(Measure(content, contentType) ?? content.Length * 8 / 32_000d);
    }

    /// <summary>Null when the file does not say, or is damaged.</summary>
    public static double? Measure(ReadOnlySpan<byte> file, string contentType)
    {
        try
        {
            var seconds = contentType switch
            {
                "audio/webm" => WebM(file),
                "audio/ogg" => Ogg(file),
                "audio/mp4" => Mp4(file),
                "audio/wav" => Wav(file),
                "audio/mpeg" => Mp3(file),
                _ => null,
            };
            return seconds is > 0 and < 1_000_000 ? seconds : null;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or OverflowException)
        {
            return null; // Cut off in the middle of a field.
        }
    }

    /// <summary>One second of silence, to try a connection.</summary>
    public static byte[] Silence()
    {
        const int Rate = 16_000;
        var file = new byte[44 + (Rate * 2)];
        var span = file.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], file.Length - 8);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], Rate * 2);
        return file;
    }

    private static int Whole(double seconds) => (int)Math.Max(1, Math.Min(int.MaxValue, Math.Ceiling(seconds)));

    private static double? Wav(ReadOnlySpan<byte> file)
    {
        double rate = 0;
        for (var at = 12; at + 8 <= file.Length;)
        {
            var name = file.Slice(at, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            at += 8;
            if (name.SequenceEqual("fmt "u8))
            {
                rate = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 8)..]);
            }
            else if (name.SequenceEqual("data"u8))
            {
                // Recorders that write while recording leave the size open.
                return rate > 0 ? Math.Min(size is 0 ? long.MaxValue : size, file.Length - at) / rate : null;
            }

            at = checked((int)(at + size + (size & 1)));
        }

        return null;
    }

    /// <summary>Layer III, frame by frame, because the bit rate may change in between.</summary>
    private static double? Mp3(ReadOnlySpan<byte> file)
    {
        ReadOnlySpan<short> rates1 = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
        ReadOnlySpan<short> rates2 = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
        ReadOnlySpan<int> frequencies = [44_100, 48_000, 32_000];
        var at = 0;
        if (file.StartsWith("ID3"u8))
        {
            at = 10 + ((file[6] & 0x7F) << 21 | (file[7] & 0x7F) << 14 | (file[8] & 0x7F) << 7 | (file[9] & 0x7F)) + ((file[5] & 0x10) != 0 ? 10 : 0);
        }

        double seconds = 0;
        while (at + 4 <= file.Length)
        {
            var version = (file[at + 1] >> 3) & 3; // 3: MPEG 1, 2: MPEG 2, 0: MPEG 2.5
            var rate = file[at + 2] >> 4;
            var frequency = (file[at + 2] >> 2) & 3;
            if (file[at] != 0xFF || (file[at + 1] & 0xE6) != 0xE2 || version == 1 || rate is 0 or 15 || frequency == 3)
            {
                at++; // Between frames, or a tag at the end.
                continue;
            }

            var samples = version == 3 ? 1152 : 576;
            var hertz = frequencies[frequency] >> (version == 3 ? 0 : version == 2 ? 1 : 2);
            seconds += (double)samples / hertz;
            at += (samples / 8 * (version == 3 ? rates1 : rates2)[rate] * 1000 / hertz) + ((file[at + 2] >> 1) & 1);
        }

        return seconds;
    }

    private static double? Ogg(ReadOnlySpan<byte> file)
    {
        double rate = 0;
        long skipped = 0, last = 0;
        for (var at = 0; at + 27 <= file.Length && file.Slice(at, 4).SequenceEqual("OggS"u8);)
        {
            var position = BinaryPrimitives.ReadInt64LittleEndian(file[(at + 6)..]);
            var segments = file[at + 26];
            var content = at + 27 + segments;
            if (rate is 0)
            {
                var head = file[content..];
                if (head.StartsWith("OpusHead"u8))
                {
                    (rate, skipped) = (48_000, BinaryPrimitives.ReadUInt16LittleEndian(head[10..]));
                }
                else if (head[1..].StartsWith("vorbis"u8))
                {
                    rate = BinaryPrimitives.ReadUInt32LittleEndian(head[12..]);
                }
                else
                {
                    return null;
                }
            }

            last = Math.Max(last, position); // -1: no packet ends on this page.
            foreach (var size in file.Slice(at + 27, segments))
            {
                content += size;
            }

            at = content;
        }

        return rate > 0 ? (last - skipped) / rate : null;
    }

    /// <summary>Browsers leave the length of a recording open, so the time of the last block counts.</summary>
    private static double? WebM(ReadOnlySpan<byte> file)
    {
        double scale = 1_000_000, stated = 0;
        long cluster = 0, last = 0;
        for (var at = 0; at < file.Length;)
        {
            var id = Number(file, ref at, keepMarker: true, out _);
            var size = Number(file, ref at, keepMarker: false, out var open);
            switch (id)
            {
                case 0x18538067 or 0x1549A966 or 0x1F43B675 or 0xA0: // Segment, Info, Cluster, BlockGroup: their content follows.
                    continue;
                case 0x2AD7B1:
                    scale = Unsigned(file.Slice(at, (int)size));
                    break;
                case 0x4489:
                    stated = size == 4 ? BinaryPrimitives.ReadSingleBigEndian(file[at..]) : BinaryPrimitives.ReadDoubleBigEndian(file[at..]);
                    break;
                case 0xE7:
                    cluster = (long)Unsigned(file.Slice(at, (int)size));
                    last = Math.Max(last, cluster);
                    break;
                case 0xA3 or 0xA1: // SimpleBlock, Block
                    var block = at;
                    Number(file, ref block, keepMarker: false, out _);
                    last = Math.Max(last, cluster + BinaryPrimitives.ReadInt16BigEndian(file[block..]));
                    break;
            }

            if (open || size > file.Length - at)
            {
                break;
            }

            at += (int)size;
        }

        return Math.Max(stated, last) * scale / 1_000_000_000;
    }

    /// <summary>A number of WebM whose first byte says how long it is.</summary>
    private static long Number(ReadOnlySpan<byte> file, ref int at, bool keepMarker, out bool open)
    {
        var first = file.Slice(at, 1)[0];
        var length = first == 0 ? throw new ArgumentOutOfRangeException(nameof(file)) : System.Numerics.BitOperations.LeadingZeroCount((uint)first) - 23;
        long value = keepMarker ? first : first & ((1 << (8 - length)) - 1);
        foreach (var next in file.Slice(at + 1, length - 1))
        {
            value = (value << 8) | next;
        }

        at += length;
        open = !keepMarker && value == (1L << (7 * length)) - 1;
        return value;
    }

    private static ulong Unsigned(ReadOnlySpan<byte> bytes)
    {
        ulong value = 0;
        foreach (var next in bytes)
        {
            value = (value << 8) | next;
        }

        return value;
    }

    private static double? Mp4(ReadOnlySpan<byte> file)
    {
        double movie = 0, scale = 0, end = 0, start = 0;
        uint usual = 0, sample = 0;
        for (var at = 0; at + 8 <= file.Length;)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file[at..]);
            var name = file.Slice(at + 4, 4);
            var header = 8;
            if (size == 1)
            {
                (size, header) = (BinaryPrimitives.ReadInt64BigEndian(file[(at + 8)..]), 16);
            }

            if (size < header && size != 0)
            {
                break;
            }

            if (name.SequenceEqual("moov"u8) || name.SequenceEqual("trak"u8) || name.SequenceEqual("mdia"u8) || name.SequenceEqual("mvex"u8) || name.SequenceEqual("moof"u8) || name.SequenceEqual("traf"u8))
            {
                at += header; // Their content follows.
                continue;
            }

            var box = file[(at + header)..];
            if (name.SequenceEqual("mvhd"u8) || (name.SequenceEqual("mdhd"u8) && scale is 0))
            {
                var wide = box[0] == 1;
                var units = BinaryPrimitives.ReadUInt32BigEndian(box[(wide ? 20 : 12)..]);
                if (name[1] == (byte)'d')
                {
                    scale = units;
                }
                else if (units > 0)
                {
                    movie = (wide ? BinaryPrimitives.ReadUInt64BigEndian(box[24..]) : BinaryPrimitives.ReadUInt32BigEndian(box[16..])) / (double)units;
                }
            }
            else if (name.SequenceEqual("trex"u8))
            {
                usual = BinaryPrimitives.ReadUInt32BigEndian(box[12..]);
            }
            else if (name.SequenceEqual("tfhd"u8))
            {
                var flags = BinaryPrimitives.ReadUInt32BigEndian(box) & 0xFFFFFF;
                sample = (flags & 0x8) != 0 ? BinaryPrimitives.ReadUInt32BigEndian(box[(8 + ((flags & 0x1) != 0 ? 8 : 0) + ((flags & 0x2) != 0 ? 4 : 0))..]) : usual;
            }
            else if (name.SequenceEqual("tfdt"u8))
            {
                start = box[0] == 1 ? BinaryPrimitives.ReadUInt64BigEndian(box[4..]) : BinaryPrimitives.ReadUInt32BigEndian(box[4..]);
                end = Math.Max(end, start);
            }
            else if (name.SequenceEqual("trun"u8))
            {
                // Its samples follow the ones before; samples with a length of their own are counted one by one.
                var flags = BinaryPrimitives.ReadUInt32BigEndian(box) & 0xFFFFFF;
                var count = BinaryPrimitives.ReadUInt32BigEndian(box[4..]);
                if ((flags & 0x100) == 0)
                {
                    start += (double)count * sample;
                }
                else
                {
                    var row = 4 * System.Numerics.BitOperations.PopCount(flags & 0xF00);
                    var first = 8 + ((flags & 0x1) != 0 ? 4 : 0) + ((flags & 0x4) != 0 ? 4 : 0);
                    for (var i = 0; i < count && first + (i * row) + 4 <= box.Length; i++)
                    {
                        start += BinaryPrimitives.ReadUInt32BigEndian(box[(first + (i * row))..]);
                    }
                }

                end = Math.Max(end, start);
            }

            if (size == 0 || size > file.Length - at)
            {
                break;
            }

            at += (int)size;
        }

        return movie > 0 ? movie : scale > 0 ? end / scale : null;
    }
}
