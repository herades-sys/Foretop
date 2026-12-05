using System.Xml.Linq;

namespace Foretop.Core.Replays;

/// <summary>
/// A change to one part of an entity property (packet 0x23 of client 15.x): the server sends only the field or array
/// element that changed, addressed by a bit-packed path. Payload after the entity id: a slice flag (byte), the length of
/// the rest (uint32), then bits read from the high bit of each byte down. The path: a 1 bit and the property index, then
/// for every level a 1 bit and the field or element index; a 0 bit ends it, followed by the index of the field (or
/// element) that is set. Each index takes as many bits as the count it chooses from needs (12 properties: 4 bits, 2
/// elements: 1 bit). The new value follows at the next whole byte, encoded as everywhere else.
/// </summary>
/// <remarks>
/// Checked against a build 13533378 replay: the team scores (BattleLogic.state.missions.teamsScore) go from the 150 of
/// the start to the 1,000 of the winning team at the moment the battle result names it the winner, and the capture
/// progress of every point reaches 1 just before the point changes owner. Slices of arrays (a range of elements
/// replaced at once) are not decoded; such an update is reported as not applied.
/// </remarks>
public static class NestedProperty
{
    /// <summary>
    /// Applies a nested update to the decoded properties of an entity (<paramref name="values"/>, by property name).
    /// Returns the path of names and indices it changed (e.g. ["state", "missions", "teamsScore", 1, "score"]), or null
    /// when the update is a slice, addresses something not in <paramref name="values"/> or cannot be read.
    /// </summary>
    public static IReadOnlyList<object>? Apply(ReadOnlySpan<byte> payload, EntityDef def, EntityDefs defs, Dictionary<string, object?> values)
    {
        if (payload.Length < 5) return null;
        var isSlice = payload[0] != 0;
        var length = BitConverter.ToInt32(payload[1..]);
        if (isSlice || length < 1 || length > payload.Length - 5) return null;
        var data = payload.Slice(5, length);
        var bits = new BitReader(data);

        if (!bits.TryRead(1, out var first) || first != 1) return null;
        if (!bits.TryRead(BitsFor(def.Properties.Count), out var propIndex) || propIndex >= def.Properties.Count) return null;
        var prop = def.Properties[(int)propIndex];
        if (!values.TryGetValue(prop.Name, out var current) || current is null) return null;
        var path = new List<object> { prop.Name };
        var type = defs.Resolve(prop.Type);

        // Down the path while the next bit is 1.
        while (true)
        {
            if (!bits.TryRead(1, out var more)) return null;
            if (more == 0) break;
            if (!Step(ref current, ref type, ref bits, defs, path)) return null;
        }

        // The field or element that is set, and its new value at the next whole byte.
        switch (EntityDefs.Head(type))
        {
            case "FIXED_DICT" when current is Dictionary<string, object?> dict:
            {
                var fields = Fields(type);
                if (!bits.TryRead(BitsFor(fields.Count), out var f) || f >= fields.Count) return null;
                var reader = new BigWorldReader(data[bits.WholeBytes..], defs);
                var field = fields[(int)f];
                dict[field.Name.LocalName] = reader.Read(field.Element("Type")!);
                path.Add(field.Name.LocalName);
                return path;
            }
            case "ARRAY" or "TUPLE" when current is List<object?> list && type.Element("of") is { } of:
            {
                if (!bits.TryRead(BitsFor(list.Count), out var i) || i >= list.Count) return null;
                var reader = new BigWorldReader(data[bits.WholeBytes..], defs);
                list[(int)i] = reader.Read(of);
                path.Add((int)i);
                return path;
            }
            default:
                return null;
        }
    }

    private static bool Step(ref object? current, ref XElement type, ref BitReader bits, EntityDefs defs, List<object> path)
    {
        switch (EntityDefs.Head(type))
        {
            case "FIXED_DICT" when current is Dictionary<string, object?> dict:
            {
                var fields = Fields(type);
                if (!bits.TryRead(BitsFor(fields.Count), out var f) || f >= fields.Count) return false;
                var field = fields[(int)f];
                if (field.Element("Type") is not { } ft || !dict.TryGetValue(field.Name.LocalName, out current) || current is null) return false;
                type = defs.Resolve(ft);
                path.Add(field.Name.LocalName);
                return true;
            }
            case "ARRAY" or "TUPLE" when current is List<object?> list && type.Element("of") is { } of:
            {
                if (!bits.TryRead(BitsFor(list.Count), out var i) || i >= list.Count) return false;
                current = list[(int)i];
                if (current is null) return false;
                type = defs.Resolve(of);
                path.Add((int)i);
                return true;
            }
            default:
                return false;
        }
    }

    private static List<XElement> Fields(XElement type) => type.Element("Properties")?.Elements().ToList() ?? [];

    /// <summary>Bits for an index chosen from <paramref name="count"/> (0 for one, 1 for two, 4 for 9 to 16).</summary>
    internal static int BitsFor(int count)
    {
        var bits = 0;
        while (count > 1 << bits) bits++;
        return bits;
    }

    /// <summary>Reads bits from the high bit of each byte down.</summary>
    private ref struct BitReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _bit;

        /// <summary>The bytes the bits read so far began, counting a byte read in part as whole.</summary>
        public readonly int WholeBytes => (_bit + 7) / 8;

        public bool TryRead(int count, out uint value)
        {
            value = 0;
            if (count > 32 || _bit + count > _data.Length * 8) return false;
            for (var i = 0; i < count; i++, _bit++)
                value = (value << 1) | (uint)((_data[_bit >> 3] >> (7 - (_bit & 7))) & 1);
            return true;
        }
    }
}
