using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Foretop.Core.GameData;
using Foretop.Core.Replays;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Parameters;

namespace Foretop.Tests;

public class ReplayTests
{
    // ------------------------------------------------------------------ fixtures

    private const string Alias = """
        <root>
          <ENTITY_ID>INT32</ENTITY_ID>
          <TEAM_ID>INT8</TEAM_ID>
          <PLAYER_ID>INT32</PLAYER_ID>
          <MAYBE>FIXED_DICT <Properties><a><Type>UINT8</Type></a></Properties> <AllowNone>true</AllowNone></MAYBE>
        </root>
        """;

    private static EntityDefs Defs() => EntityDefs.FromFiles(new Dictionary<string, string>
    {
        ["scripts/entities.xml"] = "<root><ClientServerEntities><Avatar/><Vehicle/></ClientServerEntities></root>",
        ["scripts/entity_defs/alias.xml"] = Alias,
        ["scripts/entity_defs/Avatar.def"] = """
            <root>
              <Implements><Interface>Chat</Interface></Implements>
              <ClientMethods>
                <onArenaStateReceived><Args>
                  <arenaUniqueId>INT64</arenaUniqueId><teamBuildTypeId>INT8</teamBuildTypeId>
                  <preBattlesInfo>BLOB</preBattlesInfo><playersStates>BLOB</playersStates>
                </Args></onArenaStateReceived>
                <receiveVehicleDeath><Arg>ENTITY_ID</Arg><Arg>ENTITY_ID</Arg><Arg>UINT32</Arg></receiveVehicleDeath>
                <onPing><Arg>UINT8</Arg></onPing>
              </ClientMethods>
            </root>
            """,
        ["scripts/entity_defs/interfaces/Chat.def"] = """
            <root><ClientMethods><onChatMessage><Arg>PLAYER_ID</Arg><Arg>STRING</Arg><Arg>STRING</Arg><Arg>STRING</Arg></onChatMessage><onTick><Arg>UINT32</Arg><Arg>UINT32</Arg><Arg>UINT32</Arg></onTick></ClientMethods></root>
            """,
        ["scripts/entity_defs/Vehicle.def"] = """
            <root>
              <Implements><Interface>Engine</Interface></Implements>
              <Properties>
                <health><Type>FLOAT32</Type><Flags>ALL_CLIENTS</Flags></health>
                <serverOnly><Type>UINT8</Type><Flags>CELL_PRIVATE</Flags></serverOnly>
                <teamId><Type>TEAM_ID</Type><Flags>ALL_CLIENTS</Flags></teamId>
                <maxHealth><Type>FLOAT32</Type><Flags>ALL_CLIENTS</Flags></maxHealth>
              </Properties>
            </root>
            """,
        ["scripts/entity_defs/interfaces/Engine.def"] = """
            <root><Properties><enginePower><Type>FLOAT32</Type><Flags>ALL_CLIENTS</Flags></enginePower></Properties></root>
            """,
    });

    // ------------------------------------------------------------------ definitions

    [Fact]
    public void Indices_follow_size_then_interfaces_before_own_definitions()
    {
        var defs = Defs();
        var vehicle = defs.Entity("Vehicle")!;
        // Size 1 first (teamId); then the 4-byte ones, the interface's enginePower before Vehicle's own; server-only skipped.
        Assert.Equal(["teamId", "enginePower", "health", "maxHealth"], vehicle.Properties.Select(p => p.Name));

        var avatar = defs.Entity("Avatar")!;
        Assert.Equal(["onPing", "onTick", "receiveVehicleDeath", "onChatMessage", "onArenaStateReceived"], avatar.ClientMethods.Select(m => m.Name));
        Assert.Equal(EntityDefs.Variable, avatar.ClientMethods[avatar.MethodIndex("onArenaStateReceived")].Size);
        Assert.Equal("Vehicle", defs.TypeName(2)); // type ids are 1-based
        Assert.Null(defs.TypeName(0));
    }

    [Fact]
    public void Values_decode_with_packed_lengths_and_nullable_dicts()
    {
        var defs = Defs();
        var data = new List<byte> { 0xFF, 3, 1, 0 }; // 24-bit length 259
        data.AddRange(Enumerable.Repeat((byte)'x', 259));
        data.Add(0);                                // MAYBE: None
        data.AddRange([1, 42]);                     // MAYBE: { a = 42 }
        var r = new BigWorldReader(data.ToArray(), defs);

        Assert.Equal(259, ((string)r.Read(XElement.Parse("<t>STRING</t>"))!).Length);
        Assert.Null(r.Read(XElement.Parse("<t>MAYBE</t>")));
        var d = (Dictionary<string, object?>)r.Read(XElement.Parse("<t>MAYBE</t>"))!;
        Assert.Equal(42L, d["a"]);
        Assert.Equal(0, r.Remaining);
    }

    // ------------------------------------------------------------------ file and packets

    private static readonly byte[] Key = [0x29, 0xB7, 0xC9, 0x09, 0x38, 0x3F, 0x84, 0x88, 0xFA, 0x98, 0xEC, 0x4E, 0x13, 0x19, 0x79, 0xFB];

