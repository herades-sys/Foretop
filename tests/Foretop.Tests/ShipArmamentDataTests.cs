using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Foretop.Core.GameData;

namespace Foretop.Tests;

/// <summary>What the armament pages are drawn from: mounts with their sectors, anti-aircraft zones and the places of the mounts on the hull model.</summary>
public class ShipArmamentDataTests
{
    private static Dictionary<object, object?> Mount(string species, long barrels, double from, double to, params (double From, double To)[] dead) => new()
    {
        ["typeinfo"] = new Dictionary<object, object?> { ["species"] = species },
        ["numBarrels"] = barrels,
        ["horizSector"] = new List<object?> { from, to },
        ["deadZone"] = dead.Select(d => (object?)new List<object?> { d.From, d.To }).ToList(),
    };

    [Fact]
    public void Mounts_are_read_in_the_games_order_with_their_sectors()
    {
        var artillery = new Dictionary<object, object?>
        {
            ["HP_XGM_10"] = Mount("Main", 2, -150, 150),
            ["HP_XGM_2"] = Mount("Main", 3, -148, 148, (-25, 25)),
            ["HP_XGS_1"] = Mount("Secondary", 2, 0, 0),
            ["HP_XGM_1"] = Mount("Main", 3, 0, 0, (153, -153)),
            ["maxDist"] = 20000.0,
        };

        var mounts = ShipExtractor.ReadMounts(artillery, "Main");

        Assert.Equal(["HP_XGM_1", "HP_XGM_2", "HP_XGM_10"], mounts.Select(m => m.Id));
        Assert.Equal([3, 3, 2], mounts.Select(m => m.Barrels));
        Assert.Equal(360, mounts[0].Sweep);
        Assert.Equal(306, mounts[0].Arc);  // all round but for 27° to either side of straight behind
        Assert.Equal(296, mounts[1].Sweep);
        Assert.Equal(246, mounts[1].Arc);  // a superstructure in the middle of the sector
        Assert.Equal(300, mounts[2].Arc);
        Assert.All(mounts, m => Assert.Null(m.Yaw)); // places come from the hull model, not from GameParams
    }

    [Theory]
    [InlineData(-150, 150, 300)]
    [InlineData(210, 150, 300)]   // the same sector written through 0
    [InlineData(269, 76, 167)]
    [InlineData(0, 160, 160)]
    [InlineData(0, 0, 360)]
    [InlineData(150, -150, 60)]
    public void A_sectors_width_runs_through_zero_where_it_starts_at_the_greater_angle(double from, double to, double width)
    {
        Assert.Equal(width, SectorRange.Width(from, to));
    }

    private static Dictionary<object, object?> Aura(string type, double damage, double period, double hit, double min, double max, long inner = 0, long outer = 0, double bubble = 0) => new()
    {
        ["type"] = type, ["areaDamage"] = damage, ["areaDamagePeriod"] = period, ["hitChance"] = hit, ["minDistance"] = min, ["maxDistance"] = max,
        ["innerBubbleCount"] = inner, ["outerBubbleCount"] = outer, ["bubbleDamage"] = bubble,
    };

    [Fact]
    public void Anti_aircraft_auras_add_up_to_one_zone_per_band()
    {
        var airDefense = new Dictionary<object, object?>
        {
            ["AuraFar"] = Aura("far", 50, 0.5, 0.75, 100, 5800),
            ["AuraFar_Bubbles"] = Aura("far", 0, 0, 0, 3500, 5800, inner: 4, outer: 2, bubble: 230),
            ["AuraNear1"] = Aura("near", 100, 0.5, 0.85, 100, 2500),
            ["AuraNear2"] = Aura("near", 20, 0.5, 0.7, 100, 2000),
            ["HP_XGA_1"] = Mount("AAircraft", 2, 0, 0),
        };

        var aa = ShipExtractor.ReadAntiAir([null, airDefense])!;

        Assert.Equal(["far", "near"], aa.Zones.Select(z => z.Band)); // the longest reach first; no medium guns, no medium zone
        Assert.Equal(100, aa.Zones[0].Dps);
        Assert.Equal(0.75, aa.Zones[0].HitChance);
        Assert.Equal(5.8, aa.Zones[0].MaxRange, 3);
        Assert.Equal(240, aa.Zones[1].Dps);                 // both short-range auras
        Assert.Equal(0.85, aa.Zones[1].HitChance);          // of the stronger one
        Assert.Equal(2.5, aa.Zones[1].MaxRange, 3);
        Assert.Equal(6, aa.FlakClouds);
        Assert.Equal(1610, aa.FlakDamage);
        Assert.Equal(3.5, aa.FlakFrom!.Value, 3);
        Assert.Equal(5.8, aa.FlakTo!.Value, 3);
        Assert.Equal(240, aa.ShortDps);
        Assert.Equal(0, aa.MediumDps);
    }

