# Foretop — technical architecture

Foretop is a standalone Windows app that shows statistics for every player in
the user's current World of Warships battle. It reads one file the game writes
on its own, calls the official Wargaming API, and never touches the game
process.

Status (2026-11-14): Phases 1–6 done, apart from a test on a real game client (Phase 3's national flags excluded:
the API has no flag images). Tested against the live EU API with a real
application ID and a roster of real players; values match the raw API. Not yet
tested against a running game — see "Open items" at the end.

---

## 1. How the battle roster is obtained (the key feasibility question)

**The Wargaming API has no "current battle" endpoint.** Every existing monitor
(WoWS Monitor, Potato Alert, Matchmaking Monitor, quartersbrief, WoWSP) uses the
same source instead:

> When a battle loads, the game client writes `tempArenaInfo.json` into its
> `replays` folder. It is deleted (or left stale) when the battle ends.

This is a plain file the client writes for its own replay system. Reading it
needs no injection, no memory access and no network sniffing. It only exists
when **replays are enabled** in the game settings (the current default).

### File location

| Client | Path |
|---|---|
| WG launcher / Steam (EU, NA, Asia) | `<game root>\replays\tempArenaInfo.json` |
| "Save replays per version" setting | `<game root>\replays\<version>\tempArenaInfo.json` |
| Some CN builds | `<game root>\tempArenaInfo.json` |

The game root is found, in order, from:
1. the user's manual setting;
2. the running `WorldOfWarships64.exe` (`<root>\bin\<build>\bin64\…`, so three
   folders up);
3. common install folders (`C:\Games\World_of_Warships`,
   `<Steam library>\steamapps\common\World of Warships`, every Steam library
   listed in `libraryfolders.vdf`).

### File format (verified against a real file)

```json
{
  "matchGroup": "pvp", "gameMode": 7, "gameLogic": "Domination",
  "mapDisplayName": "42_Neighbors", "mapId": 26, "duration": 1200,
  "name": "12x12", "scenario": "Domination", "playersPerTeam": 12,
  "teamsCount": 2, "dateTime": "19.12.2016 17:47:18",
  "playerName": "SomeCaptain", "playerVehicle": "PRSC107-Schors",
  "clientVersionFromXml": "0, 5, 15, 216844",
  "vehicles": [
    { "shipId": 4288559088, "relation": 1, "id": 537655300, "name": "Nimitz_best" }
  ]
}
```

| Field | Meaning |
|---|---|
| `vehicles[].name` | Player nickname. **The only reliable player key.** |
| `vehicles[].relation` | `0` = you, `1` = ally, `2` = enemy. In operations, `≤ 1` is the friendly side. |
| `vehicles[].shipId` | Ship ID, the same ID the Wargaming encyclopedia uses. |
| `vehicles[].id` | Battle-local entity ID in current clients. **Not** an account ID. Negative for bots. |
| `matchGroup` | Battle type: `pvp` (Random), `ranked`, `clan`, `pve` (Co-op), `event`, `brawl`, … |

What the file does **not** contain: battle ID, account IDs, region, divisions,
clan tags. Consequences:

- **Account IDs** are resolved by nickname with `account/list?type=exact`
  (up to 100 names in one call) on the configured region.
- **Battle ID** is not available. Foretop uses a synthetic key: hash of
  `dateTime` + sorted roster. It is labelled as such.
- **Battle status** (alive/sunk) is not in the file and not exposed anywhere
  legitimately readable while the battle runs. Not implemented.
- **Bots** are recognised by `:Name:` style nicknames or negative `id`, and are
  never looked up.

### Pitfalls the watcher must handle

- **Stale files.** A leftover `tempArenaInfo.json` from an old battle must not
  be shown as live. Only files written after the game process started (and
  while it runs) count as a live battle.
- **Partial writes.** The file is read with retries until it parses.
- **Two homes.** Watch `replays\` recursively plus the game root.
- **FileSystemWatcher misses** events on some setups, so a 2-second mtime poll
  runs as a backup.
- Some clients have been reported not to write the file at all. Then
  detection is impossible without the replay file, and the app says so.

## 2. Wargaming API (verified)

Hosts: `https://api.worldofwarships.eu`, `.com` (NA), `.asia`. All endpoints
need an `application_id`, which each user registers for free at
<https://developers.wargaming.net/> (choose type "Standalone"). The shared
`demo` ID is blocked (verified: `407 DEMO_APPLICATION_IS_BLOCKED`), so the app
cannot ship a working default ID and must not ship a hardcoded one.

| Endpoint | Batch limit | Used for |
|---|---|---|
| `wows/account/list/` (`type=exact`) | 100 names | nickname → account ID |
| `wows/account/info/` | 100 account IDs | totals, `hidden_profile`, `created_at`, `last_battle_time`; `extra=statistics.rank_solo,…` for other modes (names with the `statistics.` prefix; verified 2026-12-03) |
| `wows/ships/stats/` | **1 account** (up to 100 ship IDs) | per-ship stats; needed for PR and "most played"; `extra=rank_solo,…` for other modes (bare names, the prefixed ones are rejected; verified 2026-12-03) |
| ~~`wows/account/statsbydate/`~~ | — | **Removed by Wargaming**: returns `404 METHOD_NOT_FOUND` (verified 2026-11-14) |
| `wows/clans/accountinfo/` (`extra=clan`) | 100 account IDs | clan tag |
| `wows/encyclopedia/ships/` | 100 per page, paged | ship name, tier, class, nation, premium, icons |
| `wows/encyclopedia/info/` | — | game version, to know when ship data changes |

**Rate limit:** about 10 requests/second per IP for standalone applications,
20/s for server applications. Exceeding it returns error `407
REQUEST_LIMIT_EXCEEDED`. Foretop defaults to 8/s and backs off on 407.

**Hidden profiles:** `account/info` returns `hidden_profile: true` and no
statistics; `ships/stats` omits them and lists them in `meta.hidden`.

**Request budget for one 12v12 battle (cold cache):** 1 `account/list` + 1
`account/info` + 1 `clans/accountinfo` + one `ships/stats` per public player.
Measured 2026-11-14 on EU with 22 real players: 23 requests, 3.2 s; the same
battle again from cache: 0 requests, 0.1 s.

