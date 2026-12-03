using System.Text;
using Foretop.Core.GameData;

namespace Foretop.Tests;

/// <summary>A damaged or crafted pickle ends as "cannot be read", without reserving memory for what is not there.</summary>
public class UnpicklerLimitsTests
{
    /// <summary>A stream that cannot tell its length, like the decompression stream GameParams is read from.</summary>
    private sealed class ForwardOnly(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data, writable: false);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static long AllocatedBy(Action action)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Theory]
    [InlineData(new byte[] { 0x42, 0xC7, 0xFF, 0xFF, 0x7F })]                                     // BINBYTES, 2 GB
    [InlineData(new byte[] { 0x54, 0xC7, 0xFF, 0xFF, 0x7F })]                                     // BINSTRING
    [InlineData(new byte[] { 0x58, 0xC7, 0xFF, 0xFF, 0x7F })]                                     // BINUNICODE
    [InlineData(new byte[] { 0x8B, 0xC7, 0xFF, 0xFF, 0x7F })]                                     // LONG4
    [InlineData(new byte[] { 0x42, 0xFF, 0xFF, 0xFF, 0xFF })]                                     // a negative length
    [InlineData(new byte[] { 0x8D, 0xC7, 0xFF, 0xFF, 0x7F, 0, 0, 0, 0 })]                         // BINUNICODE8
    [InlineData(new byte[] { 0x8E, 0xC7, 0xFF, 0xFF, 0x7F, 0, 0, 0, 0 })]                         // BINBYTES8
    [InlineData(new byte[] { 0x96, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x7F })]             // BYTEARRAY8, beyond any array
    [InlineData(new byte[] { 0x55, 0x10, 0x41 })]                                                 // SHORT_BINSTRING of 16 with 1 byte left
    public void A_length_beyond_the_data_is_refused_before_memory_is_reserved(byte[] pickle)
    {
        // Before, "a text of 2 GB follows" reserved the 2 GB first and failed on reading them.
        foreach (var open in new Func<Stream>[] { () => new MemoryStream(pickle), () => new ForwardOnly(pickle) })
        {
            Exception? failure = null;
            var allocated = AllocatedBy(() => failure = Record.Exception(() => Unpickler.Load(open(), UnpicklerLimits.ReplayPlayerList)));
            // Unreadable data, as for any other damaged file (a short value at the very end of a stream of unknown
            // length is the "ended too early" kind).
            Assert.True(failure is InvalidDataException or EndOfStreamException, failure?.ToString());
            Assert.True(allocated < 8 << 20, $"{allocated:N0} bytes allocated for a {pickle.Length}-byte pickle");
        }
        Assert.IsType<InvalidDataException>(Record.Exception(() => Unpickler.Load(pickle)));
    }

    [Fact]
    public void A_long_value_from_a_stream_of_unknown_length_is_still_read()
    {
        // 3 MB of text, more than is read in one piece.
        var text = new string('x', 3 << 20);
        byte[] pickle = [0x58, .. BitConverter.GetBytes(text.Length), .. Encoding.ASCII.GetBytes(text), (byte)'.'];
        Assert.Equal(text, Unpickler.Load(new ForwardOnly(pickle)));
        Assert.Equal(text, Unpickler.Load(pickle));
    }

    [Fact]
    public void Too_many_values_too_deep_nesting_and_too_large_a_memo_are_refused()
    {
        var limits = new UnpicklerLimits(MaxValues: 1000, MaxDepth: 100, MaxMemo: 50);

        // 2000 values, never more than one waiting: NONE POP, again and again.
        var many = Enumerable.Repeat(new byte[] { (byte)'N', (byte)'0' }, 2000).SelectMany(b => b).ToArray();
        Assert.Contains("values", Assert.Throws<InvalidDataException>(() => Unpickler.Load(many, limits)).Message);

        // 200 lists opened inside each other, and 200 MARKs.
        Assert.Contains("deep", Assert.Throws<InvalidDataException>(() => Unpickler.Load(Enumerable.Repeat((byte)']', 200).ToArray(), limits)).Message);
        Assert.Contains("deep", Assert.Throws<InvalidDataException>(() => Unpickler.Load(Enumerable.Repeat((byte)'(', 200).ToArray(), limits)).Message);

        // One value remembered 200 times (MEMOIZE).
        byte[] memo = [(byte)'N', .. Enumerable.Repeat((byte)0x94, 200)];
        Assert.Contains("remembers", Assert.Throws<InvalidDataException>(() => Unpickler.Load(memo, limits)).Message);

        // Within the limits the same shapes load.
        byte[] ok = [.. Enumerable.Repeat((byte)']', 50), .. Enumerable.Repeat((byte)'a', 49), (byte)'.'];
        Assert.IsType<List<object?>>(Unpickler.Load(ok, limits));
    }

    [Fact]
    public void A_crafted_pickle_of_a_megabyte_stays_within_the_replay_limits()
    {
        // One byte per empty dict: a megabyte of them was about 100 MB of objects.
        var dicts = Enumerable.Repeat((byte)'}', 1 << 20).ToArray();
        Exception? failure = null;
        var allocated = AllocatedBy(() => failure = Record.Exception(() => Unpickler.Load(dicts, UnpicklerLimits.ReplayPlayerList)));
        Assert.IsType<InvalidDataException>(failure);
        Assert.True(allocated < 16 << 20, $"{allocated:N0} bytes allocated");
    }

    [Fact]
    public void A_player_list_far_larger_than_a_real_one_still_loads_within_the_replay_limits()
    {
        // 100 players with 100 (key, value) pairs each, in the shape of the game's list; a real battle has 24 players
        // with about 50 pairs, 5,253 values in all. This one has over 30,000.
        var sb = new StringBuilder("(l");
        for (var player = 0; player < 100; player++)
        {
            sb.Append("(l");
            for (var key = 0; key < 100; key++) sb.Append("(I").Append(key).Append("\nS'value ").Append(player).Append("'\nta");
            sb.Append('a');
        }
        sb.Append('.');

        var list = Assert.IsType<List<object?>>(Unpickler.Load(Encoding.ASCII.GetBytes(sb.ToString()), UnpicklerLimits.ReplayPlayerList));

        Assert.Equal(100, list.Count);
        Assert.Equal(100, Assert.IsType<List<object?>>(list[99]).Count);
    }
}
