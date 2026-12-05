using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Foretop.Core.GameData;

/// <summary>Where a node of a ship model is, in metres (X toward the bow, Y up, Z to starboard), and the way it faces at rest:
/// degrees from the bow, positive toward starboard.</summary>
public readonly record struct NodePlace(double X, double Y, double Z, double Yaw);

/// <summary>The box around a hull model in metres: X of the stern and of the bow, and the beam.</summary>
public sealed record HullBox(double SternX, double BowX, double Beam);

/// <summary>
/// The skeleton nodes of the client's models, read from <c>content/assets.bin</c> (the "BWDB" prototype database that
/// holds what used to be the .model and .visual files). GameParams names a ship's mounts (HP_JGM_1 …) and gives the
/// sector each can train through, measured from the way the mount faces at rest; where the mount stands and which way
/// that is, only the hull model says. Layout as worked out by landaire/wows-toolkit (wowsunpack: models/assets_bin.rs,
/// models/visual.rs) and checked against builds 13533378 and 13699633; see docs/GAME_DATA.md. Any other magic,
/// version or record type is refused, so a changed format gives no places rather than wrong ones.
/// </summary>
public sealed class ModelNodes
{
    public const string FilePath = "content/assets.bin";

    private const uint Magic = 0x42574442, Version = 0x01010000;
    private const int Body = 0x10, VisualBlobIndex = 1, VisualRecordSize = 0x70;
    private static readonly uint VisualMagic = Murmur3("VisualPrototype");

    private readonly byte[] _d;
    private readonly long _buckets, _values, _visualRecords;
    private readonly uint _capacity;
    private readonly ulong _visualCount;
    /// <summary>The .visual files by the id of their folder, in the order of their names.</summary>
    private readonly Dictionary<ulong, List<ulong>> _visualsByFolder = [];

    private ModelNodes(byte[] data)
    {
        _d = data;
        if (data.Length < Body + 0x60 || U32(0) != Magic || U32(4) != Version)
            throw new InvalidDataException("assets.bin is not the prototype database this version of Foretop reads.");

        _capacity = U32(Body + 0x28);
        _buckets = Body + 0x28 + I64(Body + 0x30);
        _values = Body + 0x28 + I64(Body + 0x38);
        Need(_buckets, _capacity * 16L);
        Need(_values, _capacity * 4L);
        if (_capacity == 0) throw new InvalidDataException("assets.bin has no resource table.");

        var databases = U32(Body + 0x50);
        var table = Body + I64(Body + 0x58);
        Need(table, databases * 0x18L);
        if (databases <= VisualBlobIndex || U32(table + VisualBlobIndex * 0x18) != VisualMagic)
            throw new InvalidDataException("assets.bin lists its record types in another order than this version of Foretop reads.");
        var entry = table + VisualBlobIndex * 0x18;
        var blob = entry + I64(entry + 0x10);
        Need(blob, 16);
        _visualCount = U64(blob);
        _visualRecords = blob + 16;
        Need(_visualRecords, checked((long)_visualCount * VisualRecordSize));

        var paths = U32(Body + 0x40);
        var first = Body + 0x40 + I64(Body + 0x48);
        Need(first, paths * 32L);
        var found = new List<(ulong Folder, string Name, ulong Id)>();
        for (long i = 0, at = first; i < paths; i++, at += 32)
        {
            var size = (int)U32(at + 0x10);
            if (size < 8) continue; // ".visual" and its terminator
            var name = at + 0x10 + I64(at + 0x18);
            Need(name, size);
            var text = _d.AsSpan((int)name, size - 1);
            if (!text.EndsWith(".visual"u8)) continue;
            found.Add((U64(at + 8), Encoding.UTF8.GetString(text), U64(at)));
        }
        foreach (var g in found.GroupBy(f => f.Folder))
            _visualsByFolder[g.Key] = g.OrderBy(f => f.Name, StringComparer.Ordinal).Where(f => !f.Name.Contains("dead", StringComparison.OrdinalIgnoreCase))
                .Select(f => f.Id).ToList();
    }