    [Fact]
    public void A_ship_without_anti_aircraft_guns_has_no_anti_aircraft_data()
    {
        Assert.Null(ShipExtractor.ReadAntiAir([new Dictionary<object, object?> { ["HP_XGM_1"] = Mount("Main", 2, 0, 0) }]));
    }

    // ------------------------------------------------------------------ the model nodes of assets.bin

    [Theory]
    [InlineData("Scene Root", 0x10C30510u)]
    [InlineData("HP_JGM_1", 0x2804FCFAu)]
    [InlineData("Rotate_Y", 0xD8F6539Eu)]
    [InlineData("VisualPrototype", 0x480DC57Bu)]
    [InlineData("hello", 0x248BFA47u)]
    public void Node_names_hash_as_in_the_game(string name, uint id)
    {
        Assert.Equal(id, ModelNodes.Murmur3(name));
    }

    /// <summary>One value for every length branch of the hash: empty, up to 16, up to 32, up to 64 bytes and longer.</summary>
    [Theory]
    [InlineData("", 0x9AE16A3B2F90404Ful)]
    [InlineData("hello", 0xB48BE5A931380CE8ul)]
    [InlineData("content", 0xA33046442D8327FCul)]
    [InlineData("content/assets.bin", 0x347D97C6AE3239B8ul)]
    [InlineData("content/gameplay/japan/ship/battleship/JSB039_Yamato_1945", 0x8203B8341E7C8F0Cul)]
    [InlineData("content/gameplay/japan/ship/battleship/JSB039_Yamato_1945/JSB039_Yamato_1945.model", 0x8D68F9682F5094D8ul)]
    public void Paths_hash_as_in_the_game(string path, ulong id)
    {
        Assert.Equal(id, ModelNodes.CityHash64(Encoding.UTF8.GetBytes(path)));
    }

    private sealed record Node(string Name, int Parent, Matrix4x4 Local);

    private const string Folder = "content/gameplay/test/ship/TSB001_Test";

    /// <summary>
    /// A prototype database as the client's: a resource table, the paths, and the record types with the visuals second.
    /// Each visual is one file of <see cref="Folder"/> with its nodes and its box.
    /// </summary>
    private static byte[] Database(params (string File, Vector3 Min, Vector3 Max, Node[] Nodes)[] visuals)
    {
        const int body = 0x10, capacity = 7;
        var b = new byte[64 * 1024];
        var end = body + 0x60;
        int Take(int size)
        {
            var at = end;
            end += size;
            return at;
        }
        void U32(int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
        void U64(int at, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(at), v);
        void Ptr(int at, int target, int origin) => BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(at), target - origin);
        void F32(int at, float v) => BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(at), v);
        static ulong Id(string path) => ModelNodes.CityHash64(Encoding.UTF8.GetBytes(path));

        U32(0, 0x42574442);
        U32(4, 0x01010000);

        var buckets = Take(capacity * 16);
        var values = Take(capacity * 4);
        U32(body + 0x28, capacity);
        Ptr(body + 0x30, buckets, body + 0x28);
        Ptr(body + 0x38, values, body + 0x28);

        var paths = Take(visuals.Length * 32);
        U32(body + 0x40, (uint)visuals.Length);
        Ptr(body + 0x48, paths, body + 0x40);

        var table = Take(2 * 0x18);
        U32(body + 0x50, 2);
        Ptr(body + 0x58, table, body);
        U32(table, ModelNodes.Murmur3("MaterialPrototype"));
        var materials = Take(16);
        Ptr(table + 0x10, materials, table);
        U32(table + 0x18, ModelNodes.Murmur3("VisualPrototype"));
        var blob = Take(16 + visuals.Length * 0x70);
        Ptr(table + 0x18 + 0x10, blob, table + 0x18);
        U64(blob, (ulong)visuals.Length);
        U64(blob + 8, 16);

        for (var v = 0; v < visuals.Length; v++)
        {
            var (file, min, max, nodes) = visuals[v];
            var id = Id(Folder + "/" + file);

            var entry = paths + v * 32;
            var name = Encoding.UTF8.GetBytes(file);
            var text = Take(name.Length + 1);
            name.CopyTo(b, text);
            U64(entry, id);
            U64(entry + 8, Id(Folder));
            U32(entry + 0x10, (uint)name.Length + 1);
            Ptr(entry + 0x18, text, entry + 0x10);

            var slot = (int)(id % capacity);
            while (BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(buckets + slot * 16)) != 0) slot = (slot + 1) % capacity;
            U64(buckets + slot * 16, id);
            U32(buckets + slot * 16 + 12, 1);
            U32(values + slot * 4, 1 * 4 | (uint)v << 8);