**The local player is not taken from the cache** for the battle running now (`PlayerStatsService.LoadAsync` with
`ownFresh`, set by Live Battle for a live battle; 1 `account/info` + 1 `ships/stats`): their statistics change with
every battle they play, and within the cache time their row would repeat the figures of an hour ago. The profile
page does the same for the own profile (`PlayerName` of the settings, on the server of the settings).

**Clan Battles league (not the documented API).** The API above has no league. `ClanLeagueClient` reads it from
Wargaming's clan site: `GET https://clans.worldofwarships.eu/api/clanbase/<clan id>/claninfo/` (`.com` for NA,
`.asia`), one request per clan, at most four at a time, no application ID, outside the scheduler and its rate limit
(another host). The clan IDs come from `clans/accountinfo`. The league is taken from `clanview.clan.color`, the
colour the game gives the tag (`#cda4ff` Hurricane, `#bee7bd` Typhoon, `#e3d6a0` Storm, `#cce4e4` Gale, `#cc9966`
Squall, `#b3b3b3` no Clan Battles), not from `clanview.wows_ladder.league`: between two seasons that number is
already the coming season's (4 for everybody) while the colour stays that of the league reached (verified
2026-12-04 against last season's ladder). The league is cached per clan for 12 hours (`api_cache`, kind
`clan_league`; "no league" is cached too) and kept with the battle in `PlayerSummary.ClanLeague`. The interface is
undocumented and may change, so it cannot fail a battle: the first request that does not reach the site ends the
asking for that battle, older cached leagues are used, and a colour that is no known league is logged and shown as
none. Tried 2026-12-04 on EU with the 20 clans of a real battle: 20 requests, all answered within the 4.1 s that
battle took to load; again from cache: none. `AppSettings.ShowClanLeagues` (on by default) turns it off.

Verified live: `account/list?type=exact` accepts at least 60 comma-separated
names in one call (the 24-character limit only applies to `startswith`); the same
application ID works on EU, NA and Asia; hidden profiles come back with `null` in
numeric fields such as `leveling_tier`.

## 3. Statistics: what is official, what is derived, what is third-party

Every number in the UI carries one of three origins, shown in its tooltip and
in the profile view:

| Origin | Statistics |
|---|---|
| **Official** (raw API values) | battles, wins, losses, draws, damage dealt, XP, frags, survived battles, planes destroyed, account created, last battle, per-ship battles/wins/damage/XP/frags |
| **Derived** (simple arithmetic on official values) | win rate, average damage, average XP, average frags, survival rate, average planes, per-ship averages, team averages |
| **Third-party** | **Personal Rating (PR)**, using the expected values published by wows-numbers at `https://api.wows-numbers.com/personal/rating/expected/json/` (verified reachable, updated daily) |

### Personal Rating

Per player, summed over every ship with expected values:

```
expDmg   = Σ battles_i · expected_damage_i     (same for frags and wins)
rDmg     = actualDmg / expDmg
nDmg     = max(0, (rDmg   - 0.4) / 0.6)
nFrags   = max(0, (rFrags - 0.1) / 0.9)
nWins    = max(0, (rWins  - 0.7) / 0.3)
PR       = 700·nDmg + 300·nFrags + 150·nWins
```

Ship-level PR uses the same formula for one ship. Colour bands: < 750 bad,
750 below average, 1100 average, 1350 good, 1550 very good, 1750 great,
2100 unicum, 2450 super unicum.

The **battle rating** of one own battle is the same formula on that battle. It exists for Random battles only
(`PersonalRating.AppliesTo`): the expected values are averages of Random battles, so a Co-op or Ranked battle measured
against them says nothing. Ratings stored for other modes by versions up to 1.11.3 stay in `battle_results` but are
not shown or summed.

### Recent performance

The API has **no recent-stats endpoint**: `account/statsbydate` was removed
(`404 METHOD_NOT_FOUND`, verified 2026-11-14). Foretop therefore stores a
snapshot of each player's totals whenever they change and computes "last 7 days"
and "last 28 days" from the difference. A player's recent stats appear only once
Foretop has seen them at least 7 days earlier, and the label shows the real
span covered.

### Not supported

