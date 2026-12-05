# Real-game test checklist

A checklist for a session with a real World of Warships client. The automated tests and the checks listed below do
not replace it: run it on the PC you play on after a larger change. It takes about three battles.

## Already verified without the game

- Live Wargaming API (EU) with a real application ID; values match the raw API for
  sampled players. The same ID works on NA and Asia.
- A real 22-player roster: 23 requests and 3.2 s with an empty cache, 0.1 s cached.
- End-to-end detection with a stand-in process named `WorldOfWarships64.exe` in a fake
  install folder: battle noticed about 1 s after the file was written, app switched to
  Live Battle by itself, battle end detected when the process exited.
- MSI install, run, uninstall (user data kept) and reinstall on Windows 11.
- 562 tests of the core in `tests\Foretop.Tests` (parser, PR, scheduler, cache, offline fallback, history,
  diagnostics, results, replays, game data, settings, database, updates and their signature, log archive, privacy
  cleanup, tier and class texts, clan leagues, row and column layout of Live Battle, the six-step rating scale, the lists of favourite and viewed players and of searches) and 258 of the
  app layer in `tests\Foretop.App.Tests` (update service, Analytics, replays, ship pages, error handling, page states,
  keyboard, theme colours, the question window, value converters, league colours in every theme, the text size of
  every kind of list, tooltip and menu, the layout of the Live Battle page and what it shows between battles, the battle page under Battle History with Delete, the player card, the Dashboard and its panels, the list of Battle History with its filters, pages, import, export and delete, Player Search with a stand-in for the Wargaming API, the lists of Player Profiles and of the Dashboard, the tabs of a profile, the player comparison and the ticks of Player Search that lead into it, the pages of Ship Intelligence, the sections of Settings, the Clans page with a stand-in for the Wargaming API, the Replays page, and the tabs, parts, tables and paging of Analytics). `dotnet test Foretop.slnx -c Release` runs both; so does the GitHub Actions workflow on
  every push.
- With the game installed on the development PC (December 2026, build 13699633): ship data read from the client, a
  real 24-player replay parsed with all players linked, and the pages rendered at 1080×600 and at 150 % text size
  with a build that has the development switches. With 1.12.1: the same replay opened in
  the Replays page, Live Battle rendered in all six themes, Battle History and the Ship Database at 1080 px, and the
  question window at 100 % and 150 %.
- An update from one signed release to the next, from an installed copy (2026-12-03): Foretop 1.12.0, installed with
  the MSI, found 1.12.1, downloaded the installer, checked its signature, installed it and started again as 1.12.1.
  The log has the lines "downloaded and verified" and "Update to 1.12.1 installed" four seconds apart.
- The update to the redesign, from an installed copy (2026-12-05): Foretop 1.12.1, installed with the MSI and
  started on a copy of the real data folder (`--data-dir`), found 1.14.1 at its first check, showed the release
  notes, and after "Install and restart" downloaded the installer, checked its signature, installed it and started
  again as 1.14.1, 16 seconds after the click. The installer log ends with status 0; the log has "downloaded and
  verified", "Installing update 1.14.1" and, at the next start on that data, "Update to 1.14.1 installed". 1.14.1
  opened the database and settings last written by 1.12.1 without a warning. The button was pressed through
  Windows UI Automation, not with the mouse.
- Clan tags in league colours (2026-12-04, EU, a development build): the roster of a real 24-player battle opened
  from its replay file and looked up live. 20 clans asked at Wargaming's clan site, 10 of them in a league; the
  league of each of the 20 was compared with the colour the clan site's own search gives the clan, and Live Battle
  was rendered in all six themes. The same battle again: no request, from the cache.
- Lists at a text size of 150 % (2026-12-04, a development build, one 1920×1080 screen at 100 % Windows scaling):
  `TextScaleTests` opens the column list of Live Battle, a drop-down list, the ship list of Analytics, the name
  suggestions of the profile search, a tooltip and a right-click menu in a window scaled like the main window and
  measures each. Before the fix the first four measured 2.25, afterwards all six 1.5. On screen: the column list and
  the Mode drop-down of Live Battle were opened at 150 % and have the size of the text around them; with the window
  reaching past the right edge of the screen, the column list moved left and stayed whole.