            var record = blob + 16 + v * 0x70;
            var ids = Take(nodes.Length * 4);
            var matrices = Take(nodes.Length * 64);
            var parents = Take(nodes.Length * 2);
            U32(record, (uint)nodes.Length);
            Ptr(record + 0x18, ids, record);
            Ptr(record + 0x20, matrices, record);
            Ptr(record + 0x28, parents, record);
            float[] box = [min.X, min.Y, min.Z, 0, max.X, max.Y, max.Z];
            for (var i = 0; i < box.Length; i++) F32(record + 0x40 + i * 4, box[i]);
            for (var n = 0; n < nodes.Length; n++)
            {
                U32(ids + n * 4, ModelNodes.Murmur3(nodes[n].Name));
                BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(parents + n * 2), nodes[n].Parent < 0 ? (ushort)0xFFFF : (ushort)nodes[n].Parent);
                var m = nodes[n].Local;
                float[] cells = [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
                for (var i = 0; i < 16; i++) F32(matrices + n * 64 + i * 4, cells[i]);
            }
        }
        return b[..end];
    }

    private static Matrix4x4 At(float x, float y, float z, float yawDegrees = 0) =>
        Matrix4x4.CreateRotationY(yawDegrees * MathF.PI / 180) * Matrix4x4.CreateTranslation(x, y, z);

    private static byte[] TestShip() => Database(
        ("TSB001_Test_Bow.visual", new Vector3(-1, 0, 2), new Vector3(1, 1, 8),
        [
            new("Scene Root", -1, Matrix4x4.Identity),
            new("Deck", 0, At(0, 0.5f, 1)),
            new("HP_TGM_1", 1, At(0, 0.1f, 2)),              // on the centreline, facing the bow
            new("HP_TGM_2", 1, At(-0.4f, 0.1f, 1, -90)),     // a wing mount to port, facing out
        ]),
        ("TSB001_Test_Stern.visual", new Vector3(-1.2f, 0, -9), new Vector3(1.2f, 1, 2),
        [
            new("Scene Root", -1, Matrix4x4.Identity),
            new("HP_TGM_3", 0, At(0, 0.6f, -4, 180)),
        ]),
        ("TSB001_Test_Bow_dead.visual", new Vector3(-50, 0, -50), new Vector3(50, 1, 50),   // the wreck is not the ship
        [
            new("HP_TGM_1", -1, At(9, 9, 9, 45)),
        ]));

    [Fact]
    public void Mounts_get_their_places_from_the_parts_of_the_hull_model()
    {
        var nodes = ModelNodes.Parse(TestShip());

        var places = nodes.Find(Folder + "/TSB001_Test.model", ["HP_TGM_1", "HP_TGM_2", "HP_TGM_3", "HP_TGM_4"]);

        Assert.Equal(["HP_TGM_1", "HP_TGM_2", "HP_TGM_3"], places.Keys.Order());
        var one = places["HP_TGM_1"];   // 3 units ahead of the origin through its parent: 45 m
        Assert.Equal((45, 9, 0, 0), (Math.Round(one.X, 2), Math.Round(one.Y, 2), Math.Round(one.Z, 2), Math.Round(one.Yaw, 1)));
        var two = places["HP_TGM_2"];
        Assert.Equal((30, -6, -90), (Math.Round(two.X, 2), Math.Round(two.Z, 2), Math.Round(two.Yaw, 1)));
        var three = places["HP_TGM_3"];
        Assert.Equal((-60, 0, 180), (Math.Round(three.X, 2), Math.Round(three.Z, 2), Math.Abs(Math.Round(three.Yaw, 1))));
    }

    [Fact]
    public void The_hulls_box_spans_its_parts()
    {
        var box = ModelNodes.Parse(TestShip()).Box(Folder + "/TSB001_Test.model")!;

        Assert.Equal(-135, box.SternX, 2);
        Assert.Equal(120, box.BowX, 2);
        Assert.Equal(36, box.Beam, 2);
    }

    [Fact]
    public void A_model_the_database_does_not_hold_has_no_places_and_no_box()
    {
        var nodes = ModelNodes.Parse(TestShip());

        Assert.Empty(nodes.Find("content/gameplay/test/ship/TSB002_Other/TSB002_Other.model", ["HP_TGM_1"]));
        Assert.Null(nodes.Box("content/gameplay/test/ship/TSB002_Other/TSB002_Other.model"));
        Assert.Empty(nodes.Find("no folder", ["HP_TGM_1"]));
    }

    [Fact]
    public void A_database_of_another_layout_is_refused()
    {
        var other = TestShip();
        other[4] = 2; // another version
        Assert.Throws<InvalidDataException>(() => ModelNodes.Parse(other));

        var wrongOrder = TestShip();
        var table = 0x10 + (int)BinaryPrimitives.ReadInt64LittleEndian(wrongOrder.AsSpan(0x10 + 0x58));
        BinaryPrimitives.WriteUInt32LittleEndian(wrongOrder.AsSpan(table + 0x18), ModelNodes.Murmur3("ModelPrototype"));
        Assert.Throws<InvalidDataException>(() => ModelNodes.Parse(wrongOrder)); // the visuals are not where they were

        Assert.Throws<InvalidDataException>(() => ModelNodes.Parse(new byte[40]));
        Assert.Throws<InvalidDataException>(() => ModelNodes.Parse(TestShip()[..0x90])); // cut off inside its tables
    }
}