- **Other players' battle results** are not available: `tempArenaInfo.json` has none,
  and the replay's results block (block 1) was empty in a real Random battle on
  2026-11-15 (block 2 only holds the recording player's account ID). Your **own**
  results come from the API instead (below). The replay's packet stream does end
  with a battle-results packet (section 9), which could later fill in results for
  battles Foretop did not watch.

### Own battle results (`BattleResultTracker`, Dashboard)

At battle start Foretop fetches the account's totals for the battle's mode
(`account/info`, `statistics.pvp` / `rank_solo` / `pve`, never from the cache) and
stores them as the baseline in `battle_results`. After the battle ends it polls
(20 s, 40 s, 60 s, 90 s, then every 2 min for 30 min) until the totals grow; the
difference is the result. `ResultMath.Apply` handles the edge cases: a battle not
yet ended is never resolved; later open battles take the new totals as their
baseline; several battles counted at once become one combined row plus merged rows,
so session totals stay exact. Verified 2026-11-15: the API counted a Random battle
30 s after it ended (one battle, one win, 120,348 damage).

Two ended battles can be open when the totals grow by one (a battle left early, the next one finished before the first
ended on the server). The counted battle then need not be the older one: the tracker fetches the ship totals of the
open battles' ships (only in this case) and gives the result to the battle whose ship gained exactly one battle. When
that cannot be told (the same ship in both, no ship totals) the older battle gets it as before, with
`PersonalExtras.ResultNote` saying that it may be the other battle's.

- **WTR** (warships.today): the formula and its expected values are not public
  and the site is gone. Not implemented; PR is the community standard.
- **Per-battle history of other players**: the API exposes totals only.
- **Win-rate progression** before Foretop started watching a player: only
  available from Foretop's own snapshots, so it grows over time.

## 4. Technology

| Choice | Why |
|---|---|
| C# / .NET 10 (LTS) | Runtime already on the PC; fast startup; strong async |
| **WPF** (not WinUI 3) | Mature, no MSIX packaging, lower memory, mature DataGrid and virtualisation, simple single-file publish |
| CommunityToolkit.Mvvm | Source-generated MVVM, no reflection cost |
| Microsoft.Data.Sqlite | Small, no ORM; a handful of tables |
| System.Text.Json | Built in, source-generated contexts |
| DPAPI (`ProtectedData`, current user) | Stores the application ID encrypted at rest |
| Microsoft.Extensions.Logging + small JSON-lines file sink | Structured logs, no heavy logging framework |
| xUnit | `Foretop.Tests` for the core (parser, PR, scheduler, cache, stores, replays, game data); `Foretop.App.Tests` for view models and services, on one UI thread with the app's resources and no window |
| GitHub Actions (`.github/workflows/ci.yml`) | Builds the solution and runs both test projects on every push and pull request (Windows runner) |

## 5. Solution layout

```
foretop/
  docs/ARCHITECTURE.md
  src/Foretop.Core/          net10.0, no UI
    Game/      GameLocator, ArenaInfo(+Parser), BattleWatcher, BattleTypes
    Api/       WgApiClient, RequestScheduler (priority + rate limit + retry), DTOs, Region
    Stats/     PersonalRating, ExpectedValuesProvider, ShipCatalog, PlayerStatsService, ShipLabels (the tier and
               class texts every page uses)
    Clans/     ClanService + ClanStore (clan page, member history), ClanLeagueClient (Clan Battles league of a clan,
               from Wargaming's clan site)
    Data/      Database (schema/migrations), ApiCache, SnapshotStore, BattleHistoryStore
    Settings/  AppSettings, SettingsStore, ISecretProtector, LiveColumns (keys of the hidden Live Battle columns,
               and those of 1.13 and earlier)
    Layout/    ColumnLayout (widths, and which columns step out, for a table of a given width), RowLayout (row
               height and lines for a table of a given height); no UI types, tested without a window
    GameData/  GameFileSystem (idx/pkg), Unpickler, GameParamsReader, GameTexts, ShipExtractor,
               ShipDataStore (per-build cache, helper process), ArmourGeometry, ModelNodes (assets.bin: where the
               mounts stand), Ballistics, ArmourMaterials
    Replays/   ReplayFile (decrypt), EntityDefs + BigWorldReader (entity definitions), ReplayParser, ReplayLibrary
    Updates/   UpdateChecker (GitHub release, download rules), UpdateInstall (stall timeout, note of a started
               installation), UpdateFolderCleanup
  src/Foretop.App/           net10.0-windows, WPF
    ViewModels/  Shell, LiveBattle, PlayerRow, Settings, …
    Views/       XAML per screen (Ship Intelligence: ShipIntelligenceView hosts ShipDatabase/Profile (+ FiringArcs),
                 ShipArmour (+ ArmourCanvas), ShipStatistics, ShipComparison, ShipEquipment); MessageDialog (the
                 questions Foretop asks, in its theme and text size; the message of a failed start stays a Windows
                 message box); Themes/
    Services/    DpapiSecretProtector, file logger, UpdateService
  tests/Foretop.Tests/       core
  tests/Foretop.App.Tests/   app layer (AppFixture: UI thread, App.xaml resources, AppHost on a temporary data folder)
```

### Live Battle and the battle page: one view, two instances

`ShellViewModel` holds two `LiveBattleViewModel`s, both shown by `LiveBattleView`: `Live` (the Live Battle page:
the running battle, a file opened with Open replay…, or the waiting state) and `Battle` (`recordedPage: true`, the
page `Page.Battle` under Battle History: a recorded battle from `BattleHistoryStore`). `Page.Battle` has no sidebar
entry; `NavMark.Within` gives Battle History the selected look while it is open. The recorded instance ignores a
battle that starts (it only offers the way to Live Battle), never saves a load, and can delete its record
(`BattleHistoryStore.Delete`, after `ConfirmDelete`). Both save columns and the statistics filter to the same
settings; `ApplySavedChoices` makes each follow what the other saved.

### Live Battle page: how everything fits

The page has to show 12 players a team without scrolling at a text size of 150 % on a 1920 × 1080 screen, where the
page is 1064 × 620 units. Nothing in it has a fixed pixel layout; four mechanisms share the room:

- **`TeamTable`** (one per team; the enemy one with `Mirrored`, its columns in the opposite display order). A cell
  holds up to two lines: in this ship, and the account (with a statistics filter set, the account over the ships of
  that filter in place of the whole account). The ship's statistics are therefore not columns of their own, which
  halves the width the statistics need.
- **`ColumnFitGroup`** (`Views/ColumnFit.cs`), shared by both tables: measures what each column's cells need, asks
  `ColumnLayout.Solve` for widths and for the columns that must step out (`ColumnFit.HidePriority`; first the ship
  column, whose content `TeamTable` then shows under the player's name, then 7 days, XP, battles, karma, damage), and
  asks `RowLayout.Solve` for the row height: the rows share the height of the table between a minimum their lines
  need and a comfortable maximum. A line is never dropped for lack of height, the table scrolls then. The tables
  report the columns left out to
  `LiveBattleViewModel.SetColumnsLeftOut`, which the Columns button shows.
- **`FitOrFallback`** (a panel): shows its first child where that fits at full width, else its second. The toolbar
  uses it twice (every control → Sort and a Filters button with a summary → the two without texts), the header once
  (the battle-type and tier chips step out). The child not shown is `Hidden`, so it takes no focus and no clicks.
- The strip with the team averages is a one-line `WrapPanel` that clips: a figure that would wrap is not shown.
- **`FitStack`** (a panel): a vertical stack that hides its last children whole where they have no room. The waiting
  state between battles uses it, so the explanation of how detection works steps out in a short window; so does the
  player card.
  A child marked `FitStack.Fill` takes the height the ones above it leave, where that is at least its `MinHeight`
  (the lists of the Dashboard).
- **`FitRow`** (a panel): the horizontal twin. Blocks share the width by `FitRow.Weight` and never go below
  `MinItemWidth`; where the row is too narrow, the block with the highest `FitRow.StepOut` leaves whole (0: never).
  The Dashboard's status tiles, the facts of the running battle and the columns of its totals use it.
  `AllShown` says whether a block has stepped out: a choice of which part stays on screen (the three cards of the
  Armament tab, of the armour viewer, the two of Equipment) binds its visibility to it and sets the chosen block's
  `StepOut` to 0, so the choice is offered only where the window is too narrow for all parts.
- **`FitDeck`** (a panel): blocks under each other that must all stay reachable. Where the height is not enough,
  the blocks that fit make the first page and the rest follows on further pages, never cut in half; `HasPages`,
  `PageText`, `NextCommand` and `PreviousCommand` let the `PagerButtons` template turn them. A block marked
  `FitDeck.Fill` (a drawing, a chart) counts with its `MinHeight` and takes what its page has left. The cards of
  the Armament tab and the plate card of the armour viewer use it.
- **`LineFit`** (attached to a plain list of lines of one height): the twin of `RowFit` for an `ItemsControl`;
  `LineFit.Capacity` is the number of whole lines, bound to a `PagedList`'s `PageSize`.
- **`GridFit`** (attached to a list of tiles): the same for tiles of a least width and a set height: `GridFit.Capacity`
  is the number of tiles in whole rows, `GridFit.Columns` how many stand side by side (bound to the `UniformGrid` of
  the list). The figures of the Analytics summary, of the last battle and of the Battle overview use it.
- **`CardDeck`** (a panel): cards in a grid, as many columns as fit at `MinItemWidth` and as many rows as fit at
  `MinItemHeight`; the cards without room follow on further pages of whole cards (`HasPages`, `PageText`,
  `NextCommand`, `PreviousCommand`, as `FitDeck`). `CardDeck.Span` makes a card take several columns, and
  `SpanLeavesRoom` keeps a wide card beside a narrow one (a table with its chart). The parts of Analytics and the
  cards of the Battle overview use it.
- **`RowFit`** (attached to a `DataGrid` that is stretched to the height it gets): reports how many whole rows have
  room (`RowFit.Capacity`, bound one way to the view model), and the view model fills the list with that many. A
  page that must not scroll so never cuts a row or shows a scroll bar.
- **`PagedList<T>`** (`ViewModels/PagedList.cs`): the list behind such a table. It keeps every row (`Set`), shows
  `PageSize` of them (the table's capacity) in `Rows`, and has the page commands and the range text ("1–18 of
  96"); a resized table keeps the row at the top of its page. `RowSort.By` sorts all rows by a column, rows
  without a value last in either direction. Sorting is the view model's (the table's `Sorting` event is handled and
  `SortHeaders` only draws the arrow), so it covers every page; `PageTurn` turns pages from Page Up / Page Down and
  moves the keyboard focus to the new page's first row. The pager buttons, a player's name with clan tag and
  "Hidden" mark, and the PR chip are templates in `App.xaml` (`PagerButtons`, `PlayerNameCell`, `PrChip`).
  Battle History (`HistoryViewModel`: `_all` filtered and sorted into `Pages`), Player Search and the lists of
  Player Profiles use them. What a list does to the history (import, delete) is told to the shell through
  `HistoryChanged`; dialogs are functions on the view model (`ConfirmDelete`, `Tell`, `AskSavePath`,
  `AskReplayFiles`, `Confirm`) that tests replace.
- **Player Search** (`PlayerSearchViewModel`): a search asks `account/list` once per server (`FindNames`; all three
  in parallel for "All") and then loads the statistics of the players found through `PlayerStatsService.LoadAsync`
  at low priority with `withExtras: false` (no karma, no clan leagues: one `ships/stats` request per player, from
  the cache where it has it). Each search has a generation number in its session key (`search:<n>:<region>`), so
  answers of an earlier search are dropped. The filters and the sort order work on the rows already there and ask
  nothing. `HasApplicationId`, `FindNames`, `FindAccount` and `LoadStatistics` are functions that tests replace.
  The table's column widths are refitted when figures arrive (`ColumnFit.Refit` on `FiguresChanged`), because the
  rows stay while their texts change.
- **Favourites, recently viewed, search history** (`PlayerListStore`, `Foretop.Core/Data/PlayerLists.cs`): three
  small lists, each one JSON value in the `kv` table (`players.favourites`, `players.viewed`, `players.searches`),
  so the database format is unchanged and an older Foretop ignores them. At most 200 viewed profiles and 30
  searches. `ProfileViewModel.Show` records a view; `Changed` tells Player Search, Player Profiles
  (`PlayerListsViewModel`) and the Dashboard to read again. A list that cannot be read starts empty and is logged.
- **A profile's tabs** (`ProfileViewModel.Tabs.cs`, a partial of `ProfileViewModel`): the tiles, the day series of
  the charts (`ProfileHistory`, from the snapshots `SnapshotStore` keeps of a player: one point a day Foretop looked),
  the paged ship table (`ShipPages`, sorted by `TableSort<T>`: the sort key and direction of a table whose sorting
  is the view model's), the battles together and the CSV export. `ColumnChart` and `ScatterChart`
  (`Charts/PlotCharts.cs`) draw the bars per day and the ships by battles and win rate; both draw nothing in a
  space too small for their axes. `EvenRows` (`Views/EvenRows.cs`) is a panel that gives its children equal
  heights and leaves out those that would fall below `MinRowHeight`.
- **Analytics** (`AnalyticsViewModel`): the tab line shows five tabs (`AnalyticsArea`), which are three view
  models. Performance, Ships and Tiers are sections of `PersonalAnalyticsViewModel` (`Section`, and the part of it
  on screen, `Part`: one part fills the page, each section remembers its last one; `PersonalAnalyticsViewModel.Parts.cs`),
  Overview is `StatisticsViewModel`, Comparison `PlayerComparisonViewModel`. The filters (`AnalyticsFilterViewModel`)
  belong to the three sections together. `PageMessage` and `MessageAction` are what the page says, and the button
  it offers, in place of a part with nothing to show. The tables are `SortedTable<T>`s (`ViewModels/AnalyticsTables.cs`:
  a `PagedList` that keeps the order it was handed until a header is clicked, with a totals row pinned last;
  `TableSorting.Table` in the view ties a `DataGrid` to it: header clicks, the sort arrow, Page Up / Page Down), the
  bar charts `BarPages` drawn by `PagedBarChart` (every page on the scale of the whole list, `BarChart.Scale`).
  The calculations stay in `Core/Personal` and in the panels of `AnalyticsPanels.cs`.
- **Player comparison** (`PlayerComparisonViewModel`, fifth tab of `AnalyticsViewModel`): up to five
  `ComparedPlayer`s, held for the session only. A player is loaded through `PlayerStatsService.LoadAsync` like a
  profile (so its snapshot is stored as for any viewed player) but is not recorded in `PlayerListStore`. `Rows`
  (the statistics with the best value marked), the two day series and `ShipPages` (ships at least two have played)
  are rebuilt when a player arrives or leaves. `ShellViewModel.Compare` is the one way in; the profile, the player
  card and Player Search raise `CompareRequested`. `HasApplicationId`, `Load` and `History` are functions that
  tests replace. In the view the columns of the ships table belong to the player slots: `ColumnFit.Enabled` keeps
  the fitter from showing the column of a slot that is empty.
- **`ColumnFit.Auto`** (attached to a `DataGrid` that stands alone): the table gets a `ColumnFitGroup` of its own, so
  its columns are as wide as their content, share spare width by `ColumnFit.Flex` and step out by
  `ColumnFit.HidePriority`, as the team tables' do.
- **Dashboard and Live Battle.** `DashboardViewModel` gets the shell's `LiveBattleViewModel`: the card of the running
  battle reads the battle the game is in (`RunningBattle`, which may differ from the roster on screen) for its
  header and facts, and binds the team figures to that page's strip while the page shows the running battle. Between
  battles the card shows that page's waiting texts. Nothing is loaded twice.
- **Player card** (`PlayerCardView`, data in `PlayerCard`): `LiveBattleViewModel.SelectedPlayer` is shared by both
  `TeamTable`s (`SelectedPlayer` dependency property; a row of the other team clears a table's selection). The card
  is rebuilt from the row whenever the row changes, so it has no figures of its own. It lies over the other team's
  half of the page and may use the page's whole height.

`LiveBattleLayoutTests` lays the page out at 1064 × 620 and at 1700 × 900 and checks rows, lines, mirror order and
the toolbar; `RowLayoutTests`, `ColumnLayoutTests` and `LiveColumnsTests` cover the arithmetic.

### Data flow for one battle

```
tempArenaInfo.json ──► BattleWatcher ──► ArenaInfo (roster, ship IDs, type)
                                              │
                         LiveBattleViewModel ◄┘  (switches to Live Battle tab)
                                              │
                    PlayerStatsService.LoadAsync(roster)
                     1. names → IDs     (cache, then account/list exact)   HIGH
                     2. account/info    (cache, then 1 batched call)       HIGH
                        + recent stats from local snapshots
                     3. clans           (1 batched call)                   HIGH
                     4. ships/stats     (per player; PR + current ship)    HIGH
                              │ each step raises PlayerUpdated
                              ▼
                    rows update in place; status per row
                              │
                    BattleHistoryStore.Save(snapshot of roster + stats)
```

### Request scheduler

- One dispatcher loop; work items in a priority queue (High = current battle,
  Normal = profile views, Low = recent stats and background refresh).
- Token-bucket rate limiter (default 8/s, configurable).
- Retries with exponential backoff and jitter on network errors, HTTP 5xx,
  `407 REQUEST_LIMIT_EXCEEDED` and `504 SOURCE_NOT_AVAILABLE`; no retry on
  invalid-application-ID or other client errors.
- A new battle cancels Low-priority work left over from the previous one.

### SQLite (`%LOCALAPPDATA%\Foretop\foretop.db`)

| Table | Content | Default expiry |
|---|---|---|
| `api_cache` | raw JSON per (region, endpoint, key) + fetched time | account/info, ships/stats: 1 h; clans: 24 h |
| `accounts` | region, nickname (case-folded) → account ID | 30 days |
| `ships` | encyclopedia rows | refreshed when game version changes or after 7 days |
| `expected_values` | PR expected values | 24 h |
| `player_snapshots` | totals per player per fetch | kept; basis for trends |
| `battles` | history: time, type, map, source (live / replay), arena JSON, every player's stats at the time (`BattleSummaryCodec`) | kept |
| `battle_results` | your own result per battle: mode, ship, baseline totals, difference, status (Pending / Ok / Combined / Merged / Unavailable / Expired) | kept |
| `kv` | single values (the day of the last cleanup, the version an update is installing and others), and the player lists as JSON (`players.favourites`: kept; `players.viewed`, `players.searches`: entries older than 90 days are removed by the privacy cleanup) | see left |

All expiries are user-configurable.

The format number is `PRAGMA user_version` (`Database.SchemaVersion`). Before `Migrate` changes an existing database it
writes a consistent copy with `VACUUM INTO` to `archive\before-format-<new>\foretop-format-<old>.db`; a failed copy is
logged and does not stop the start. The privacy cleanup deletes these copies after 90 days, like the other data about
other players they contain. A database with a higher format number than this version knows is not opened
(`DatabaseTooNewException`): running an older Foretop on it would write rows the newer one misreads.

### Starting, settings and the daily cleanup

- **A start that fails ends the app.** `App.OnStartup` runs everything up to the first window inside one handler
  (`FailStartup`): the reason is written to the log synchronously (`FileLoggerProvider.WriteNow`, because the background
  writer may not exist yet), shown in a message box, and the process exits with code 1, releasing the single-instance
  mutex. The global handler does the same for errors before a window is visible.
- **Settings** (`SettingsStore`): no file → defaults. Unreadable JSON → the file is copied to
  `settings.json.broken-<time>`, defaults are used and `LoadNote` says so (Live Battle shows it while the application ID
  is missing). A file that is in use after four attempts stops the start: defaults would overwrite the real settings,
  application ID included, at the next save. `Normalize` clamps every number to its range. `TrySave` is for saves the
  user did not ask for (window size, column choice): on failure the choice applies for this run and `SaveFailed` logs it.
- **Privacy cleanup and the clock** (`PrivacyCleanup.RunIfClockPlausible`): the cleanup deletes by age, so a clock set
  far ahead would delete everything. When "now" is more than 30 days after the last cleanup, the first run only records
  the date; it deletes once the clock still says so at least 12 hours later. The cost: after a real break of more than
  30 days the first cleanup is half a day late.
- **What the cleanup also covers** (December 2026): a database set aside as damaged (`archive\<date_time>\`, the
  folder name is `DatabaseRecovery.SetAsideFolderFormat`) is deleted once that time is 90 days back and none of its
  files was written since; only the three database files, and the folder only if it is then empty. Connections run
  with `PRAGMA secure_delete = ON`, so deleted rows are overwritten (free pages left by earlier versions are not; no
  `VACUUM` is run). The account named in Settings counts as "own" besides the accounts with recorded results.
  The cleanup also removes viewed profiles and searches older than 90 days (`PlayerListStore.Prune`; counted as
  `PrivacyCleanupResult.ListEntries`). Favourites are the user's own choice and stay.

### Errors, development switches, release build

- **Errors** (`App\Services\Errors.cs`). `BackgroundWork.LogFailure` is put on every task that is started and not
  awaited, so its failure reaches the log. `FriendlyError.Of` turns an exception into the sentence shown on a page;
  the technical text goes to the log only. `UnhandledErrorGate` decides what the global handler does with an error
  that reached it: show it once per minute and error, count repeats, log at most 20 a minute, and at the third box
  within a minute offer to close. An error that ends the process is written with `FileLoggerProvider.WriteNow`.
- **Development switches** (`App\App.Development.cs`) are compiled only with `FORETOP_DEV`: Debug, or
  `-p:DevSwitches=true`. `DevSwitches.Ignored` lists what a release was given and does not know; `App.OnStartup` logs
  it. `--data-dir`, `--minimized`, `--software`, `--anonymize` and the ship-data helper switch are part of every build.
- **Colours kept by view models.** `RatingBrushConverter.Res` hands out its own brush per colour key and
  `ThemeManager.Apply` recolours them (`ThemeChanged`), so stat cards and chart bars built before a theme switch show
  the new palette. Off the UI thread the palette's frozen brush is returned.
- **Tests of the app layer** create the Application for its resources only (`App.RunsStartup = false`): WPF calls
  `OnStartup` of every Application once its dispatcher runs, which would start all of Foretop inside the test run.
- **Release build** (`build\build.ps1`): committed sources only (or `-AllowDirty`, which marks the output), the
  installer signed with the publisher's key (see "Updates: what is trusted"; `-Unsigned` marks the output), `dotnet
  clean`, restore in locked mode against `packages.release.lock.json` (Release only, see `Directory.Build.props`: a
  Debug restore resolves another set of packages), the SDK from `global.json`, a check of the built exe's version,
  and checksums in `sha256sum` form.
- **Installer** (`installer\Package.wxs`): two custom actions without an extension, each one PowerShell command line
  of at most 255 characters whose failure is ignored. `CloseForetop` (before `InstallValidate`) asks the Foretop that
  runs from the install folder to close and waits up to 15 s. `RemoveAutostart` (uninstall only, not an upgrade)
  deletes the `Run` value when it points at the install folder.

## 6. Security and policy

- No game files are written; the game process is only queried for its path.
- No memory access, injection, packet capture or automation.
- No credentials in the source or the repository. The application ID is
  entered by the user and stored with DPAPI.
- Network traffic: the Wargaming API, Wargaming's clan site (the clan IDs of the players in a battle, for the
  league colours; on unless turned off in Settings), the wows-numbers expected-values file, WoWS Karma (the account
  IDs of the players in a battle; only when turned on in Settings, off in a new installation) and GitHub (the update
  check and download). All answers are
  treated as untrusted input: a wrong type or shape means "not available", never an exception to the user.

### Updates: what is trusted

The updater installs an MSI with the user's rights, so it is the most sensitive network path in the app.

- The release description comes from `api.github.com` over https for the repository `herades-sys/Foretop`
  (`UpdateChecker.DefaultRepository`); drafts and pre-releases are ignored.
- The file is downloaded only from `github.com` or `*.githubusercontent.com` over https, and only when the release
  description carries GitHub's SHA-256 digest of the upload. The downloaded file must match that digest before it is
  run (`UpdateChecker.CheckDownload`, `UpdateService.DownloadAsync`). A local file is accepted only with the
  development switch `--update-feed`.
- What this protects against: a damaged or cut-off download, and a download server or proxy that serves another file
  than the one uploaded to the release.
- What the digest does not protect against: someone who can publish releases in that GitHub repository (a taken-over
  account or access token). The digest and the file then come from the same source and match.
- **The publisher's signature** closes that gap (`UpdateSignature`, December 2026). Every release carries
  `Foretop-<version>-x64.msi.sig`: an ECDSA P-256 signature (SHA-256; r and s, 64 bytes, in base64) of three lines of
  text, `Foretop update v1`, the installer's file name and its SHA-256 in lower-case hex. Foretop carries the public
  key (`UpdateSignature.PublisherKey`) and checks the signature **before** it downloads anything
  (`UpdateService.FetchVerifiedAsync`); the download must then match the signed SHA-256. Refused are: a release
  without the signature file, a signature made with another key, a signature of another file or another checksum, an
  installer whose name is not `Foretop-<offered version>-x64.msi` (an old, genuinely signed installer offered again
  as a new version), and any update when the build carries no key. The signature file is read from GitHub like the
  installer and may have 1 KB at most.
- **The private key** is not in the repository and not on GitHub. `build\signing-key.ps1 -New` makes it and writes
  the public half into the source; the key file is kept outside the repository (default
  `%USERPROFILE%\.foretop\release-signing-key.dpapi`, or `-KeyFile` / `FORETOP_SIGNING_KEY`), encrypted with DPAPI for
  the Windows user who made it. `build\build.ps1` signs the MSI with it, checks the signature against the key in the
  source and stops when the key is missing or is another one (`-Unsigned` builds a trial build without it). The
  script refuses to put a key file or an exported copy inside the repository and never overwrites a key file.
- **If the private key is lost** (Windows reinstalled without an exported copy), no update can be signed for the
  installed copies any more. The way out: make a new key (empty `PublisherKey` by hand first, then `-New`), release
  with it, and tell users to install that release by hand once; it carries the new key and updates itself again
  afterwards. **If the key is stolen**, the same has to be done at once, because the thief still needs the GitHub
  account to offer an update, but then nothing else.
- What is still open: the MSI and the exe are **not Authenticode-signed**, so Windows itself cannot tell who built
  them and SmartScreen warns about a downloaded installer. That needs a bought code-signing certificate (cost,
  renewal, identity check) and is not done. Versions up to 1.11.3 do not check the signature. The portable zip is not
  signed; it is never installed automatically.
- The installer runs after Foretop has closed. Foretop notes the version it is installing (`PendingInstall`, in `kv`);
  the next start compares its own version with the note and reports an installation that did not happen, with the
  path of the installer's log.
- A failed check (`UpdateCheckResult.Answered` false) changes nothing: an update found earlier stays offered and the
  hourly timer asks again. The download can be cancelled and ends when the server sends nothing for 30 seconds
  (`UpdateDownload.IdleLimit`).

## 7. Phase plan

| Phase | Content | State |
|---|---|---|
| 1 | Research, this document | done |
| 2 | Solution, game locator, battle watcher, parser, API client + scheduler, cache, stats service | done (47 unit tests) |
| 3 | Live Battle screen: two teams, sorting, filtering, loading states, colours | done; national flags left out (the API has no flag images) |
| 4 | Team comparison + charts, player profile, recent stats, battle history | done 2026-11-14: comparison view, profile page, history (revisit + compare two), statistics page; 50 unit tests |
| 5 | Performance pass, error handling polish, logging review | done 2026-11-14 (see "Phase 5 results"); 53 unit tests |
| 6 | Tests against real battles, verification vs. official API, installer, user docs | done 2026-11-14 except the real-client test (no game on the dev PC; checklist in docs/TESTING.md); 58 unit tests |

### Phase 5 results (Release build, this PC, 2026-11-14)

| | Before | After |
|---|---|---|
| Start to first render | 1.0–1.3 s | 0.76–0.95 s |
| Private memory, battle shown | 103–107 MB | 103–105 MB (managed heap ≈ 20 MB; the rest is WPF/.NET) |
| Idle CPU, settled | 0.26–1.09 % of one core | 0.31 % of one core |
| History, 1000 battles | 24 MB, full re-parse on each visit (≈ 0.6 s) | 3.4 MB, only new or changed battles re-parsed |

Changes:
- **Watcher:** the uninstall-registry scan runs once per session, the folder scan at
  most every 5 minutes, and a running game is tracked through its process handle.
- **Ship icons:** downloaded once into `icons\`, decoded at 72 px wide.
- **Cache:** API responses and saved battle stats are Brotli-compressed (schema v3);
  responses unused for 30 days are pruned at startup (regenerable cache only).
- **Offline:** when the API stays unreachable after retries, the last cached
  statistics are shown and marked "offline data"; names never seen before show an
  explicit error instead of "not found".
- **Robustness:** an unreadable database is moved to `archive\<time>\` (deleted by the cleanup 90 days later) and a
  new one created; one instance per Windows session (a second launch brings the first
  to the front); unobserved task and unhandled exceptions are logged.
- **Theme:** System (Windows' light or dark setting, read at start and when Settings are saved), Dark, Light, Steel,
  Chart Room, Combat Information Center, Deep Navy and Gold, Wardroom and the seasonal Neon Christmas; switchable
  while running; the title bar follows the theme.
- Software rendering (`--software`) saves about 20 MB but costs smoothness, so it
  stays a diagnostic switch rather than the default.

### Phase 6 results

- **Release:** self-contained single-file exe (win-x64, ReadyToRun, uncompressed:
  starts in about 0.57 s vs 0.82 s compressed); per-user MSI (WiX 5, 49 MB) and
  portable zip (61 MB) from `builduild.ps1`.
- **Installer test (Windows 11):** install, launch, uninstall (user data kept),
  reinstall. One uninstall right after running the exe left the file behind (sharing
  violation, most likely a virus scan); a repeat was clean. Documented in the user
  guide.
- **Detection without the game:** a stand-in process named `WorldOfWarships64.exe` in a
  fake install folder plus a written arena file: battle detected about 1 s after the
  write, automatic switch to Live Battle, battle end detected when the process exited.
  This found and fixed a sorting bug (the DataGrid cleared the view's sort when the
  Live page was created after a battle had loaded).
- **Detection check** in Settings (`GameDiagnostics`): game process, folder, replays,
  arena file, API, watcher.

### Open items needing the user

- **A PC with the game installed** to test against real battles. The game is
  not installed on the development PC.

## 8. Ship Intelligence (game-client data)

Read-only, from the installed client; details and verified values in [GAME_DATA.md](GAME_DATA.md).

1. **Extraction, once per game build.** `ShipDataStore.EnsureAsync` finds the newest build. When no cache of that build
   and format exists, it starts `Foretop.exe --extract-ship-data <game> <out>` as a child process at below-normal
   priority (GameParams needs about 950 MB for a few seconds; a separate process gives that memory back). The helper
   reports `progress d t` lines; the UI shows the design's "Reading ship data" state. The result is
   `%LOCALAPPDATA%\Foretop\shipdata\<build>.json.br` plus `<build>-images\preview|icon\<index>.png`. During an update
   the previous build's data stays in use with a banner. While the game installs a build, its file index is not
   complete and `GameFileSystem.Open` falls back to the previous build; nothing read that way is saved under the new
   build's name (`GameDataUnavailableException`), and a cache file is used only when the build recorded inside it is
   the build in its name.
2. **Ship records** (`ShipExtractor`): stock and fully upgraded configuration from the module tree, shells, AA
   (with its zones), torpedoes, secondary guns with reload and shell, consumables, applicable upgrades, armour plates
   and the hull model path. Every gun turret and torpedo launcher is a `GunMount`: the sector it trains through and
   its dead zones from GameParams, and, from `ModelNodes` (`content/assets.bin`), where it stands on the hull and
   which way it faces at rest. Without a readable `assets.bin` the mounts have sectors only and the Armament tab
   shows no drawing.
3. **Armour model on demand** (`ShipDataStore.LoadArmourAsync` → `ArmourGeometry.LoadHull`): opens the file index once
   (0.5 s), then reads the hull's main `.geometry` (Yamato 6,978 triangles in about 80 ms); the last 24 hulls stay in
   memory. `ArmourCanvas` draws them with an orthographic projection and the painter's algorithm, one colour per
   thickness class with simple shading; click selection is a point-in-triangle test from the nearest triangle back.
4. **Own results** (Your ships): `PlayerStatsService` for the account in Settings, joined to the game records by
   `ship_id` (the GameParams `id`).
5. **The page** (`ShipIntelligenceViewModel`, in two files: the data in `.cs`, what the views page and choose in
   `.Pages.cs`). `Head` names the page's head ("List", "Ship", "Picker", "Comparison", "Statistics") and `Body` the
   view under it; the armour and equipment views exist once and serve both the page of that name and the tab of an
   open ship. Every list is a `PagedList` (`Pages`, `FactPages`, `ZonePages`, `ArmourPages`, `UpgradePages`,
   `EquipPages`, `ComparePages`, `OwnPages`). `FiringArcs` draws the hull box with the mounts and the parts of their
   sectors that are free of dead zones (`FreeParts`). The penetration curve of a shell is `Ballistics.Table` at
   steps of 1 km (2.5 km over 16 km of range).

## 9. Replays (minimap player)

The Replays page lists `<game>\replays\**\*.wowsreplay` (header block 0 only, so the list is instant) and plays one
back on the map. Read-only; format details in [GAME_DATA.md](GAME_DATA.md#replays-wowsreplay).

1. **File** (`ReplayFile`): JSON header blocks, then the packet stream: Blowfish-ECB with each 8-byte block XOR-ed with
   the previous plain block, then zlib (BouncyCastle for Blowfish, .NET for zlib). A 13-minute Random battle: 2.0 MB
   file → 6.6 MB of packets, decoded in about 0.3 s.
2. **Entity definitions** (`EntityDefs`): `scripts/entities.xml`, `entity_defs/*.def`, `interfaces/*.def` and
   `alias.xml` from the client. Method and property numbers are computed from them (stable sort by encoded size,
   inherited definitions first), so a patch that adds a method does not break decoding. `BigWorldReader` decodes
   values of any defined type.
3. **Parser** (`ReplayParser`): positions (`Position` for other ships, `PlayerPosition` for the controlled one),
   visibility spans (entity create … leave), `Vehicle.health`/`maxHealth`/`teamId`, `Avatar.receiveVehicleDeath`,
   capture points (`InteractiveZone` with control-point index and owner team), smoke (`SmokeScreen.points`), the battle
   clock (`BattleLogic.timeLeft`), chat (`Avatar.onChatMessage`). Players come from the arena JSON and are linked to their vehicle entity through the
   pickled player list of `Avatar.onArenaStateReceived`, whose keys are found by value (name, vehicle id, account id,
   chat sender id) because their numbering changes between versions.
4. **Map** (`ReplayLibrary`): `spaces/<map>/minimap_water.png` + `minimap.png` (760 px) and the playable square from
   `space.settings` (chunk bounds minus two chunks per side; ±700 on Tears of the Desert). Checked by sampling 8,345
   track points: 0.26 % fall on land at this scale, 2–15 % at 0.8–1.2× or with the axis flipped.
5. **Player** (`ReplaysViewModel`, `ReplayScene`, `ReplayCanvas`): interpolates positions between packets (not across
   gaps over 6 s), draws ships the client could not see hollow at their last known position and sunk ships as a
   cross; 1–40× speed, team lists with health, kill feed by battle clock, chat log and the latest lines over the map.

Failures of the game's own files (index cut short during a game update, definitions missing) are reported as
`GameDataUnavailableException`, apart from failures of the replay. `PersonalEnricher` stops its run on one and writes
nothing, so waiting battles are not marked "the replay could not be read"; notes of that kind written by versions up
to 1.11.3 are tried again. Track points whose time, position or heading is not a finite number are dropped by the
parser, and the player interpolates headings with one remainder operation instead of a loop.

The game's files are read one caller at a time (`ShipDataStore.WithFileSystemAsync`). A replay holds that turn only
while its entity definitions and its map are read; the decoding of the packets, which takes seconds, runs outside
it, one replay at a time (`ReplayLibrary`). `ReplayParser.Parse` takes a cancellation token and looks at it every
4,096 packets, and `ReplaysViewModel` cancels the replay that was being opened when another one is chosen.

Team points and capture progress come from the nested property updates (packet 0x23, `NestedProperty`): the parser
keeps the decoded properties of the battle logic and of every capture point and applies each update to them
(`ReplayData.Scores`, `WinScore`, `WinnerTeam`, `ResultAt`, `ScoreAt`; `ReplayZone.Capture`, `CaptureAt`). An update
it cannot read is counted and named in the replay's warnings; it never fails the replay.

The page (`ReplaysViewModel`, `ReplaysView`) is three blocks in a `FitRow` (list, map, details) with a choice of
part (`ReplayPart`) where one has stepped out; the details are a `FitDeck` of cards, and the kill feed, chat and
ship lists page their own rows. `ReplayTimelineMarks` draws the ships sunk above the slider.

Not decoded yet: shells, torpedoes, planes and ribbons. The large packet at the end of the
stream (type 0x22) is the battle-results JSON with the recording player's own credits and XP; it is not used yet.