    /// <summary>The database of a file's bytes. Throws <see cref="InvalidDataException"/> for anything it does not know.</summary>
    public static ModelNodes Parse(byte[] data)
    {
        try
        {
            return new ModelNodes(data);
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or IndexOutOfRangeException)
        {
            throw new InvalidDataException("assets.bin is damaged or has another layout than this version of Foretop reads.", ex);
        }
    }

    /// <summary>The database of the game's files, or null (with a warning) where it is missing or has a layout Foretop does not read.</summary>
    public static ModelNodes? TryOpen(GameFileSystem fs, Action<string>? warn = null)
    {
        try
        {
            if (!fs.Exists(FilePath))
            {
                warn?.Invoke($"{FilePath} is not in the game files: mounts are listed without their places.");
                return null;
            }
            return Parse(fs.Read(FilePath));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OutOfMemoryException)
        {
            warn?.Invoke($"{FilePath} could not be read ({ex.Message}): mounts are listed without their places.");
            return null;
        }
    }

    /// <summary>
    /// The places of the named nodes (GameParams mount keys) on the hull whose .model path is given: every part of
    /// the hull is a model of its own in the same folder, all in the ship's own space. A name no part has is left out.
    /// </summary>
    public Dictionary<string, NodePlace> Find(string hullModelPath, IEnumerable<string> names)
    {
        var result = new Dictionary<string, NodePlace>(StringComparer.Ordinal);
        var wanted = new Dictionary<uint, string>();
        foreach (var n in names) wanted[Murmur3(n)] = n;
        if (wanted.Count == 0) return result;
        foreach (var record in Visuals(hullModelPath))
        {
            var count = (int)U32(record);
            var ids = record + I64(record + 0x18);
            var matrices = record + I64(record + 0x20);
            var parents = record + I64(record + 0x28);
            if (count <= 0 || count > ushort.MaxValue || !Has(ids, count * 4L) || !Has(matrices, count * 64L) || !Has(parents, count * 2L)) continue;
            for (var i = 0; i < count; i++)
            {
                if (!wanted.TryGetValue(U32(ids + i * 4L), out var name)) continue;
                // A node's matrix is relative to its parent; a parent always has the lower index.
                var world = Matrix(matrices + i * 64L);
                var guard = 0;
                for (int p = U16(parents + i * 2L); p != 0xFFFF && p < count && guard++ < 64; p = U16(parents + p * 2L))
                    world *= Matrix(matrices + p * 64L);
                var m = ArmourGeometry.MetresPerUnit;
                result[name] = new NodePlace(world.M43 * m, world.M42 * m, world.M41 * m, Math.Atan2(world.M31, world.M33) * 180 / Math.PI);
            }
        }
        return result;
    }

    /// <summary>The box around the hull's parts, or null where the database has none of them.</summary>
    public HullBox? Box(string hullModelPath)
    {
        Vector3? min = null, max = null;
        foreach (var record in Visuals(hullModelPath))
        {
            var lo = new Vector3(F32(record + 0x40), F32(record + 0x44), F32(record + 0x48));
            var hi = new Vector3(F32(record + 0x50), F32(record + 0x54), F32(record + 0x58));
            if (!(hi.Z > lo.Z) || !(hi.X > lo.X)) continue; // a part without geometry
            min = min is { } a ? Vector3.Min(a, lo) : lo;
            max = max is { } b ? Vector3.Max(b, hi) : hi;
        }
        if (min is not { } mn || max is not { } mx) return null;
        var u = ArmourGeometry.MetresPerUnit;
        return new HullBox(mn.Z * u, mx.Z * u, (mx.X - mn.X) * u);
    }

    /// <summary>The records of the .visual files in the folder of a model.</summary>
    private IEnumerable<long> Visuals(string modelPath)
    {
        var path = modelPath.Replace('\\', '/');
        var slash = path.LastIndexOf('/');
        if (slash <= 0 || !_visualsByFolder.TryGetValue(CityHash64(Encoding.UTF8.GetBytes(path[..slash])), out var files)) yield break;
        foreach (var id in files)
            if (Record(id) is { } record) yield return record;
    }