    /// <summary>The inverse of the game's scheme: zlib, then Blowfish with each block XOR-ed with the previous plain block.</summary>
    private static byte[] BuildReplay(string arenaJson, byte[] packets, string block2 = "549692505.123")
    {
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(packets);
        var plain = z.ToArray();
        Array.Resize(ref plain, (plain.Length + 7) / 8 * 8);
        var bf = new BlowfishEngine();
        bf.Init(true, new KeyParameter(Key));
        var enc = new byte[plain.Length];
        var block = new byte[8];
        for (var i = 0; i < plain.Length; i += 8)
        {
            for (var k = 0; k < 8; k++) block[k] = (byte)(plain[i + k] ^ (i > 0 ? plain[i - 8 + k] : 0));
            bf.ProcessBlock(block, 0, enc, i);
        }
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(ReplayFile.Magic);
        var blocks = new[] { arenaJson, "", block2 };
        w.Write(blocks.Length);
        foreach (var b in blocks) { var bytes = Encoding.UTF8.GetBytes(b); w.Write(bytes.Length); w.Write(bytes); }
        w.Write(packets.Length);
        w.Write(enc.Length);
        w.Write(enc);
        return ms.ToArray();
    }

    private sealed class Packets
    {
        private readonly MemoryStream _ms = new();
        private readonly BinaryWriter _w;
        public Packets() => _w = new BinaryWriter(_ms);

        public Packets Add(uint type, float t, Action<BinaryWriter> body)
        {
            var b = new MemoryStream();
            body(new BinaryWriter(b));
            _w.Write((int)b.Length);
            _w.Write(type);
            _w.Write(t);
            _w.Write(b.ToArray());
            return this;
        }

        public byte[] Bytes => _ms.ToArray();
    }

    private static void Vec(BinaryWriter w, float x, float y, float z) { w.Write(x); w.Write(y); w.Write(z); }

    [Fact]
    public void Replay_file_round_trips()
    {
        var packets = Enumerable.Range(0, 1000).Select(i => (byte)(i * 7)).ToArray();
        var file = ReplayFile.Parse(BuildReplay("{\"x\":1}", packets));
        Assert.Equal("{\"x\":1}", file.ArenaJson);
        Assert.Equal(packets, file.Packets);
        Assert.Throws<InvalidDataException>(() => ReplayFile.Parse([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]));
    }

