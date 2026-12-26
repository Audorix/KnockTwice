using System.Buffers.Binary;
using System.Text;
using Audorix.KnockTwice.Application.Ai;
using Audorix.KnockTwice.Infrastructure.AI;
using Xunit;

namespace Audorix.KnockTwice.UnitTests;

/// <summary>Phase 91: the length of a recording decides what counts towards the limit.</summary>
public sealed class AudioLengthTests
{
    [Fact]
    public void Wave_files_say_their_length_also_when_it_was_left_open()
    {
        var silence = AudioLength.Silence();
        Assert.Equal(1d, AudioLength.Measure(silence, "audio/wav"));
        BinaryPrimitives.WriteUInt32LittleEndian(silence.AsSpan(40), uint.MaxValue);
        Assert.Equal(1d, AudioLength.Measure(silence, "audio/wav"));
        Assert.Equal(1, AudioLength.SecondsOf(silence, "audio/wav"));
    }

    [Fact]
    public void Recordings_of_browsers_in_webm_are_as_long_as_their_last_block()
    {
        // Segment and clusters of open length, as MediaRecorder writes them.
        byte[] Cluster(ushort start, params short[] blocks) =>
        [
            0x1F, 0x43, 0xB6, 0x75, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
            0xE7, 0x82, (byte)(start >> 8), (byte)start,
            .. blocks.SelectMany(b => new byte[] { 0xA3, 0x86, 0x81, (byte)(b >> 8), (byte)b, 0x80, 1, 2 }),
        ];
        byte[] file =
        [
            0x1A, 0x45, 0xDF, 0xA3, 0x82, 0, 0, 0x18, 0x53, 0x80, 0x67, 0x01, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF,
            0x15, 0x49, 0xA9, 0x66, 0x87, 0x2A, 0xD7, 0xB1, 0x83, 0x0F, 0x42, 0x40, .. Cluster(0, 0, 60, 120), .. Cluster(5000, 0, 2500),
        ];
        Assert.Equal(7.5, AudioLength.Measure(file, "audio/webm"));
        Assert.Equal(8, AudioLength.SecondsOf(file, "audio/webm"));
        Assert.Null(AudioLength.Measure(file.AsSpan(0, file.Length - 5), "audio/webm") is > 7.5 ? 1 : null);
    }

    [Fact]
    public void Mp3_counts_frames_whatever_their_bit_rate()
    {
        // MPEG 1, 44.1 kHz: 128 kbit/s (417 bytes) and 64 kbit/s (208 bytes), after a tag and before another.
        byte[] Frame(byte rate, int size) => [0xFF, 0xFB, rate, 0, .. new byte[size - 4]];
        byte[] file = [.. "ID3"u8, 4, 0, 0, 0, 0, 0, 5, 0xFF, 0xFB, 0x90, 0, 0, .. Enumerable.Range(0, 100).SelectMany(i => i % 2 == 0 ? Frame(0x90, 417) : Frame(0x50, 208)), .. "TAG"u8, .. new byte[125]];
        Assert.Equal(100 * 1152 / 44_100d, AudioLength.Measure(file, "audio/mpeg")!.Value, 6);

        // MPEG 2, 22.05 kHz, 64 kbit/s: 208 bytes with half the samples.
        file = [.. Enumerable.Range(0, 10).SelectMany(_ => (byte[])[0xFF, 0xF3, 0x80, 0, .. new byte[204]])];
        Assert.Equal(10 * 576 / 22_050d, AudioLength.Measure(file, "audio/mpeg")!.Value, 6);
        Assert.Null(AudioLength.Measure(new byte[500], "audio/mpeg"));
    }

