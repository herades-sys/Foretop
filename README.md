# Foretop

A Windows battle monitor for World of Warships. When a battle loads, it shows both
teams with each player's statistics from the official Wargaming API: win rate,
battles, damage, XP, Personal Rating, ship statistics and recent activity, plus team
comparison, player profiles, battle history, your own results and statistics. Ship
Intelligence reads every ship's characteristics and armour model from the installed
game, and the Replays page plays back your replays on the minimap, chat included.

It only reads files the game writes on its own (the battle roster, replays and the
game data). It does not touch the game process, memory or network traffic.

- **Using it:** [docs/USER_GUIDE.md](docs/USER_GUIDE.md)
- **Design and research:** [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
- **Real-game test checklist:** [docs/TESTING.md](docs/TESTING.md)
- **Changes:** [CHANGELOG.md](CHANGELOG.md)

## Screenshots

**Live Battle**: both teams with each player's statistics as the battle loads.

![Live Battle](docs/screenshots/live-battle.png)

**Analytics → My performance**: your own results over any period, with where each value comes from.

![My performance](docs/screenshots/my-performance.png)

**Replays**: play back a replay on the minimap with ship tracks, capture points, kills and chat.

![Replay player](docs/screenshots/replays.png)

**Ship Intelligence**, read from the installed game: the armour model, ship profiles and a database of every ship.

![Armour viewer, 3D](docs/screenshots/armour-viewer.png)

![Ship profile](docs/screenshots/ship-profile.png)

![Ship database](docs/screenshots/ship-database.png)

<sub>Player names are replaced by "Player 1, 2…" and clan tags hidden (`--anonymize`). The My performance picture
shows sample battles; everything else is real game and API data.</sub>

## Download

**[Latest release](https://github.com/herades-sys/Foretop/releases/latest)**: Windows 10/11, 64-bit.

| File | Size | |
|---|---|---|
| [Foretop-1.14.2-x64.msi](https://github.com/herades-sys/Foretop/releases/download/v1.14.2/Foretop-1.14.2-x64.msi) | 58 MB | Installer, for your Windows account only (no administrator prompt), adds a Start menu entry |
| [Foretop-1.14.2-portable-x64.zip](https://github.com/herades-sys/Foretop/releases/download/v1.14.2/Foretop-1.14.2-portable-x64.zip) | 71 MB | Portable: unzip anywhere and run `Foretop.exe` |

Both are self-contained: no .NET install needed. Installing a newer MSI replaces the
old version and keeps your settings and history. From 1.4.0 on, Foretop finds new releases itself and
offers to install them (Settings → About → Updates).

The files are not code-signed, so Windows SmartScreen may say "Windows protected your
PC": click *More info* → *Run anyway*. To check a download, compare its SHA-256
(`Get-FileHash <file>` in PowerShell) with the release:

```
Foretop-1.14.2-x64.msi            DF6B8FFA180DAF5463FAD888CF3882E9B6BCDE116147700E429E1CB6B546E6E5
Foretop-1.14.2-portable-x64.zip   108B4E05BFED2F5E67DA061347E1ED34B25266E2449AE536C8B49C7F48C9CD27
```

## Install

Run the MSI, or unzip the portable version. To build the files yourself, see
*Develop* below; they land in `dist\`.

You also need:

- World of Warships with **replays enabled** (the default);
- a free **Wargaming application ID**: sign in at
  <https://developers.wargaming.net/applications/>, add an application of type
  *Mobile / Standalone*, paste the ID into Settings → API.

## Licence

Foretop is licensed under the [Apache License 2.0](LICENSE). Copyright 2026 herades-sys.

Third-party parts keep their own licences: the .NET runtime and NuGet packages listed with their licences in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which also ships with the app. Foretop contains no game
files or artwork; it reads them from your own World of Warships installation at run time. Foretop is not
affiliated with or endorsed by Wargaming.

## Develop

Requires the .NET 10 SDK on Windows.

```bash
dotnet build
```

```bash
dotnet test
```

```bash
dotnet run --project src/Foretop.App
```

Theme colours come from `docs/themes/themes.json` (`python tools/themes/make_theme_xaml.py` writes the XAML). A theme may add its own colour keys and `"seasonalDecor": true` for the static seasonal details in the main window (Neon Christmas).

Release build (tests, self-contained publish, MSI via WiX 5 from NuGet, portable zip,
SHA-256 list) into `dist\`; the previous `dist\` is moved to `build\archive\`:

```bash
powershell -ExecutionPolicy Bypass -File build\build.ps1
```

The script builds from committed sources only and signs the installer (`-AllowDirty`, `-SkipTests` or `-Unsigned`
give a trial build, marked by `dist\NOT-FOR-RELEASE.txt`), with the .NET SDK named in `global.json` and the package versions recorded in
`packages.release.lock.json`. After changing a package or the SDK, write those files again and commit them:
`dotnet restore Foretop.slnx -p:Configuration=Release --force-evaluate` (and the same for `tools\Foretop.Probe`).
`dist\SHA256SUMS.txt` can be checked with `sha256sum -c SHA256SUMS.txt`.

**Signing.** Installed copies of Foretop install an update only when the release carries the publisher's signature
of the installer. `build\build.ps1` writes it to `dist\Foretop-<version>-x64.msi.sig`: **upload that file to the
GitHub release together with the MSI**, or the update is refused. The key is made once with
`powershell -ExecutionPolicy Bypass -File build\signing-key.ps1 -New`, which puts its public half into
`src\Foretop.Core\Updates\UpdateSignature.cs` (commit that). The private half stays outside the repository, by default
in `%USERPROFILE%\.foretop\release-signing-key.dpapi`, encrypted for the Windows user who made it. Keep a copy off the
PC (`signing-key.ps1 -Export <file>`, back with `-Import <file>`): without the key no further update can be signed.
What the signature protects against, and what to do if the key is lost: `docs\ARCHITECTURE.md`, "Updates: what is
trusted".

The icon is generated by `build\make-icon.ps1`. Version: `Directory.Build.props`.

### Layout

```
src/Foretop.Core     game detection, API client, cache, statistics (no UI)
src/Foretop.App      WPF app (MVVM), themes, charts
tests/Foretop.Tests  xUnit tests of the core
tests/Foretop.App.Tests  xUnit tests of the app layer (view models, services)
.github/workflows/     CI: build and both test projects on every push
installer/             WiX 5 MSI
build/                 release and icon scripts
docs/                  architecture, user guide, test checklist
archive/               replaced files, kept on the development PC only (git-ignored)
```

### Data at runtime

`%LOCALAPPDATA%\Foretop`: `foretop.db` (cache and battle history),
`settings.json` (application ID DPAPI-encrypted), `logs\`, `icons\` (ship icon cache),
`shipdata\` (ship data read from the client, one file per build), `updates\` (the newest downloaded installer; older ones are removed)
and `archive\` (a damaged database is moved there and deleted 90 days later; monthly log zips).

Foretop has no server and collects nothing. Other players' data (names, snapshots, battle rosters, clan members) is
deleted after 90 days and saved API answers after 30 days without use (`PrivacyCleanup`, `ApiCache.Prune`); your own
results stay. Details: [User Guide, Privacy](docs/USER_GUIDE.md#11-privacy-and-fair-play).

### Developer switches

These exist only in a Debug build and in a build made with `-p:DevSwitches=true`
(`dotnet build src/Foretop.App -c Release -p:DevSwitches=true -o <folder>`). The released exe does not contain them:
it ignores them and names them in its log. `--data-dir`, `--minimized`, `--software` and `--anonymize` work in every
build.

```bash
Foretop.exe --open path\to\file.wowsreplay --page Live --snapshot out.png --wait 3
```

`--snapshot` renders the window to a PNG and exits (UI checks without the game; also
skips the single-instance guard). Also: `--profile <name>`, `--compare`,
`--open-latest-history`, `--scroll <px>`, `--light`, `--switch-theme <Dark|Light>`, `--startup-screen` (show it in a development run), `--startup-snapshot <png>`
(save the startup screen once its checks are done),
`--diag` (logs memory every 30 s), `--software` (software rendering).
Ship Intelligence (applied once the ship data is loaded): `--ship <name>`,
`--compare-ships "A;B;C"`, `--ships-section <Database|Armour|Statistics|Comparison|Equipment>`,
`--ship-tab <Overview|Armament|Armour|Equipment|Performance>`, `--armament-part <Guns|Shells|Defences>`, `--shell <AP|HE|SAP>`,
`--armour-view <Profile + plan|Side|Top|Bow|3D>`, `--plate <key|thickest>`, `--citadel-only`, `--armour-table`,
`--armour-part <Model|Layers|Plate>`, `--equipment-part <Upgrades|Modules>` (the part a narrow window shows),
Settings: `--settings-section <General|Appearance|Api|Interface|Data|Detection|About>`, `--settings-page <n>`,
`--settings-checks` (the detection check's lines from the game files alone, without its question to the API).
Clans: `--clan-sample` (made-up clans in place of the Wargaming API for this run, nothing stored) with
`--clan-sample-open`, `--clan-sample-tracked`, `--clan-sample-fail`, `--clan-sample-loading`;
`--clans-list <Results|Tracked>`, `--clan-tab <Members|Joined|Left|About>`. `--clan-search` and `--clan` without
`--clan-sample` ask the Wargaming API. Replays: `--replay-part <List|Map|Details>`.
Analytics: `--analytics-area <Performance|Ships|Tiers|Overview|Comparison>` (the tab),
`--analytics-part <Summary|LastBattle|Trends|Battles|Periods|BestShips|PerShip|CompareShips|Tiers|CompareTiers|PrTrend>`,
`--analytics-filters` and `--analytics-ships` (open the Filters menu, the ship list), `--analytics-table` (the tables
in place of the bars), `--analytics-compare-all` (ticks every ship of the comparison), `--analytics-sample` (writes
an invented result for each recorded battle without one; only together with `--data-dir`, never into your real data).
`--account <name>` (session only, not saved).
Others: `--data-dir <folder>` (use another data folder, so test runs never touch your real settings and database),
`--anonymize` (player names → "Player 1, 2…", no clan tags; for screenshots), `--stats-filter <min tier>`, `--stats-mode <Random|Ranked|Coop|Operations|Battle>`,
`--hide-columns "XP,ACCOUNT LINE"` (Live Battle columns and row lines off for this run, not saved), `--account-first` and `--ship-first` (the account line above or below the ship line for this run, not saved), `--column-picker` (open the Columns list), `--filters-menu` (open the Filters menu), `--info-panel` (open the sources and colour key), `--find "text"` (fill the find box), `--as-live` (with `--open`: treat the file as the battle running now; it is recorded in the data folder's history like a real one), `--fail-rows` (show one row a team as a failed lookup), `--history-find "text"` (fill the find box of Battle History), `--history-compare` (compare the two battles at the top of Battle History), `--select-player <n>` (open the card of the nth row of your team; negative: of the enemy team), `--replay <path|latest>` (any folder), `--replay-time <s>`, `--replay-debug`, `--replay-full`, `--replay-zoom <z>[,x,z]`,
`--render-minimap <WxH,…> <folder>`, `--window <WxH>` (may exceed the monitor), `--analytics-source <Account|Recorded>`, `--analytics-tiers 8,10`,
`--analytics-min 20`, `--analytics-class Battleship`, `--player-search <text>` (makes the search: with an application ID in the data folder this asks the Wargaming API), `--player-search-id` (the text is an account ID), `--player-search-all` (on all servers), `--player-filter <battles>,<win rate>`, `--player-search-tick <n>` (tick the first n players for the comparison), `--dashboard-players <MetMost|Viewed|Searched>`, `--profile-tab <Overview|Ships|BestShips|Battles>`, `--profile-range <Last28Days|Stored>`, `--compare-players <name>,<name>` (Analytics, Player comparison, on the server of Settings; asks the Wargaming API like `--profile`), `--compare-part <Statistics|Charts|Ships>`, `--clan <tag>`, `--clan-search <text>`, `--soak <minutes>` (long-session test, needs
`--data-dir`), `--update-feed <json>`,
`--update-panel`, `--enrich-now`, `--sidebar-collapsed`, `--ship-filter 8,10,BB`, `--best-tiers 8,9`, `--best-min 50`, `--font <family>`, `--text-scale <1.25>`.

Foretop is not affiliated with or endorsed by Wargaming. World of Warships is a
trademark of Wargaming. Personal Rating expected values: wows-numbers.com. Karma: WoWS Karma (wows-karma.com).