- The rebuilt Live Battle page (2026-12-05, a development build, one 1920×1080 screen at 100 % Windows scaling, the
  roster of a real 12 v 12 battle opened from its replay file): rendered maximised at a text size of 100 %, 125 % and
  150 %, at 1300×800, 1500×850 and 1080×600, in the Dark, Light and Chart Room themes, in compact mode, with one line
  a row, with a statistics filter set, as Comparison and between battles. At 150 % all 12 rows of both teams
  are on screen with WR, DMG, PR and KARMA; at 100 % and 125 % with every column. The Filters menu and the Columns
  list were opened on screen at 150 %, and a drop-down list opened inside the Filters menu without closing it.
  `LiveBattleLayoutTests` lays the page out at 1064 × 620 units (that screen at 150 %) and at 1700 × 900; with the
  row height or the mirror order broken on purpose, three of its tests fail.
- The other rebuilt pages (2026-12-05, a development build, one 1920�1080 screen at 100 % Windows scaling, Dark theme):
  Dashboard, Battle History with the battle page, Player Search, Player Profiles, Player comparison, Ship
  Intelligence (database, ship profile with its tabs, armour viewer, comparison, equipment, your ships), Replays,
  Clans, Settings and Analytics were rendered at 1240�700 and at 1080�600, most of their parts also at 1080�600 with a
  text size of 150 %, and the pictures looked at: no page scrolls, no row or card is cut, and what has no room turns
  pages or steps out behind a choice. At 1080�600 and 150 % little is left of some pages: the map of Replays is about
  140 px high, the Analytics summary shows two figures a page. Data: recorded battles and replays of the development PC with player names replaced; Clans
  with made-up clans (`--clan-sample`); the parts of Analytics that need results with invented ones
  (`--analytics-sample`, in a separate data folder). The layout tests of each page (for example `ShipPagesTests`,
  `AnalyticsPagesTests`, `SettingsSectionsTests`, `ClansPageTests`, `ReplaysPageTests`) lay the pages out without a
  screen and check the paging.

## Not yet checked by hand (December 2026 audit, P2)

These changes are covered by automated tests or were built and inspected, but nobody has done them in the real
setting yet:

| What | How to check |
|---|---|
| Ranked statistics as the sum of solo and division battles: the requests were tried against the live API (see below), but the account used has no ranked battles in a division, so a sum with division battles in it was only seen in the automated tests | Open the profile of a player who plays Ranked in a division: the Ranked battle count must be the player's whole Ranked total (solo and division together), as the game's own profile shows it |
| Uninstall removes the "Start with Windows" entry | Install the MSI, turn on *Start with Windows*, uninstall, look for `Foretop` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` |
| A newer MSI run by hand closes the running Foretop | Install, start Foretop, run a newer MSI: Foretop closes and the install finishes without a "files in use" question |
| A battle that starts while the API is unreachable gets its result later | Start a battle with the network cable out for the first minute |
| A real Windows time-zone change between recording a battle and opening its replay | Change the time zone, open the replay, check Battle History for a second entry |
| Error box, repeated errors, "Back to current battle", Enter on tables, theme switch colours | By hand in the running app |
| The refusal of an unsigned update, from an installed copy (the update from a signed release is done, see above) | Needs a release published without its `.sig` file: the installed copy must say "The update was not installed: the release carries no signature of Foretop's publisher." In tests this runs up to the point where Foretop would close (`UpdateServiceTests`), with local files in place of GitHub |
| A ranked battle waiting for its result when this version starts for the first time is closed with "No result" and the reason in its tooltip | Covered by `RankedBaselineGuardTests`; by hand only with a database from 1.11.3 that has such a battle |
| A battle played with a hidden profile shows "No result: your profile is hidden, …" | Covered by `BattleResultLifecycleTests`; by hand: hide the profile in the game's account settings, play a battle |
| Choosing another replay while one is still being opened stops the first | Covered by `ReplayTests` for the parser; by hand it needs two replays in the folder (the development PC has one): click one, then the other at once |
| The questions in Foretop's own window (closing during a battle to install an update, opening a file, saving the CSV) | The window was rendered at 100 % and 150 % and its answers are tested; by hand: answer each with the mouse, Enter and Esc |
| Battle types Co-op and Operation are named correctly (audit B-08) | Needs a `tempArenaInfo.json` or replay of one real Co-op battle and one Operation; the development PC has only a Random battle |
| Lists at a large text size on the PC that reported it (1.13.0: the column list of Live Battle too large and cut off at 150 %) | With the fixed version on that PC: Settings → Text size 150 %, window maximised, open **Columns** in Live Battle, a drop-down list, **Ships** in the Analytics filters and type three letters in Player Profiles. Each list must have the size of the text around it and be whole. The last two were measured by `TextScaleTests` only, not looked at on screen; a screen with Windows scaling above 100 % was not available |
| The rebuilt Live Battle page during a battle in the game (statistics arriving row by row, the LIVE badge, "Back to current battle") | Play a battle with the page open; so far only the roster of a replay file was shown, with statistics from the cache |
| The rebuilt Live Battle page on a PC set to a text size of 150 % by its user, and with Windows scaling above 100 % | Maximise the window: both teams must be on screen without scrolling. Measured on the development PC only (100 % Windows scaling, text size set by a development switch) |
| The rebuilt Live Battle page with the mouse and the keyboard: the Filters menu (class chips, drop-down lists, Reset, Esc), Tab order of the toolbar, sorting by a column header in the mirrored table | By hand in the running app; opening the menus and one drop-down list was checked on screen, the rest not |
| The rebuilt Live Battle page in battles with fewer or more than 12 players a team, and in Co-op, Operations and Ranked (no PR column) | Needs such battles or their replay files; the development PC has one 12 v 12 Random battle |
| Clan tag colours during a battle in the game, and beside the game's own colours | Play a battle and compare a few tags with the game's team list (Tab); the tooltip of a coloured tag must name the league. Checked so far from a replay file's roster, not while a battle ran. A clan in the Hurricane League was not in that battle; its colour is covered by the tests and the theme check only |
| Clan tag colours while a Clan Battles season runs | The check of 2026-12-04 fell between two seasons. During a season, compare a clan that has just changed league: the colour follows within 12 hours (Refresh after "Mark cache stale" at once) |
| The rebuilt pages (Dashboard, Battle History, Player Search, Player Profiles, Ship Intelligence, Replays, Clans, Settings, Analytics) with the mouse and the keyboard: menus and pop-ups (the Analytics Filters menu, its ship list, the **Lines** list of PR over time), dragging the 3D armour view, the replay timeline, Tab order | By hand in the running app; the pages were rendered and looked at, and the view models are tested, but nobody has clicked through them |
| The rebuilt pages in the themes other than Dark, on a PC set to a text size of 150 % by its user, and with Windows scaling above 100 % | Switch the theme and the text size in Settings and open each page: nothing may be cut or scroll. Only Live Battle was rendered in several themes |
| The Clans page with a real clan (search, open, track) | Search a clan and open it: figures, members, joined and left must match the clan's page at Wargaming. Rendered with made-up clans only, apart from one search |
| Team points and capture progress in the Replays page for modes other than Domination | Open a replay of an Epicenter or Arms Race battle; the development PC has Domination only |
| Analytics with real recorded results in every part (Last battle, Trends, Battles, Compare periods, PR over time) | Play a few battles with Foretop running and open each part; rendered with invented results in a scratch data folder |

## Checked against the live API (2026-12-03, EU)

The requests of `WgApiClient` for the other game modes, sent with a real application ID for one account:

| Request | Answer |
|---|---|
| `account/info` with `extra=statistics.rank_solo,statistics.rank_div2,statistics.rank_div3,statistics.pve,statistics.oper_solo,statistics.oper_div,statistics.oper_div_hard` | `ok`; every block is in `statistics` under its bare name (`rank_div2`, ...) with `battles`, `wins`, `damage_dealt`, `xp`, `frags`, `survived_battles` |
| `account/info` with the shorter `extra` of the battle results | `ok`, the four blocks besides `pvp` |
| `account/info` without `extra` | `ok`, but no `rank_solo`, `rank_div2` or `rank_div3`: they come only when asked for |
| `ships/stats` with the app's `fields` and `extra=rank_solo,rank_div2,rank_div3,pve,oper_solo,oper_div,oper_div_hard` | `ok`; every ship carries all seven blocks with the requested fields |
| Controls: `account/info` with `extra=statistics.rank_div9` or the bare `rank_div2`; `ships/stats` with `rank_div9` or the prefixed `statistics.rank_div2` | `407 INVALID_EXTRA` (`INVALID_FIELDS` for the unknown ship block): the API does reject a name it does not know, and the two methods do spell their extras differently |

## Release build

`build\build.ps1` (see the README) stops when there are uncommitted changes, when the signing key is missing or is not
the one whose public half is in the source, when the recorded package versions do not match
(`packages.release.lock.json`) or when the built exe does not carry the version in `Directory.Build.props`. It writes
the installer's signature to `dist\Foretop-<version>-x64.msi.sig` and checks it against the key in the source; that
file must be uploaded to the release with the MSI. A signature made by the script is also part of the tests
(`UpdateSignatureTests`), so what the script signs is what the app accepts.
After changing a package version or the .NET SDK (`global.json`), write the lock files again and commit them:

```
dotnet restore Foretop.slnx -p:Configuration=Release --force-evaluate
dotnet restore tools\Foretop.Probe -p:Configuration=Release --force-evaluate
```

## On the gaming PC

Install (MSI or portable zip), add the application ID, then:

| # | Step | Expected | ✓ |
|---|---|---|---|
| 1 | Settings → **Run check** with the game closed | Game folder ✓ (found automatically), Replays ✓, API ✓ | |
| 2 | Start the game, stay in port, Run check again | Game running ✓; Battle file "i" | |
| 3 | Enter a **Random battle** | Within ~2 s: Live Battle, LIVE badge, map and both teams listed | |
| 4 | Look at your own row | Bold name, your ship, highlighted row | |
| 5 | Wait ~5 s | Win rates, PR and ship stats filled for everyone except hidden profiles | |
| 6 | Pick 2–3 players, compare with their profile on wows-numbers or the official site | Battles, win rate, damage match (PR within a few points — expected values update daily) | |
| 7 | Battle ends, back in port | LIVE badge goes away; table stays until the next battle | |
| 8 | Next battle | Table replaced by the new battle | |
| 9 | **Co-op** or an operation, if you play them | Bots marked "Bot"; humans loaded | |
| 10 | Ranked or clan battle, if available | Title shows the battle type | |
| 11 | Battle History | The battles appear; double-click shows the roster | |
| 12 | Leave Foretop running for a session | No slowdown; Task Manager shows roughly 0 % CPU while idle | |

## If something fails

Note the step, then send:

- `%LOCALAPPDATA%\Foretop\logs\foretop-<date>.log` (no secrets in it: the
  application ID is never logged);
- the output of **Run check**;
- if possible a copy of `<game>\replays\tempArenaInfo.json` taken during a battle
  (only player names and ship IDs).

Things most likely to differ on a real client, and what Foretop does about them:

- **File in a version subfolder** (`replays\<version>\`): searched as well.
- **Game started as administrator**: Foretop sees that it runs but cannot read its path; the folder then comes from
  Settings or the known install folders, and the check says so.
- **A client that never writes the file**: the check shows "No tempArenaInfo.json"
  during a battle; replays are then probably off.