    [Fact]
    public void Parser_builds_tracks_health_kills_chat_and_links_players()
    {
        var defs = Defs();
        var avatar = defs.Entity("Avatar")!;
        var vehicle = defs.Entity("Vehicle")!;
        const int me = 1001, foe = 1003, avatarId = 1000;
        // Pickled player list (protocol 0): [[(1, 'Bob'), (2, 1001), (3, 549692505), (4, 900001)], [(1, 'Eve'), (2, 1003), (3, 7), (4, 900002)]]
        // Key 4 is the id chat lines name as sender.
        var pickle = Encoding.ASCII.GetBytes(
            "(l(l(I1\nS'Bob'\nta(I2\nI1001\nta(I3\nI549692505\nta(I4\nI900001\ntaa(l(I1\nS'Eve'\nta(I2\nI1003\nta(I3\nI7\nta(I4\nI900002\ntaa.");
        void Chat(BinaryWriter w, int sender, string channel, string text)
        {
            var args = new MemoryStream();
            var a = new BinaryWriter(args);
            a.Write(sender);
            foreach (var str in new[] { channel, text, "" }) { var b = Encoding.UTF8.GetBytes(str); a.Write((byte)b.Length); a.Write(b); }
            w.Write(avatarId); w.Write(avatar.MethodIndex("onChatMessage")); w.Write((int)args.Length); w.Write(args.ToArray());
        }

        var p = new Packets()
            .Add(0x00, 0, w => { w.Write(avatarId); w.Write((short)1); })
            .Add(0x08, 0.1f, w =>
            {
                var args = new MemoryStream();
                var a = new BinaryWriter(args);
                a.Write(42L); a.Write((byte)0); a.Write((byte)0); a.Write((byte)pickle.Length); a.Write(pickle);
                w.Write(avatarId); w.Write(avatar.MethodIndex("onArenaStateReceived")); w.Write((int)args.Length); w.Write(args.ToArray());
            });
        foreach (var (id, team) in new[] { (me, 0), (foe, 1) })
            p.Add(0x05, 1, w =>
            {
                w.Write(id); w.Write((short)2); w.Write(0); w.Write(0); Vec(w, 0, 0, 0); Vec(w, 0, 0, 0);
                var st = new MemoryStream();
                var s = new BinaryWriter(st);
                s.Write((byte)2);
                s.Write((byte)vehicle.PropertyIndex("teamId")); s.Write((sbyte)team);
                s.Write((byte)vehicle.PropertyIndex("maxHealth")); s.Write(50_000f);
                w.Write((int)st.Length); w.Write(st.ToArray());
            });
        p.Add(0x2C, 2, w => { w.Write(me); w.Write(0); Vec(w, 10, 0, 20); w.Write(1.5f); w.Write(0f); w.Write(0f); })
         .Add(0x0A, 2, w => { w.Write(foe); w.Write(0); Vec(w, -100, 0, 50); Vec(w, 0, 0, 0); w.Write(0.5f); w.Write(0f); w.Write(0f); w.Write((byte)0); })
         .Add(0x07, 3, w => { w.Write(foe); w.Write(vehicle.PropertyIndex("health")); w.Write(4); w.Write(12_345f); })
         .Add(0x08, 4, w => { w.Write(avatarId); w.Write(avatar.MethodIndex("receiveVehicleDeath")); w.Write(12); w.Write(foe); w.Write(me); w.Write(17); })
         .Add(0x08, 4.5f, w => Chat(w, 900002, "battle_common", "gl hf"))
         .Add(0x08, 6, w => Chat(w, 900001, "battle_team", "wp"))
         .Add(0x04, 5, w => w.Write(foe))
         .Add(0x0A, 9, w => { w.Write(me); w.Write(0); Vec(w, 11, 0, 21); Vec(w, 0, 0, 0); w.Write(1.5f); w.Write(0f); w.Write(0f); w.Write((byte)0); });

        const string arena = """
            {"mapName":"spaces/28_naval_mission","mapDisplayName":"28_naval_mission","playerName":"Bob","playerVehicle":"X",
             "matchGroup":"pvp","scenario":"domination","dateTime":"15.11.2026 00:52:51",
             "vehicles":[{"name":"Bob","shipId":11,"relation":0,"id":5},{"name":"Eve","shipId":22,"relation":2,"id":6}]}
            """;
        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay(arena, p.Bytes)), defs);

        Assert.Empty(data.Warnings);
        var bob = data.Players.Single(x => x.Name == "Bob");
        var eve = data.Players.Single(x => x.Name == "Eve");
        Assert.Equal(me, bob.VehicleId);
        Assert.Equal(foe, eve.VehicleId);
        Assert.Equal(549692505, bob.AccountId); // found through header block 2
        Assert.Equal(0, data.SelfTeam);
        Assert.Equal(2, data.Tracks[me].Count);
        Assert.Equal(-100, data.Tracks[foe][0].X);
        Assert.Equal(12_345f, data.Health[foe].Last().Value);
        Assert.Equal(50_000f, data.MaxHealth[foe]);
        var death = Assert.Single(data.Deaths);
        Assert.Equal((foe, me, 4f), (death.Victim, death.Killer, death.T));
        Assert.Equal(new Visibility(1, 5), Assert.Single(data.Seen[foe]));
        Assert.Equal(new Visibility(0, 9), Assert.Single(data.Seen[me])); // own ship: whole replay
        Assert.Equal(9, data.Duration);
        Assert.Equal(new DateTime(2026, 11, 15, 0, 52, 51), data.StartedAt);

        Assert.Equal(2, data.Chat.Count);
        Assert.Equal((4.5f, "Eve", false, "gl hf"), (data.Chat[0].T, data.Chat[0].Sender?.Name, data.Chat[0].IsTeam, data.Chat[0].Text));
        Assert.Equal(("Bob", true, "wp"), (data.Chat[1].Sender?.Name, data.Chat[1].IsTeam, data.Chat[1].Text));
        Assert.Equal(900002, eve.AvatarId);
    }

    [Theory]
    [InlineData("{\"clientVersionFromExe\":\"15,10,0,13533378\"}", "13533378")]
    [InlineData("{\"clientVersionFromExe\":\"15, 9, 0, 13357625\"}", "13357625")]
    [InlineData("{\"clientVersionFromExe\":\"\"}", null)]
    [InlineData("{\"clientVersionFromExe\":\"15,10,0,beta\"}", null)]
    [InlineData("{\"x\":1}", null)]
    [InlineData("[1,2]", null)]
    [InlineData("not json", null)]
    public void Client_build_comes_from_the_header(string arena, string? build) =>
        Assert.Equal(build, ReplayFile.Parse(BuildReplay(arena, [1, 2, 3])).ClientBuild);

    [Fact]
    public void A_version_note_comes_first_and_repeated_warnings_are_reported_once()
    {
        // Two cut-off packets cannot happen (parsing stops at the first), so repeat a player-list failure instead:
        // two arena-state calls whose blobs are not pickles.
        var defs = Defs();
        var avatar = defs.Entity("Avatar")!;
        const int avatarId = 900001;
        var p = new Packets()
            .Add(0x00, 0, w => { w.Write(avatarId); w.Write((short)0); })
            .Add(0x08, 1, w => ArenaState(w, avatar, avatarId))
            .Add(0x08, 2, w => ArenaState(w, avatar, avatarId));
        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", p.Bytes)), defs, "older version");
        Assert.Equal("older version", data.Warnings[0]);
        Assert.Single(data.Warnings, w => w.Contains("player list"));   // raised twice, reported once
        Assert.Equal(data.Warnings.Count, data.Warnings.Distinct().Count());
    }

    [Fact]
    public void A_huge_packet_size_is_a_cut_off_packet_not_a_crash()
    {
        // size + offset would overflow int and pass a "body + size > length" check.
        var p = new Packets().Add(0x00, 0, w => { w.Write(900001); w.Write((short)0); });
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(p.Bytes);
        w.Write(int.MaxValue - 4); w.Write(0x08u); w.Write(1f);
        w.Write(new byte[16]);

        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", ms.ToArray())), Defs());

        Assert.Contains(data.Warnings, x => x.Contains("cut-off packet"));
    }

    [Fact]
    public void Decoding_stops_when_nobody_waits_for_the_replay_any_more()
    {
        // A long (or crafted) replay was decoded to its end even after another one had been opened.
        var p = new Packets().Add(0x00, 0, w => { w.Write(900001); w.Write((short)0); });
        for (var i = 0; i < 10_000; i++) p.Add(0x7F, i, w => w.Write(0)); // a type the decoder skips
        var file = ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", p.Bytes));
        using var givenUp = new CancellationTokenSource();
        givenUp.Cancel();

        Assert.Throws<OperationCanceledException>(() => ReplayParser.Parse(file, Defs(), ct: givenUp.Token));
        Assert.Equal(9999, ReplayParser.Parse(file, Defs(), ct: CancellationToken.None).Duration); // unchanged without it
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void Track_points_that_are_not_numbers_are_left_out(float bad)
    {
        // A damaged file: the heading or a coordinate of a position is NaN or infinite. Such a point froze the minimap
        // player, which turned the heading a full circle at a time until it was in range.
        const int ship = 1001;
        static void Position(BinaryWriter w, float x, float z, float yaw)
        {
            w.Write(ship); w.Write(0); Vec(w, x, 0, z); Vec(w, 0, 0, 0); w.Write(yaw); w.Write(0f); w.Write(0f); w.Write((byte)0);
        }
        var p = new Packets()
            .Add(0x00, 0, w => { w.Write(900001); w.Write((short)0); })
            .Add(0x0A, 1, w => Position(w, 10, 20, 0.5f))
            .Add(0x0A, 2, w => Position(w, 11, 21, bad))
            .Add(0x0A, 3, w => Position(w, bad, 22, 0.5f))
            .Add(0x0A, 4, w => Position(w, 12, bad, 0.5f))
            .Add(0x2C, 5, w => { w.Write(ship); w.Write(0); Vec(w, 13, 0, 23); w.Write(bad); w.Write(0f); w.Write(0f); })
            .Add(0x0A, bad, w => Position(w, 14, 24, 0.5f))
            .Add(0x0A, 6, w => Position(w, 15, 25, 0.6f));

        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", p.Bytes)), Defs());

        Assert.Equal([1f, 6f], data.Tracks[ship].Select(x => x.T));
        Assert.Equal(6, data.Duration);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("{\"x\":1}")]
    [InlineData("null")]
    public void A_player_name_that_is_not_text_does_not_break_the_player_list(string playerName)
    {
        var defs = Defs();
        var avatar = defs.Entity("Avatar")!;
        const int avatarId = 1000;
        var pickle = Encoding.ASCII.GetBytes("(l(l(I1\nS'Bob'\nta(I2\nI1001\ntaa.");
        var p = new Packets()
            .Add(0x00, 0, w => { w.Write(avatarId); w.Write((short)1); })
            .Add(0x08, 0.1f, w =>
            {
                var args = new MemoryStream();
                var a = new BinaryWriter(args);
                a.Write(42L); a.Write((byte)0); a.Write((byte)0); a.Write((byte)pickle.Length); a.Write(pickle);
                w.Write(avatarId); w.Write(avatar.MethodIndex("onArenaStateReceived")); w.Write((int)args.Length); w.Write(args.ToArray());
            });
        var arena = "{\"mapName\":\"spaces/x\",\"playerName\":" + playerName + ",\"vehicles\":[{\"name\":\"Bob\",\"shipId\":11,\"relation\":0}]}";

        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay(arena, p.Bytes)), defs);

        Assert.Equal("Bob", Assert.Single(data.Players).Name);
    }

    /// <summary>An onArenaStateReceived call whose player list is <paramref name="list"/> (any length up to 16 MB).</summary>
    private static void PlayerList(BinaryWriter w, EntityDef avatar, int avatarId, byte[] list)
    {
        var args = new MemoryStream();
        var a = new BinaryWriter(args);
        a.Write(42L); a.Write((byte)0); a.Write((byte)0);
        if (list.Length < 0xFF) a.Write((byte)list.Length);
        else { a.Write((byte)0xFF); a.Write((ushort)(list.Length & 0xFFFF)); a.Write((byte)(list.Length >> 16)); }
        a.Write(list);
        w.Write(avatarId); w.Write(avatar.MethodIndex("onArenaStateReceived")); w.Write((int)args.Length); w.Write(args.ToArray());
    }

    private const string BobArena = "{\"mapName\":\"spaces/x\",\"playerName\":\"Bob\",\"vehicles\":[{\"name\":\"Bob\",\"shipId\":11,\"relation\":0}]}";

    [Fact]
    public void A_player_list_that_claims_two_gigabytes_is_an_unreadable_list_not_two_gigabytes_of_memory()
    {
        // Five bytes: "a text of 2,147,483,591 bytes follows". Before, each such list reserved that much before failing.
        var defs = Defs();
        var avatar = defs.Entity("Avatar")!;
        const int avatarId = 1000;
        var p = new Packets().Add(0x00, 0, w => { w.Write(avatarId); w.Write((short)1); });
        for (var i = 0; i < 3; i++) p.Add(0x08, 0.1f, w => PlayerList(w, avatar, avatarId, [0x42, 0xC7, 0xFF, 0xFF, 0x7F]));
        var file = ReplayFile.Parse(BuildReplay(BobArena, p.Bytes));

        var before = GC.GetAllocatedBytesForCurrentThread();
        var data = ReplayParser.Parse(file, defs);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains("The player list in the replay could not be read.", data.Warnings);
        Assert.Equal("Bob", Assert.Single(data.Players).Name); // the roster of the header is still shown
        Assert.True(allocated < 64 << 20, $"{allocated:N0} bytes allocated");
    }

    [Fact]
    public void Player_lists_beyond_what_a_battle_holds_are_left_out()
    {
        // A megabyte per list, eight lists: a real battle has 36 KB of them in all. Four megabytes are kept.
        var defs = Defs();
        var avatar = defs.Entity("Avatar")!;
        const int avatarId = 1000;
        var list = new byte[1 << 20];
        var p = new Packets().Add(0x00, 0, w => { w.Write(avatarId); w.Write((short)1); });
        for (var i = 0; i < 8; i++) p.Add(0x08, 0.1f, w => PlayerList(w, avatar, avatarId, list));

        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay(BobArena, p.Bytes)), defs);

        Assert.Contains(data.Warnings, w => w.StartsWith("4 packet(s) not decoded") && w.Contains("more player lists than a real battle has"));
        Assert.Equal("Bob", Assert.Single(data.Players).Name);
    }

    private static void ArenaState(BinaryWriter w, EntityDef avatar, int avatarId)
    {
        var garbage = new byte[] { 0xFF, 0xFE, 0x00, 0x13 };
        var args = new MemoryStream();
        var a = new BinaryWriter(args);
        a.Write(42L); a.Write((byte)0); a.Write((byte)0); a.Write((byte)garbage.Length); a.Write(garbage);
        w.Write(avatarId); w.Write(avatar.MethodIndex("onArenaStateReceived")); w.Write((int)args.Length); w.Write(args.ToArray());
    }

    /// <summary>A smallest valid game index (ISFP): one file "a.txt" in package "p.pkg".</summary>
    internal static byte[] MinimalIndex()
    {
        var b = new byte[0xE0];
        void U32(int at, uint v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        void U64(int at, ulong v) => BitConverter.TryWriteBytes(b.AsSpan(at), v);
        U32(0, 0x50465349); U32(4, 0x02000000);
        U32(0x10, 1); U32(0x14, 1); U32(0x18, 1);          // one resource, one file, one volume
        U64(0x20, 0x38 - 0x10); U64(0x28, 0x58 - 0x10); U64(0x30, 0x88 - 0x10);
        U64(0x38 + 8, 0xC0 - 0x38); U64(0x38 + 16, 11); U64(0x38 + 24, 0xDBB1A1D1B108B927); // resource: name, id, root parent
        U64(0x58, 11); U64(0x58 + 8, 22);                  // file: resource id, volume id
        U64(0x88 + 8, 0xD0 - 0x88); U64(0x88 + 16, 22);    // volume: name, id
        Encoding.ASCII.GetBytes("a.txt").CopyTo(b, 0xC0);
        Encoding.ASCII.GetBytes("p.pkg").CopyTo(b, 0xD0);
        return b;
    }

    /// <summary>A game folder with the given builds; "cut" builds have an index the updater has not finished writing.</summary>
    internal static string FakeGame(params (string Build, bool Complete)[] builds)
    {
        var root = Path.Combine(Path.GetTempPath(), "foretop-tests", "game-" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var (build, complete) in builds)
        {
            var idx = Path.Combine(root, "bin", build, "idx");
            Directory.CreateDirectory(idx);
            File.WriteAllBytes(Path.Combine(idx, "x.idx"), complete ? MinimalIndex() : MinimalIndex()[..0x30]);
        }
        Directory.CreateDirectory(Path.Combine(root, "replays"));
        return root;
    }

    [Fact]
    public void A_build_still_being_installed_falls_back_to_the_previous_one_and_says_so()
    {
        var fs = GameFileSystem.Open(FakeGame(("100", true), ("200", false)));
        Assert.Equal("100", fs.Build);
        Assert.Equal("200", fs.NewestOnDisk);
        Assert.True(fs.IsFallback);
        Assert.True(fs.Exists("a.txt"));
        Assert.False(GameFileSystem.Open(FakeGame(("100", true))).IsFallback);
    }

    [Theory]
    [InlineData(false)] // the index of the only build is cut short (the game is updating)
    [InlineData(true)]  // the index reads, but the message definitions are not in it
    public async Task Unreadable_game_files_stop_the_replay_facts_run_without_marking_the_battle(bool indexReads)
    {
        // Before, the battle was marked "the replay could not be read" for good, and so was every other waiting battle.
        var root = FakeGame(("200", indexReads));
        const string arena = """
            {"matchGroup":"pvp","mapDisplayName":"45_Zigzag","playerName":"Me","dateTime":"15.11.2026 00:52:51",
             "vehicles":[{"shipId":1,"relation":0,"id":1,"name":"Me"}]}
            """;
        var packets = new Packets().Add(0x00, 0, w => { w.Write(900001); w.Write((short)0); });
        File.WriteAllBytes(Path.Combine(root, "replays", "20261115_005251_a.wowsreplay"), BuildReplay(arena, packets.Bytes));
        Assert.True(Core.Game.ArenaInfoParser.TryParse(arena, out var info, out _));

        var db = new Core.Data.Database(Path.Combine(Path.GetTempPath(), "foretop-tests", Guid.NewGuid() + ".db"));
        var store = new Core.Stats.BattleResultStore(db);
        var now = DateTimeOffset.UtcNow;
        store.Upsert(new Core.Stats.BattleResult(info!.BattleKey, Core.Api.Region.Eu, 549692505, "pvp", 1, now.AddMinutes(-30), now.AddMinutes(-10),
            Core.Stats.ResultStatus.Ok, null, new Core.Stats.StatTotals(1, 1, 0, 0, 1000, 100, 0, 1, 0), now));
        var library = new ReplayLibrary(() => root, new ShipDataStore(Path.Combine(root, "data"), () => root));
        var enricher = new Core.Personal.PersonalEnricher(store, library, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        var changed = false;
        enricher.Changed += () => changed = true;

        await enricher.RunAsync();

        var row = store.Get(info.BattleKey)!;
        Assert.Null(row.Extras?.ReplayNote);
        Assert.Null(row.Extras?.Replay);
        Assert.False(changed);
        // The Replays page gets the same reason as a readable error, not a claim about the replay.
        var ex = await Assert.ThrowsAsync<GameDataUnavailableException>(() => library.ParseAsync(Path.Combine(root, "replays", "20261115_005251_a.wowsreplay")));
        Assert.DoesNotContain("replay could not be decoded", ex.Message);
    }

    [Theory]
    [InlineData("the replay could not be read: The replay could not be decoded: Game index file is cut short.", true)]
    [InlineData("the replay could not be read: The game's entity definitions could not be read.", true)]
    [InlineData("the replay could not be read: idx_0.idx: unsupported index version 0x03000000", true)]
    [InlineData("the replay could not be read: The replay ends in a cut-off packet.", false)]
    [InlineData("no replay of this battle was found (replays off, or deleted)", false)]
    [InlineData("the replay belongs to another account", false)]
    public void Only_notes_about_the_game_files_are_tried_again(string note, bool again) =>
        Assert.Equal(again, Core.Personal.PersonalEnricher.IsGameFilesNote(note));

    // ------------------------------------------------------------------ team scores and capture points

    /// <summary>
    /// Definitions shaped like those of build 13533378 where it matters for the nested updates: the same number of
    /// properties and fields before the ones followed (BattleLogic.state at index 7 of 12, missions at 7 of 19,
    /// teamsScore at 7 of 10; InteractiveZone.componentsState at 10 of 12), so the bytes of a real replay decode.
    /// Fields the decoder does not follow are plain bytes here.
    /// </summary>
    private static EntityDefs ScoreDefs()
    {
        static string Bytes(string prefix, int from, int to) =>
            string.Concat(Enumerable.Range(from, to - from).Select(i => $"<{prefix}{i}><Type>UINT8</Type></{prefix}{i}>"));
        var files = new Dictionary<string, string>
        {
            ["scripts/entities.xml"] = "<root><ClientServerEntities><Avatar/><Vehicle/><BattleLogic/><InteractiveZone/></ClientServerEntities></root>",
            ["scripts/entity_defs/alias.xml"] = $"""
                <root>
                  <ENTITY_ID>INT32</ENTITY_ID>
                  <TEAM_ID>INT8</TEAM_ID>
                  <PLAYER_ID>INT32</PLAYER_ID>
                  <TEAM_SCORE>FIXED_DICT <Properties><teamId><Type>TEAM_ID</Type></teamId><score><Type>UINT16</Type></score></Properties></TEAM_SCORE>
                  <MISSIONS_STATE>FIXED_DICT <Properties>{Bytes("m", 0, 7)}<teamsScore><Type>ARRAY<of>TEAM_SCORE</of></Type></teamsScore>
                    <teamWinScore><Type>INT16</Type></teamWinScore><teamLoseScore><Type>INT16</Type></teamLoseScore></Properties>
                    <AllowNone>true</AllowNone></MISSIONS_STATE>
                  <BATTLE_LOGIC_STATE>FIXED_DICT <Properties>{Bytes("f", 0, 7)}<missions><Type>MISSIONS_STATE</Type></missions>{Bytes("f", 8, 19)}</Properties></BATTLE_LOGIC_STATE>
                  <BATTLE_RESULT>FIXED_DICT <Properties><winnerTeamId><Type>TEAM_ID</Type></winnerTeamId><finishReason><Type>UINT8</Type></finishReason></Properties></BATTLE_RESULT>
                  <CONTROL_POINT_STATE>FIXED_DICT <Properties><index><Type>INT8</Type></index></Properties><AllowNone>true</AllowNone></CONTROL_POINT_STATE>
                  <CAPTURE_LOGIC_STATE>FIXED_DICT <Properties>
                    <progress><Type>FLOAT</Type></progress><invaderTeam><Type>TEAM_ID</Type></invaderTeam><bothInside><Type>BOOL</Type></bothInside>
                    <hasInvaders><Type>BOOL</Type></hasInvaders><isEnabled><Type>BOOL</Type></isEnabled><isVisible><Type>BOOL</Type></isVisible>
                    <captureTime><Type>FLOAT</Type></captureTime><captureSpeed><Type>FLOAT</Type></captureSpeed>
                    </Properties><AllowNone>true</AllowNone></CAPTURE_LOGIC_STATE>
                  <INTERACTIVE_ZONE_STATE>FIXED_DICT <Properties><controlPoint><Type>CONTROL_POINT_STATE</Type></controlPoint>
                    <captureLogic><Type>CAPTURE_LOGIC_STATE</Type></captureLogic></Properties></INTERACTIVE_ZONE_STATE>
                </root>
                """,
            ["scripts/entity_defs/BattleLogic.def"] = """
                <root><Properties>
                  <battleType><Type>UINT16</Type><Flags>ALL_CLIENTS</Flags></battleType>
                  <duration><Type>UINT16</Type><Flags>ALL_CLIENTS</Flags></duration>
                  <timeLeft><Type>UINT16</Type><Flags>ALL_CLIENTS</Flags></timeLeft>
                  <battleStage><Type>UINT8</Type><Flags>ALL_CLIENTS</Flags></battleStage>
                  <state><Type>BATTLE_LOGIC_STATE</Type><Flags>ALL_CLIENTS</Flags></state>
                  <teams><Type>STRING</Type><Flags>ALL_CLIENTS</Flags></teams>
                  <debugText><Type>STRING</Type><Flags>ALL_CLIENTS</Flags></debugText>
                  <prerequisiteData><Type>STRING</Type><Flags>ALL_CLIENTS</Flags></prerequisiteData>
                  <mapBorder><Type>STRING</Type><Flags>ALL_CLIENTS</Flags></mapBorder>
                  <battleResult><Type>BATTLE_RESULT</Type><Flags>ALL_CLIENTS</Flags></battleResult>
                  <playerShipFoamEmission><Type>VECTOR3</Type><Flags>ALL_CLIENTS</Flags></playerShipFoamEmission>
                  <battleGroup><Type>UINT8</Type><Flags>ALL_CLIENTS</Flags></battleGroup>
                </Properties></root>
                """,
            ["scripts/entity_defs/InteractiveZone.def"] = $"""
                <root><Properties>
                  <radius><Type>FLOAT32</Type><Flags>ALL_CLIENTS</Flags></radius>
                  <teamId><Type>TEAM_ID</Type><Flags>ALL_CLIENTS</Flags></teamId>
                  {string.Concat(Enumerable.Range(1, 8).Select(i => $"<p{i}><Type>UINT8</Type><Flags>ALL_CLIENTS</Flags></p{i}>"))}
                  <componentsState><Type>INTERACTIVE_ZONE_STATE</Type><Flags>ALL_CLIENTS</Flags></componentsState>
                  <name><Type>STRING</Type><Flags>ALL_CLIENTS</Flags></name>
                </Properties></root>
                """,
        };
        // Avatar and Vehicle as in the other tests.
        var plain = new Dictionary<string, string>
        {
            ["scripts/entity_defs/Avatar.def"] = "<root><ClientMethods><receiveVehicleDeath><Arg>ENTITY_ID</Arg><Arg>ENTITY_ID</Arg><Arg>UINT32</Arg></receiveVehicleDeath></ClientMethods></root>",
            ["scripts/entity_defs/Vehicle.def"] = "<root><Properties><health><Type>FLOAT32</Type><Flags>ALL_CLIENTS</Flags></health></Properties></root>",
        };
        foreach (var (k, v) in plain) files[k] = v;
        return EntityDefs.FromFiles(files);
    }

    private const int LogicId = 1091402, ZoneId = 430605;

    /// <summary>Entity-create packet: id, type id, space, vehicle, position, direction, then the state.</summary>
    private static void Create(BinaryWriter w, int id, short typeId, float x, float z, byte[] state)
    {
        w.Write(id); w.Write(typeId); w.Write(0); w.Write(0); Vec(w, x, 0, z); Vec(w, 0, 0, 0);
        w.Write(state.Length); w.Write(state);
    }

    /// <summary>The battle logic at the start of a Random battle: 150 points each, 1,000 to win.</summary>
    private static byte[] LogicState(EntityDef logic)
    {
        var st = new MemoryStream();
        var s = new BinaryWriter(st);
        s.Write((byte)1);
        s.Write((byte)logic.PropertyIndex("state"));
        s.Write(new byte[7]);                     // f0…f6
        s.Write((byte)1);                         // missions: present
        s.Write(new byte[7]);                     // m0…m6
        s.Write((byte)2);                         // teamsScore: two teams
        s.Write((sbyte)0); s.Write((ushort)150);
        s.Write((sbyte)1); s.Write((ushort)150);
        s.Write((short)1000); s.Write((short)0);  // teamWinScore, teamLoseScore
        s.Write(new byte[11]);                    // f8…f18
        return st.ToArray();
    }

    /// <summary>A capture point nobody holds, with radius 70 and an empty capture logic (60 s to take it).</summary>
    private static byte[] ZoneState(EntityDef zone)
    {
        var st = new MemoryStream();
        var s = new BinaryWriter(st);
        s.Write((byte)3);
        s.Write((byte)zone.PropertyIndex("radius")); s.Write(70f);
        s.Write((byte)zone.PropertyIndex("teamId")); s.Write((sbyte)-1);
        s.Write((byte)zone.PropertyIndex("componentsState"));
        s.Write((byte)1); s.Write((sbyte)0);                   // controlPoint { index 0 }: point A
        s.Write((byte)1); s.Write(0f); s.Write((sbyte)-1);     // captureLogic { progress 0, invaderTeam -1,
        s.Write((byte)0); s.Write((byte)0); s.Write((byte)1); s.Write((byte)1); s.Write(60f); s.Write(1f); // …, captureTime 60, speed 1 }
        return st.ToArray();
    }

    /// <summary>A nested-property packet with the bytes after the entity id as a real replay has them.</summary>
    private static void Nested(BinaryWriter w, int id, string hex) { w.Write(id); w.Write(Convert.FromHexString(hex)); }

    [Fact]
    public void Team_scores_capture_progress_and_the_winner_are_read_from_the_battle_state()
    {
        var defs = ScoreDefs();
        var logic = defs.Entity("BattleLogic")!;
        var zone = defs.Entity("InteractiveZone")!;
        Assert.Equal(7, logic.PropertyIndex("state"));          // as in the game: the bytes below address it
        Assert.Equal(10, zone.PropertyIndex("componentsState"));

        // Every nested update below is copied from a build 13533378 replay.
        var p = new Packets()
            .Add(0x00, 0, w => { w.Write(900001); w.Write((short)1); })
            .Add(0x05, 0, w => Create(w, LogicId, 3, 0, 0, LogicState(logic)))
            .Add(0x05, 0, w => Create(w, ZoneId, 4, -150, 120, ZoneState(zone)))
            .Add(0x23, 109.5f, w => Nested(w, ZoneId, "0003000000D62001"))        // invaderTeam = 1
            .Add(0x23, 109.5f, w => Nested(w, ZoneId, "0003000000D66001"))        // hasInvaders = true
            .Add(0x23, 109.5f, w => Nested(w, ZoneId, "0006000000D6008988883C"))  // progress = 1/60
            .Add(0x23, 115.6f, w => Nested(w, ZoneId, "0003000000D64001"))        // bothInside = true
            .Add(0x23, 169.5f, w => Nested(w, LogicId, "0005000000BCF7907D00"))   // team 0: 125 (a ship lost)
            .Add(0x23, 169.5f, w => Nested(w, LogicId, "0005000000BCF7D0BE00"))   // team 1: 190 (a ship sunk)
            .Add(0x23, 812.5f, w => Nested(w, LogicId, "0005000000BCF790E803"))   // team 0: 1,000
            .Add(0x07, 812.9f, w => { w.Write(LogicId); w.Write(logic.PropertyIndex("battleResult")); w.Write(2); w.Write((sbyte)0); w.Write((byte)13); });

        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", p.Bytes)), defs);

        Assert.Empty(data.Warnings);
        Assert.Equal(1000, data.WinScore);
        Assert.Equal((150, 150), (data.ScoreAt(0, 100), data.ScoreAt(1, 100)));
        Assert.Equal((125, 190), (data.ScoreAt(0, 170), data.ScoreAt(1, 170)));
        Assert.Equal((1000, 190), (data.ScoreAt(0, 900), data.ScoreAt(1, 900)));
        Assert.Null(data.ScoreAt(2, 900));                       // no such team
        Assert.Equal(0, data.WinnerTeam);
        Assert.Equal(812.9f, data.ResultAt);

        var a = Assert.Single(data.Zones);
        Assert.Equal("A", a.Label);
        Assert.Null(a.CaptureAt(-1));
        Assert.Equal(new CaptureState(0, 0, -1, false, false), a.CaptureAt(50));
        var taking = a.CaptureAt(110)!.Value;
        Assert.Equal((1, true, false), (taking.InvaderTeam, taking.HasInvaders, taking.BothInside));
        Assert.Equal(1 / 60f, taking.Progress, 5);
        Assert.True(a.CaptureAt(120)!.Value.BothInside);         // both teams inside: the capture stops
    }

    [Fact]
    public void An_update_that_cannot_be_read_is_reported_and_leaves_the_scores_as_they_were()
    {
        var defs = ScoreDefs();
        var logic = defs.Entity("BattleLogic")!;
        var p = new Packets()
            .Add(0x00, 0, w => { w.Write(900001); w.Write((short)1); })
            .Add(0x05, 0, w => Create(w, LogicId, 3, 0, 0, LogicState(logic)))
            .Add(0x23, 10, w => Nested(w, LogicId, "0105000000BCF7907D00"))   // a slice of an array: not decoded
            .Add(0x23, 11, w => Nested(w, LogicId, "0005000000BCF7F07D00"))   // element 1 of 2, then a third level that is not there
            .Add(0x23, 12, w => Nested(w, 777, "0005000000BCF7907D00"));      // an entity nobody created: ignored

        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", p.Bytes)), defs);

        Assert.Equal((150, 150), (data.ScoreAt(0, 99), data.ScoreAt(1, 99)));
        Assert.Contains(data.Warnings, w => w.StartsWith("2 update(s) of the battle state"));
        Assert.Null(data.WinnerTeam);
    }

    [Fact]
    public void A_replay_without_a_battle_state_has_no_scores()
    {
        var p = new Packets().Add(0x00, 0, w => { w.Write(900001); w.Write((short)0); });
        var data = ReplayParser.Parse(ReplayFile.Parse(BuildReplay("{\"mapName\":\"spaces/x\"}", p.Bytes)), Defs());
        Assert.Empty(data.Scores);
        Assert.Null(data.WinScore);
        Assert.Null(data.ScoreAt(0, 10));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(10, 4)]
    [InlineData(12, 4)]
    [InlineData(16, 4)]
    [InlineData(17, 5)]
    [InlineData(19, 5)]
    public void An_index_takes_the_bits_its_count_needs(int count, int bits) => Assert.Equal(bits, NestedProperty.BitsFor(count));

    [Fact]
    public void Opening_a_build_that_is_not_installed_fails_cleanly()
    {
        var root = Path.Combine(Path.GetTempPath(), "foretop-nobuild-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        try { Assert.ThrowsAny<IOException>(() => GameFileSystem.OpenBuild(root, "123")); }
        finally { Directory.Delete(root, true); }
    }
}