    /// <summary>Where the record of a resource id is, if it is a visual.</summary>
    private long? Record(ulong id)
    {
        var slot = (long)(id % _capacity);
        for (var probes = 0; probes < _capacity; probes++, slot = (slot + 1) % _capacity)
        {
            var at = _buckets + slot * 16;
            var key = U64(at);
            if (key == 0 && U64(at + 8) == 0) return null; // an empty slot ends the search
            if (key != id) continue;
            var value = U32(_values + slot * 4);
            var index = value >> 8;
            return (value & 0xFF) == VisualBlobIndex * 4 && index < _visualCount ? _visualRecords + index * (long)VisualRecordSize : null;
        }
        return null;
    }

    private Matrix4x4 Matrix(long at)
    {
        Span<float> f = stackalloc float[16];
        for (var i = 0; i < 16; i++) f[i] = F32(at + i * 4);
        return new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
    }

    private bool Has(long at, long length) => at >= 0 && length >= 0 && at + length <= _d.Length;

    private void Need(long at, long length)
    {
        if (!Has(at, length)) throw new InvalidDataException("assets.bin ends before a table it names.");
    }

    private uint U32(long at) => BinaryPrimitives.ReadUInt32LittleEndian(_d.AsSpan(checked((int)at), 4));
    private ushort U16(long at) => BinaryPrimitives.ReadUInt16LittleEndian(_d.AsSpan(checked((int)at), 2));
    private ulong U64(long at) => BinaryPrimitives.ReadUInt64LittleEndian(_d.AsSpan(checked((int)at), 8));
    private long I64(long at) => BinaryPrimitives.ReadInt64LittleEndian(_d.AsSpan(checked((int)at), 8));
    private float F32(long at) => BinaryPrimitives.ReadSingleLittleEndian(_d.AsSpan(checked((int)at), 4));

    // ------------------------------------------------------------------ the two hashes the database is keyed by