    [Fact]
    public void Ogg_counts_samples()
    {
        byte[] Page(long position, byte[] content)
        {
            var page = new byte[28 + content.Length];
            "OggS"u8.CopyTo(page);
            BinaryPrimitives.WriteInt64LittleEndian(page.AsSpan(6), position);
            (page[26], page[27]) = (1, (byte)content.Length);
            content.CopyTo(page, 28);
            return page;
        }

        var head = new byte[19];
        "OpusHead"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt16LittleEndian(head.AsSpan(10), 312);
        Assert.Equal(12d, AudioLength.Measure([.. Page(0, head), .. Page(-1, [1]), .. Page((48_000 * 12) + 312, [1, 2])], "audio/ogg"));
        Assert.Null(AudioLength.Measure(Page(0, Encoding.ASCII.GetBytes("something else")), "audio/ogg"));
    }

    [Fact]
    public void Mp4_says_its_length_or_the_sum_of_its_fragments()
    {
        static byte[] Box(string name, params byte[][] content)
        {
            var body = content.SelectMany(c => c).ToArray();
            var box = new byte[8 + body.Length];
            BinaryPrimitives.WriteInt32BigEndian(box, box.Length);
            Encoding.ASCII.GetBytes(name).CopyTo(box, 4);
            body.CopyTo(box, 8);
            return box;
        }

        static byte[] Words(params uint[] values) => values.SelectMany(v => new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v }).ToArray();
        byte[] Movie(uint length) => Box("moov", Box("mvhd", Words(0, 0, 0, 1000, length)), Box("trak", Box("mdia", Box("mdhd", Words(0, 0, 0, 48_000, 0)))));
        Assert.Equal(4.2, AudioLength.Measure([.. Box("ftyp", Words(0)), .. Movie(4200)], "audio/mp4"));

        byte[] Part(uint start) => Box("moof", Box("traf", Box("tfhd", Words(0x20008, 1, 1024)), Box("tfdt", Words(0, start)), Box("trun", Words(0, 47))));
        var fragments = AudioLength.Measure([.. Movie(0), .. Part(0), .. Box("mdat", new byte[9]), .. Part(96_000)], "audio/mp4");
        Assert.Equal((96_000 + (47 * 1024)) / 48_000d, fragments);
    }

    [Theory]
    [InlineData("audio/webm")]
    [InlineData("audio/ogg")]
    [InlineData("audio/mp4")]
    [InlineData("audio/wav")]
    [InlineData("audio/mpeg")]
    public void Damaged_files_are_estimated_and_never_stop_the_server(string type)
    {
        var random = new Random(91);
        for (var i = 0; i < 2000; i++)
        {
            var file = new byte[random.Next(0, 300)];
            random.NextBytes(file);
            if (i % 2 == 0 && file.Length > 8)
            {
                (type switch { "audio/webm" => new byte[] { 0x1F, 0x43, 0xB6, 0x75, 0x01 }, "audio/ogg" => "OggS"u8.ToArray(), "audio/mp4" => "\0\0\0\x18moof"u8.ToArray(), _ => "RIFF"u8.ToArray() }).CopyTo(file, 0);
            }

            Assert.InRange(AudioLength.SecondsOf(file, type), 1, 1_000_000);
        }

        Assert.Equal(60, AudioLength.SecondsOf(new byte[240_000], type));
    }

    [Theory]
    [InlineData("None", "", "", true)]
    [InlineData("OpenAICompatible", "http://localhost:8000/v1", "whisper", true)]
    [InlineData("OpenAICompatible", "http://localhost:8000/v1", "", false)]
    [InlineData("OpenAICompatible", "localhost", "whisper", false)]
    [InlineData("Anthropic", "https://api.anthropic.com", "claude-opus-5-6", false)]
    public void The_installations_provider_needs_an_address_and_a_model(string provider, string endpoint, string model, bool valid)
    {
        var options = new AiSpeechOptions { Provider = provider, Endpoint = endpoint, Model = model };
        Assert.Equal(valid, new AiSpeechOptionsValidator().Validate(null, options).Succeeded);
        Assert.Equal(valid && provider != "None", options.ToProvider() is not null);
    }
}