    /// <summary>MurmurHash3 (x86, 32 bit, seed 0) of a name's UTF-8 bytes: the id of a node name and of a record type.</summary>
    public static uint Murmur3(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        const uint c1 = 0xcc9e2d51, c2 = 0x1b873593;
        uint h = 0;
        var blocks = data.Length / 4;
        for (var i = 0; i < blocks; i++)
        {
            var k = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i * 4, 4)) * c1;
            k = BitOperations.RotateLeft(k, 15) * c2;
            h = BitOperations.RotateLeft(h ^ k, 13) * 5 + 0xe6546b64;
        }
        uint tail = 0;
        var rest = data.Length & 3;
        var at = blocks * 4;
        if (rest == 3) tail ^= (uint)data[at + 2] << 16;
        if (rest >= 2) tail ^= (uint)data[at + 1] << 8;
        if (rest >= 1)
        {
            tail ^= data[at];
            tail *= c1;
            h ^= BitOperations.RotateLeft(tail, 15) * c2;
        }
        h ^= (uint)data.Length;
        h ^= h >> 16;
        h *= 0x85ebca6b;
        h ^= h >> 13;
        h *= 0xc2b2ae35;
        return h ^ (h >> 16);
    }

    private const ulong K0 = 0xc3a5c85c97cb3127, K1 = 0xb492b66fbe98f273, K2 = 0x9ae16a3b2f90404f;

    /// <summary>CityHash64 (version 1.1, without a seed) of a path's bytes: the id of a file or folder of the game.</summary>
    public static ulong CityHash64(ReadOnlySpan<byte> s)
    {
        unchecked
        {
            var n = (ulong)s.Length;
            if (n <= 16)
            {
                if (n >= 8)
                {
                    var mul = K2 + n * 2;
                    var a = F64(s, 0) + K2;
                    var b = F64(s, s.Length - 8);
                    return H16(Rotr(b, 37) * mul + a, (Rotr(a, 25) + b) * mul, mul);
                }
                if (n >= 4) return H16(n + ((ulong)F32(s, 0) << 3), F32(s, s.Length - 4), K2 + n * 2);
                if (n > 0)
                {
                    var y = s[0] + ((uint)s[s.Length >> 1] << 8);
                    var z = (uint)n + ((uint)s[^1] << 2);
                    return ShiftMix(y * K2 ^ z * K0) * K2;
                }
                return K2;
            }
            if (n <= 32)
            {
                var mul = K2 + n * 2;
                var a = F64(s, 0) * K1;
                var b = F64(s, 8);
                var c = F64(s, s.Length - 8) * mul;
                var d = F64(s, s.Length - 16) * K2;
                return H16(Rotr(a + b, 43) + Rotr(c, 30) + d, a + Rotr(b + K2, 18) + c, mul);
            }
            if (n <= 64)
            {
                var mul = K2 + n * 2;
                var a = F64(s, 0) * K2;
                var b = F64(s, 8);
                var c = F64(s, s.Length - 24);
                var d = F64(s, s.Length - 32);
                var e = F64(s, 16) * K2;
                var f = F64(s, 24) * 9;
                var g = F64(s, s.Length - 8);
                var h = F64(s, s.Length - 16) * mul;
                var u = Rotr(a + g, 43) + (Rotr(b, 30) + c) * 9;
                var v = ((a + g) ^ d) + f + 1;
                var w = BinaryPrimitives.ReverseEndianness((u + v) * mul) + h;
                var x = Rotr(e + f, 42) + c;
                var y = (BinaryPrimitives.ReverseEndianness((v + w) * mul) + g) * mul;
                var z = e + f + c;
                a = BinaryPrimitives.ReverseEndianness((x + z) * mul + y) + b;
                b = ShiftMix((z + a) * mul + d + h) * mul;
                return b + x;
            }
            {
                var x = F64(s, s.Length - 40);
                var y = F64(s, s.Length - 16) + F64(s, s.Length - 56);
                var z = H16(F64(s, s.Length - 48) + n, F64(s, s.Length - 24));
                var v = Weak(s, s.Length - 64, n, z);
                var w = Weak(s, s.Length - 32, y + K1, x);
                x = x * K1 + F64(s, 0);
                var left = (s.Length - 1) & ~63;
                var i = 0;
                do
                {
                    x = Rotr(x + y + v.Lo + F64(s, i + 8), 37) * K1;
                    y = Rotr(y + v.Hi + F64(s, i + 48), 42) * K1;
                    x ^= w.Hi;
                    y += v.Lo + F64(s, i + 40);
                    z = Rotr(z + w.Lo, 33) * K1;
                    v = Weak(s, i, v.Hi * K1, x + w.Lo);
                    w = Weak(s, i + 32, z + w.Hi, y + F64(s, i + 16));
                    (z, x) = (x, z);
                    i += 64;
                    left -= 64;
                } while (left != 0);
                return H16(H16(v.Lo, w.Lo) + ShiftMix(y) * K1 + z, H16(v.Hi, w.Hi) + x);
            }
        }
    }

    private static ulong F64(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt64LittleEndian(s.Slice(at, 8));
    private static uint F32(ReadOnlySpan<byte> s, int at) => BinaryPrimitives.ReadUInt32LittleEndian(s.Slice(at, 4));
    private static ulong Rotr(ulong x, int r) => BitOperations.RotateRight(x, r);
    private static ulong ShiftMix(ulong v) => v ^ (v >> 47);

    private static ulong H16(ulong u, ulong v, ulong mul = 0x9ddfea08eb382d69)
    {
        unchecked
        {
            var a = (u ^ v) * mul;
            a ^= a >> 47;
            var b = (v ^ a) * mul;
            b ^= b >> 47;
            return b * mul;
        }
    }

    private static (ulong Lo, ulong Hi) Weak(ReadOnlySpan<byte> s, int at, ulong a, ulong b)
    {
        unchecked
        {
            ulong w = F64(s, at), x = F64(s, at + 8), y = F64(s, at + 16), z = F64(s, at + 24);
            a += w;
            b = Rotr(b + a + z, 21);
            var c = a;
            a += x;
            a += y;
            b += Rotr(a, 44);
            return (a + z, b + c);
        }
    }
}
