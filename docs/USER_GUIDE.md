# Foretop user guide

Foretop shows statistics for every player in your World of Warships battle, the
moment the battle loads. It runs beside the game and changes nothing in it.

## 1. Install

Pick one:

- **Installer** — run `Foretop-<version>-x64.msi`. It installs for your Windows
  account only (no administrator prompt) into `%LOCALAPPDATA%\Programs\Foretop` and
  adds Foretop to the Start menu. Uninstall from *Settings → Apps*; that also removes Foretop's
  "Start with Windows" entry. A newer installer run by hand asks a running Foretop to close first.
- **Portable** — unzip `Foretop-<version>-portable-x64.zip` anywhere and run
  `Foretop.exe`.

Nothing else is needed; .NET is built in. Windows 10 or 11, 64-bit.

Your settings, cache, battle history and logs live in `%LOCALAPPDATA%\Foretop` and
stay there when you uninstall or update.

## 2. First start

1. **Get a Wargaming application ID** (free, two minutes):
   sign in at <https://developers.wargaming.net/applications/> with your game
   account, click *Add application*, choose type **Mobile / Standalone**, save, and
   copy the 32-character ID.
2. In Foretop open **Settings** (it opens on **API** while no ID is saved), pick
   your **server region**, paste the ID, click **Test** (it should say "✓ OK — game
   version …"), then **Save**.
3. **Replays must be enabled in the game** (it is the default). The game only
   writes the battle roster while replays are on.
4. Open **Settings → Detection check** and click **Run check**. Every line should
   be ✓ or "i".

The game folder is found automatically from the running game. If it is not, set it
in Settings → General → Game folder (the folder that contains `WorldOfWarships.exe` and
`replays`).

**Sidebar**: **Collapse** at the bottom of the sidebar (or Ctrl+B) shrinks it to the page icons; hover an icon
for its name. Foretop remembers the choice.

## 3. Live Battle

Start the game and enter a battle. Within a second or two Foretop switches to
**Live Battle** and fills both teams.

Between battles the page says what the game is doing: *Waiting for a battle* (the game runs), *The game is not
running*, *Game folder not found* (with **Choose the game folder**, which opens Settings) or *Battle detection is
off* (with **Open settings**). The line below names the last recorded battle (map, battle type, how long ago and,
where statistics were recorded, the strength estimate as your team : enemy team); **Open** shows its teams again.
Without an application ID a notice at the top has an **Add application ID** button; a roster is still shown from
the game's files, only its statistics are missing.

The page shows a whole battle without scrolling, also at a large text size:

- **Header line**: the map, where the roster comes from (LIVE, From file), the battle type, the tiers
  in the battle and the team size, then date, server and client version. On the right: **Comparison**, **Refresh**
  and **Open replay…** (and **Back to current battle** while a battle runs and another roster is on screen).
- **Strip below it**: each team's average PR, win rate, damage and battles on either side of the estimated strength
  split. Hover a side for how many players the averages count. Figures that have no room step out; PR and win rate
  go last.
- **Team tables**: your team on the left, the enemy team on the right as its mirror image, so the statistics of both
  teams meet in the middle of the page. Each player is one row: name and clan, ship (icon, class, tier, name), then
  battles (BATTLES), win rate (WR), average damage (DMG), average XP (XP), Personal Rating (PR), karma (KARMA, from
  WoWS Karma) and the last 7 days.
- **Two lines in every cell**: the upper, larger line, marked ACCT, is the whole account in the selected mode, in
  every ship; the lower line, marked SHIP, is the player in the ship of this battle. PR of the upper line stands on
  a tinted field in the colour of its rating. Karma and the last 7 days are one value per player. (**Columns** can
  put the ship line on top instead; see below);
- win rate and battles appear first, then PR and ship stats, then the rest;
- **hover** a row for the full breakdown and where each number comes from;
- **double-click** a player for their profile in Foretop; right-click for the
  official profile, wows-numbers, WoWS Karma or the player's clan.

**Karma** is the player's in-game karma as WoWS Karma (wows-karma.com, a community site) reports it; negative karma
is red. The tooltip adds the site's own karma and its performance, teamplay and courtesy ratings, which come from
players' posts there. "—" means WoWS Karma does not know the player (or they opted out there) or could not be reached;
it never stands for 0. Values are reused for 6 hours. The lookup sends the account IDs of the players in your battle to
WoWS Karma, so it is off until you turn it on: Settings → Interface → *Show karma from WoWS Karma* (an installation from
1.11.3 or earlier keeps it on unless you turned it off).

**Clan tags** have the colour the game gives them for the clan's league in Clan Battles:

| Tag colour | League |
|---|---|
| purple | Hurricane League |
| green | Typhoon League |
| gold | Storm League |
| silver | Gale League |
| bronze | Squall League |
| grey | the clan has not played Clan Battles, or the league is not known |

The row's tooltip names the league, so the colour is never the only sign. As in the game, it is the league the clan
reached in its latest season, also between two seasons. The dark themes use the game's own colours; Light and Chart
Room use darker colours of the same hues. The league is not part of the documented Wargaming API: Foretop asks
Wargaming's clan site (clans.worldofwarships.eu, .com, .asia) once per clan in the battle and reuses the answer for
12 hours. Only the clan IDs are sent. When that site cannot be reached, or Wargaming changes it, the tags stay grey
and nothing else is affected. Settings → Interface → *Colour clan tags by Clan Battles league* turns the lookup off; that
applies from the next battle or **Refresh**. A recorded battle keeps the colours it had.

**Colours**

| | Red: weak | Orange: below average | Yellow: average | Green: strong | Teal: very strong | Purple: exceptional |
|---|---|---|---|---|---|---|
| Win rate | < 46 % | 46–49 % | 49–52 % | 52–56 % | 56–60 % | ≥ 60 % |
| Personal Rating | < 750 | 750–1100 | 1100–1350 | 1350–1750 | 1750–2100 | ≥ 2100 |
| Damage vs. expected for the ships played (DMG, account line), or for this ship (DMG, ship line) | < 70 % | 70–90 % | 90–110 % | 110–130 % | 130–150 % | ≥ 150 % |

The same six steps are used on every page and in every theme. Win rates from fewer than 10 battles (5 in the last
week) stay grey, because they say little; so do ship damage and ship PR from fewer than 10 battles in the ship. (Up
to 1.13 there were four steps, and an account's win rate was coloured only from 50 battles.)

**Find.** The box "Find a player, ship or clan" above the tables keeps only the rows whose player name, clan tag or
ship contains the text; the team averages and the strength estimate stay those of the whole teams. Beside a name
there can be one mark: **You** (your own ship), **Hidden** (the profile is hidden) or **Few battles** (fewer than 20
battles in this ship, so its ship line says little yet). In the strip a small arrow marks the higher of the two
teams' averages.

**Player card.** Select a player (click the row, or move with the arrow keys) and a card opens over the other
team's side of the page, so the selected row stays in view. It shows the same figures as the row, laid out to read:
the team, others of the same clan in this battle, the ship, the year the account was created, the clan's Clan
Battles league, the Personal Rating in this ship with its step in a word, and a table of *ship* against *account*
(battles, win rate, average damage and XP, ships destroyed per battle, survived, Personal Rating). While a
statistics filter is set, the account column counts the filter's tiers, as in the table. *Seen by Foretop* lists
the player's battles of the last 7 and 28 days where Foretop saved their statistics before (Wargaming publishes no
recent statistics, so there is no day-by-day chart for other players). *Most played ships* appears for a battle
that was loaded in this session. The links open the official profile, wows-numbers, WoWS Karma or the clan;
**Open full profile** the profile in Foretop; **Copy name** puts the name on the clipboard. Close the card with ×
or Esc.

**Failed · Retry.** When one player's statistics could not be loaded (the API did not answer, say), the row says
*Failed*; **Retry** beside it, or *Load statistics again* in the row's right-click menu, asks for that player again
and leaves the other rows alone. A battle opened from the history shows the statistics recorded at the time, so
it has no Retry; **Refresh** loads current statistics for everyone.

**Export** (top right) saves the roster on screen as a CSV file: team, player, clan, ship, tier, class, the ship
values and the account values as the tables show them, karma and the state of the row. Numbers are written with a
decimal point. The file is yours: Foretop's clean-up of other players' data after 90 days does not reach it. The
small **i** button beside Columns shows where the numbers come from and what the six colours mean. While statistics
are being fetched, a thin bar runs along the lower edge of the team strip.

**Sort and filters** stand above the tables. In a wide window every control is in view there: **Sort**, the
**class chips**, **Ship tier**, **Mode**, **Statistics** and **Remember**. Where
they have no room, all but Sort fold into one **Filters** button that says what is set ("Random · Tier VIII+ ·
all classes") and opens them as a menu. A dot on the button means rows are hidden or statistics narrowed;
**Reset** in the menu clears that (the mode stays).

**Everything fits.** The columns take the width they need, both teams use the same widths, and the rows share the
height of the window: 12 players a team are on screen without scrolling on a 1920 × 1080 screen up to a text size of
150 %. When the window gets narrower:

1. the ship moves under the player's name (the column is then headed PLAYER · SHIP);
2. statistics step out in this order: 7 days, XP, battles, karma, damage. Win rate and PR always stay.

The **Columns** button then shows a dot, and its list says which ticked columns have no room right now. They return
when the window is wider, and their values are always in the row's tooltip. If even then a name does not fit, it ends
in "…" and the tooltip shows it in full. Only in a window too low for 12 rows of two lines (below about 640 units of
height) do the tables scroll.

**Columns** (right, above the tables) chooses what the tables show. *Statistics*: tick or untick battles, win rate,
damage, XP, PR, karma and the last 7 days. *Lines in each row*: **In this ship** and **Whole account**; one of the
two always stays. **Whole account first**, ticked unless you untick it, puts the account line on top as the large
one and the ship line below it; unticked, the ship line is the upper, large one, as it was up to 1.14.2 (it matters
only while both lines are shown). Right-clicking a column header opens the same list. Player and ship always show. The choice is kept
for the next start; the button reads "Columns 5/7" with five statistics ticked, and **Show all** brings everything
back. A ticked column can still be left out when it has no data (PR outside Random battles, karma with the lookup
off, XP and 7 days in compact mode) or when the window is too narrow. Up to 1.13 the ship's statistics were four
columns of their own (SHIP BTL, SHIP WR, SHIP DMG, SHIP PR): if you had hidden all four, the ship line is off after
the update; a single hidden one shows again as part of the ship line.

**Mode** (above the tables, or in **Filters**): which battles the columns count. **Random** (the default),
**Ranked**, **Co-op** or **Operations**; **Battle's mode** follows the battle on screen (Ranked statistics in a ranked
battle, and so on; Random for battle types the API has no statistics for, such as clan battles). The Filters button
names the mode, and Foretop remembers the choice.

- Both lines of every column follow the mode, and so do the tier filter and the team averages. Ranked counts solo
  ranked battles; Operations adds up solo, division and hard division.
- PR (both lines) and the last 7 days exist for Random battles only, so the tables leave those columns out in other modes.
  The strength estimate stays on Random-battle PR.
- Operations: the API reports battles, wins, XP and survival, but no damage or kills, so DMG shows "—".
- Win-rate colours apply to Random and Ranked; in Co-op and Operations nearly everyone wins, so win rates stay grey.
- Battles saved by older Foretop versions have Random statistics only; Refresh loads the other modes.

**Statistics filter** (**Statistics** above the tables, or in **Filters**): count only each player's battles in ships of a minimum tier, so accounts
with thousands of low-tier battles are not flattered by them. Choose **All tiers**, **Tier V+** … **Tier X+** or
**Tier XI only**:

- Battles, win rate, damage, XP and PR are recalculated from the player's official per-ship statistics: the totals
  of every eligible ship are added up, then divided (win rate = wins ÷ battles, average damage = damage ÷ battles,
  and so on; never an average of per-ship averages). PR uses the same formula and expected values, over the same ships.
- **A set filter replaces the account line.** The account line of every cell then shows the filtered values in place
  of the whole account, and is marked with the filter ("VIII+") in place of ACCT. With **All tiers** it is the whole
  account again. The ship line is never filtered: it is that one ship. Team averages and the strength estimate follow
  the account line. (Up to 1.13 a switch chose Overall, Filtered or Both; it is gone, and a filter that was set to
  Overall or Both now shows filtered values.)
- Hover a player for both blocks: the whole account and the filtered values, with kills, survival and kills/deaths.
- The 7-day column has no per-tier split (it comes from Foretop's own snapshots of the account totals) and shows
  "—" while filtered values are shown. Ships whose tier is unknown (removed from the game) are left out and counted
  in the tooltip.
- Switching is instant and needs no extra requests. **Remember** keeps the choice for the next start; otherwise
  Foretop starts with all tiers.
- Battles recorded before Foretop 1.5.0 have no filtered values ("—"); **Refresh** loads them. **Comparison** (top right; click it again for the tables) shows the teams' averages side by side, their
composition and an estimated strength split. The estimate summarises past
performance; it is not a prediction of the result.

**Open replay…** shows the teams of any `.wowsreplay` file, without the game.

**Refresh** fetches fresh statistics and ignores the cache. Your own row needs no Refresh: when a battle starts,
your own statistics are fetched again, so the battles you have just played are counted (a battle you left early is
counted once it has ended on the server).

## 4. Player Profiles

Type a name (suggestions appear after three letters) or double-click a player in a
battle. A player opened from a recorded battle is looked up on that battle's server.

An open profile has the player's name, clan and server at the top, with the favourite star and these buttons:
**Compare** (puts the player into the player comparison of Analytics), **Refresh** (fresh statistics, ignoring the
cache), **Export** (saves the ships listed on the Ships tab as a CSV file), **Official profile** and
**wows-numbers** (open the player's page there), and a small menu with **Copy name** and **Copy account ID**. In a
narrow window all of them are behind **More**. The arrow left of the name leads back to the lists and the name box.
Your own profile is fetched from Wargaming each time it opens; other players' profiles are reused for the cache time.

Under the head is a strip of tiles: victories, defeats, win rate, average damage, Personal Rating (with the step of
the rating scale in a word), frags, experience, survival, planes destroyed and Ranked battles. Point at a tile to
read where its figure comes from. Tiles that do not fit the window step out.

The rest of the page is one of four tabs:

- **Overview**: charts of win rate, average damage and battles, recent activity (the last 7 and 28 days) and the
  share of battles by ship class and by tier. The charts have one point for each day Foretop looked at the player
  (Wargaming offers no history), so they start with the second day; **Last 28 days** or **Stored history** chooses
  how far back they go. An account for which Wargaming reports no Random battles has a line above the figures that
  says so: the page is about Random battles, so everything on it is empty then. **Official profile** opens the same
  account at Wargaming.
- **Ships**: every ship the player has battles in. The table shows as many ships as the window is high; the arrows
  under it, or Page Up and Page Down, turn the pages, and a click on a column header sorts all ships. The find box
  looks for a ship's name, **Minimum battles** leaves out ships played less, and the tier and class buttons work
  as described below. The chart beside the table sets win rate against battles for the ships listed. Double-click
  a ship to open it in Ship Intelligence.
- **Best ships**: the ranking described below.
- **Battles together**: the battles you recorded with that player (the tab names their number), sortable by time,
  battle, side and ship.

Opening another player starts on Overview; **Refresh** keeps the tab you are on.

While no profile is open, the page shows three lists:

- **Your account**: the name from Settings → General → Your account, with win rate and Personal Rating from the last time
  you opened your own profile. **Open** shows it.
- **Favourites**: the players you gave a star. The star is beside the name of an open profile, beside every
  viewed player and in the right-click menu of a search result; a second click takes it off.
- **Recently viewed**: every profile you opened, the last one first, with server, battles, win rate and Personal
  Rating as they were then. Click a column header to sort; **Clear** empties the list after a question.

Double-click a player in either list, or select one and press Enter, to open the profile on the player's own
server. The lists show as many players as the window is high and turn pages with the arrows under them. The arrow
left of an open profile's name leads back to the lists.

### Player Search

Choose **Username** or **Account ID**, a server (**All**, EU, NA, ASIA; the server of Settings to start with), type
and press Enter or **Search**.

- A username search finds the names that start with what you typed (at least three characters): up to 40 on one
  server, up to 20 on each when all servers are searched. The line above the table says when more exist; type
  more of the name then. An account ID (the digits of a profile link) finds that one account.
- On **All**, the same name can be found on several servers; these are different players, and the SERVER column
  tells them apart. A server that does not answer is named above the table and the others are listed.
- The table fills in each player's statistics one after the other: the day the account was created, battles, win
  rate, average damage, Personal Rating and last battle (Random battles, as everywhere; a hidden profile says so).
  Click a column header to sort all players found; the arrows under the table, or Page Up and Page Down, turn the
  pages.
- **Filters**: minimum battles, minimum win rate, a rating (*Strong or better* and so on, by Personal Rating) and
  **Hide hidden profiles**. A player whose statistics are still loading or unknown does not pass a minimum.
- Double-click a player or press Enter to open the profile. Right-click: **Open profile**, **Add to favourites**,
  **Copy name**.
- Before you search, the table lists the players of your 30 newest recorded battles with the statistics recorded
  then (not today's), the one met last first. Empty the box to get that list back.
- **Search history** (the last searches; a click makes one again, the bin clears the list) and **Recently viewed**
  are beside the table; in a narrow window they step out.

Searching needs your application ID. Every player found costs one statistics request the first time; the answers
are saved like those of a battle.

Above the ship list, the **Tier** (I–X, ★) and **Class** (DD, CA, BB, CV, SS) buttons filter it, like the
ship carousel filters in the game: nothing selected shows every ship; select one or more tiers and/or classes
to narrow the list, and the line above the table adds up battles, win rate and average damage for the ships
shown. Greyed-out buttons have no ships for that player; **Clear** resets the filter, which otherwise stays when
you open another player.

**Best performing ships** ranks the player's ships by their Personal Rating (the same per-ship PR as in the ship
list), ten at most. Above it, **All tiers** or any tiers from I to XI (click several, e.g. VI, VII and VIII for a
range) and **Minimum battles** (1+, 5+, 10+, 20+, 50+, 100+ or a custom number; 20+ to start with) choose which
ships take part; both apply together. The tier is the ship's real tier from the ship list. The line under the
filters names the active filters and how many ships match; ships without a PR (no expected values) or with an
unknown tier are never ranked and are counted there. **Reset filters** goes back to all tiers and 20+ battles.
The choice stays while Foretop runs, also when you open another player.

**Clans** (sidebar) finds a clan by tag or name on the server chosen in Settings: type in the box at the top right
(two letters are enough; an exact tag comes first). While no clan is open the page has two tabs, **Search results**
and **Tracked clans**; double-click a clan (or Enter) to open it. In Live Battle, right-click a player → *Open clan*
opens their clan. The arrow beside the clan's name, or Esc, leads back. An open clan shows a strip of figures
(members, commander, created, joined in the last 30 days, left, last check) and four tabs:

- **Members**: rank, join date, days in the clan, Random battles, win rate (in its rating colour) and last battle
  (official account totals; "hidden" for hidden profiles). Click a column to sort all members; the box above the
  table finds a member by name; double-click a member (or Enter) for their profile.
- **Joined**: current members who joined in the last 30 days, by their official join date.
- **Left**: members who were in the clan at one of Foretop's checks and are gone at a later one, with the dates
  between which they left. The Wargaming API lists only current members and keeps no history, so Foretop can only
  notice departures from its first look at a clan on; the note under the list says since when. Each time you open
  or refresh a clan counts as a check. **Track** has Foretop check the clan every 6 hours while it runs, so
  departures are noticed without opening the page.
- **About**: creation date, commander and founder, an earlier name or tag after a rename, and the clan description.

The lists show the rows that fit and turn pages with the two arrows (or Page Up / Page Down). While a clan loads,
**Cancel** stops it. *Open on wows-numbers* opens the clan's page there.

## 5. Battle History and Statistics

Every detected battle (and every replay you open) is saved with everyone's
statistics at that moment.

- **Battle History** lists them, newest first: date, battle type, map, your ship, the ships of both teams, your
  Personal Rating in the battle, both teams' average win rate and Personal Rating, the strength estimate as a bar
  between the two shares, and whether Foretop saw the battle live or took it from a replay. The battle the game is
  in right now carries a *Live* mark.
  - **Filters**, in the line above the list: the find box (map, your ship or battle type), the battle type, the
    period and **With statistics only** (leaves out battles recorded without an application ID, and imported
    ones). They work on the whole history; the line says how many battles are listed.
  - **Pages.** The page does not scroll: the list shows as many battles as the window is high, and the arrows under
    it (or Page Up and Page Down) turn the pages. A click on a column header sorts the whole history (again: the
    other way round); battles without a value in that column come last. In a narrow window columns step out, the
    ship counts and the source first.
  - **Import replays** adds the battles of replay files you choose: their rosters, without statistics (open one and
    press **Refresh** for today's statistics). Battles already in the history are left as they are. Like every
    battle, an imported one keeps only your own ship once it is older than 90 days.
  - **Export all** saves the listed battles (every page of them) as a CSV file, one line per battle.
  - **Right-click a battle** for **Open battle**, **Export this battle…** (both teams as a CSV file), **Compare
    with another battle** and **Delete…** (asks first; the Delete key does the same). The running battle cannot be
    deleted.

  Double-click a battle (or select it and press Enter, as in every
  table that opens on a double-click, or **Open selected**) to see the full
  rosters again, on a page of their own (**Battle History › Battle**): the same tables, find box, filters, columns
  and **Export** as Live Battle, with the statistics captured at the time. The header says *Live recording* or
  *From a replay*. **Refresh** shows the same roster with today's statistics without changing the record, and
  **Recorded statistics** leads back. **Delete** removes the battle from the history after a question: its roster
  and the statistics recorded with it are gone for good; your own result of the battle (Your results, Analytics)
  and the replay file stay. Live Battle is not touched by any of this: a battle that starts while you read an old
  one goes to Live Battle (**Back to current battle** leads there). Back in the list, select two (Ctrl+click) to
  compare them: a panel opens over the right of the list (× or Esc closes it). For two battles on different pages,
  right-click the first and choose *Compare with another battle*, then right-click the second and choose
  *Compare with …*. **YOUR PR** is your Personal Rating in that one battle:
  the wows-numbers formula on the battle's damage, kills and result, with the expected values of that day
  (calculated by Foretop, the same battle rating as in Analytics; a single battle varies a lot). It appears about
  30 s after the battle, once Wargaming counts it ("…" until then). "—" when there is no own result (replays), when
  Wargaming counted several battles at once (a battle left early) or when the battle was not a Random battle (the
  rating compares with averages of Random battles); hover the value for the reason.
- **Analytics → Battle overview** summarises your recorded battles: four figures in a strip (battles recorded,
  your teams' average win rate and Personal Rating beside the enemy teams', how often yours was the stronger team
  on paper) and six cards: team strength per battle, battles per day (the last 14 days with battles), the players
  you met most often (double-click one, or Enter, opens the profile; a click on a column header sorts), enemy ship
  classes, the ten maps you played most, and your ships or the battle types. Where the window has no room for all
  six, the arrows above the cards turn pages of whole cards. Up to 1.13 this tab was called *Recorded battles*.

### Dashboard

The first page is an overview that fits on one screen; it does not scroll.

- **Status tiles** at the top: the game client (running, not running, folder not found, detection off; *Run check*
  opens Settings), the server, the Wargaming API (connected, offline, no application ID; requests of this session
  and cached responses), your account (**Open my profile**) and the number of battles monitored (**Open battle
  history**). In a narrow window the server and the API tile step out; both are in the top bar as well.
- **Live Battle.** While the game is in a battle the card shows the map, the battle type, game mode and tiers,
  whether the statistics are ready, how many players the game listed, when the battle started, and both teams'
  average win rate and Personal Rating around the strength estimate. **Open live battle** shows the teams. If Live
  Battle shows a replay or a recorded battle at that moment, the card says so and the button brings the running
  battle back. Between battles the card says what the game is doing.
- **Last detected battle**: how long ago, map, battle type, your ship, both teams' averages and the strength
  estimate (past statistics, not a prediction). **Open battle** shows it with the statistics recorded at the time.
- **Your results / Recent battles**: one card with two buttons at its top. *Your results* are described below;
  *Recent battles* are the battles recorded last with their strength estimate. Double-click a row, or press Enter,
  to open the battle. Without results from the last two days the card shows the recent battles.
- **Players**: three lists, chosen with the buttons at the card's top. **Met most**: the players seen in at
  least two recorded battles, with how often on your side and against you. **Viewed**: the profiles you opened
  last. **Searched**: your last searches. A click opens the profile, or makes the search again on Player Search.

The lists show as many whole rows as the window has room for, and columns step out in a narrow window; Battle
History has every battle.

### Your results (Dashboard)

The Dashboard shows **your own result in each battle**: victory or defeat, damage,
XP, frags and whether you survived, plus totals for **this session** (battles
less than an hour apart) and **today**. The game does not write results anywhere
Foretop can read: the replay's results block stays empty. So Foretop reads your
account totals from the Wargaming API when a battle starts, and again after it ends
until the API has counted it (usually within a minute). The difference is that
battle's result.

- Works for **Random, Ranked and Co-op** battles. The API keeps no totals for
  operations, clan battles, events or training rooms; those show "No result".
- With a **hidden profile** the API gives Foretop no totals, so there is no result
  for any battle, and Foretop says so ("No result: your profile is hidden, …").
  A battle during which the totals could not be read (the API was not reachable
  or too slow) has no result either and names that reason.
- A battle you leave early is counted when it ends for everyone, up to 20 minutes
  later. If two battles are counted at once, they appear together in one row
  ("2 battles"), and the totals stay exact.
- XP is as the API counts it: including Premium Account, flags and other bonuses. Base XP (before them) comes
  from the replay and is shown under Analytics → My performance.
- It needs your account name (Settings → General → Your account, filled in automatically) and a
  public profile.

### Player comparison (Analytics)

**Analytics → Player comparison** sets up to five players side by side.

- **Add a player**: type the name in the box, choose the server (EU, NA, ASIA) and press Enter. Or press
  **Compare** on a profile or on the player card of Live Battle, or tick players in the results of Player Search
  and press **Compare n players** there (five at most; the ticks are taken off again).
- The × beside a name takes that player out; **Clear all** empties the comparison. Each player has a colour, used
  in the charts.
- **Statistics**: win rate, battles, average damage, Personal Rating, experience, frags per battle and survival
  (Random battles), and battles, win rate and average damage of the last 28 days as far as Foretop has seen the
  player. The best value of each line has a tick. A hidden profile shows dashes. In a low window the lines turn
  pages with the arrows under them.
- **Charts**: win rate and average damage per day over the last 28 days, one line a player. As on a profile, a
  line needs two days on which Foretop looked at the player.
- **Ships in common**: the ships at least two of the players have battles in, most played first, with each
  player's win rate and battles. The best win rate among those with 10 battles or more has a tick.
- In a wide window the statistics stand beside the charts or the ships. In a narrow one the buttons at the top
  (Statistics, Charts, Ships in common) choose which has the page.

Comparing needs your application ID. A player you add is loaded like an opened profile (one statistics request,
saved like any other player's), but is not put on the recently viewed list. The comparison itself is not stored:
it is empty again after a restart.

### Your own results (Analytics)

Three tabs of **Analytics** analyse your own results: **My performance**, **My ships** and **My tiers**. **Battle
overview** (who you met in the recorded battles) is described under Battle History above, **Player comparison**
just above. In a narrow window the tabs are called Performance, Ships, Tiers, Battles and Compare.

The page does not scroll. Each of the three tabs has its **parts** as buttons under the filters; the part chosen
fills the page, and each tab remembers the part it showed last. Tables show as many rows as fit and turn pages with
the arrows under them or with Page Up and Page Down; a click on a column header sorts all rows (again: the other way
round). The figures of a summary are tiles that turn pages the same way, and so do long bar charts, on one scale.
Where two cards of a part do not fit side by side, the arrows at the right of the parts turn pages of whole cards.

**The filters** are one line at the top and apply to all three tabs. A wide window has the source, the tiers, the
classes, the period, **Ships** and **More** in the line; **More** opens every filter with the labels of those that
are set (a dot on the button says some are). A narrower window keeps the source and the tiers in the line. A narrow
one has the parts as a list and two buttons: **Ships** and **Account · Filters** (or **Recorded · Filters**).

- **Source**: **Whole account** = the official per-ship totals of all your Random battles (complete, but without dates
  or battle types); **Recorded battles** = the battles Foretop recorded while it ran (Wargaming offers no battle
  history), one per battle the API counted on its own, with dates, battle types and replay details.
- **Tier**: All tiers, or click tiers (several at once); Shift+click selects a range (click VI, Shift+click VIII =
  VI–VIII); shortcuts VI+, VIII+, X+, VI–VIII, IX–XI. The tier is the ship's real tier from the ship list (game files
  for ships the API list omits); ships whose tier is unknown never match a tier filter.
- **Min. battles** per ship (1+ … 100+, custom): ships with fewer battles in the selection are left out everywhere.
- **Period** (last 7/30/90 days, this/last month, last N battles, date range) and **Type** (Random, Ranked, Co-op):
  recorded battles only.
- **Class**, **Nation**, **Ships** (pick any ships). In the **More** menu the filters that are set show as labels;
  ✕ removes one, **Clear filters** (or **Clear** in the line) all of them. The text at the right of the line says
  how many battles match.

All filters work together (for example Tier VIII + 20+ battles + battleships + last 90 days). Changing a filter
recalculates from the data already loaded: no API call, no waiting.

A part with nothing to show says why and offers the way out: **Show recorded battles** for a part that goes battle
by battle while the whole account is chosen, **Show the whole account** while no battle is recorded yet, **Clear
filters** where the filters leave no battle.

**My performance** (Last battle, Trends, Battles and Compare periods need the recorded source):

- **Summary**: battles, victories/defeats/draws, win rate, PR, averages, kills/deaths, survival (plus replay and
  accuracy values for recorded battles), a tile each. Hover a tile for what it covers.
- **Last battle**: the newest battle of the selection: map, type, ship, result, damage, kills, survival and time
  survived, XP and base XP, spotting and potential damage, hits, team position by damage and a battle rating.
- **Trends**: one figure battle by battle (per battle, rolling over 10, or the overall average), victories and
  defeats, and the battles by damage.
- **Battles**: every battle of the selection, with a find box (ship or map), a ship and a result choice and
  **Export CSV**.
- **Compare periods**: two periods side by side with the difference; it uses the filters except the period.

**My ships:**

- **Best and worst**: top 10 by PR, win rate, average damage or battles (best), or lowest PR, win rate
  or damage (worst), ranked from 20+ battles by default so a few unlucky battles do not count as poor.
- **Damage and win rate**: per ship, tier or class, highest or lowest first, with battles, total
  damage, victories, defeats and draws. Groups add up their battles (never an average of ship win rates).
  **Chart / Table** switches between the bars and the table.
- **Compare ships**: tick ships on the left (or "Select all shown", e.g. all Tier VIII ships). **Chart** shows the
  ticked ships as bars of one figure, **Table** battles, win rate, PR, average damage and base XP, kills and deaths
  per battle, K/D and survival, with a totals row.

**My tiers:**

- **By tier**: every tier in one table, and a chart of one figure across the tiers (the filter line's tier is
  highlighted, not applied). Click a tier (or select it and press Enter) to filter everything by it.
- **Compare tiers**: two or three tier groups (e.g. VIII vs X, VI–VIII vs IX–XI, VIII+ vs all), with B − A and the
  relative difference. The groups choose the tiers; every other filter applies to all groups alike.
- **PR over time** (recorded): PR of all recorded battles up to each point, or of the last 10/20, for several lines at
  once; the **Lines** button chooses them (the selection, all tiers, VI+, VIII+, X+, single tiers). The dashed line
  is your account PR for the same ships and tiers. Calculated by Foretop with the expected values stored with each
  battle; not an official rating.

Every chart can have its own **chart filter** (class) on top of the toolbar. It can only narrow the selection, never
widen it; when set, the chart says so and **Reset chart filter** clears just that chart.

Every value carries its source:

| Tag | Meaning |
|---|---|
| API | Difference of your official totals before and after the battle (account totals for result, damage, kills, survival, XP, aircraft; the played ship's totals for spotting, potential damage and hits). |
| replay | The replay of the battle: base XP and team position from the game's result data, kills, time survived and battle length from the battle's messages. Needs replays switched on. Foretop checks the result data against the API damage before using it; after a game update that changes its layout those values stay empty until Foretop is updated. |
| calculated | Foretop's arithmetic. **PR** here is the wows-numbers formula on the period's totals, and the **battle rating** of one battle is the same formula on that battle; both use the expected values stored with each battle, so they do not change later. Neither is an official rating. |

Spotting, potential damage and hits are recorded from Foretop 1.6.0 on; older battles show "—" for them.

### Replays

**Replays** in the sidebar lists the replays the game saved (`<game>\replays`, newest first); the box above the
list filters by map or ship. Double-click one, or select it and press **Open selected**, to watch the battle on the
minimap. The page has three parts side by side: the list, the map with the timeline under it, and the details
(battle, kill feed, chat, ships). A window too narrow for all three shows one and offers **List / Map / Details**
in the page head; the details turn pages where they are too many for the height.

- The line above the map shows, for the moment on screen, each team's ships afloat and its points, and the capture
  points in the colour of the team that holds them. On the map a capture point draws an arc for the progress of a
  capture; its ring is dashed while both teams are inside.
- The marks above the slider are the ships sunk: in the colour of the side that sank them, a diamond where your
  own ship was involved.
- The **Battle** card names map, battle type and mode, your ship, the result ("Not in the replay" where the
  recording ends before the battle does), the length and the game build.

- Ships are arrows pointing where they sail: yours white, allies teal, enemies red, with a
  health bar and the ship name. A hollow arrow is an enemy (or ally) your client could not
  see at that moment, at the last place it was seen; a cross is a sunk ship.
- Capture points carry their letter and turn the owner's colour; grey circles are smoke.
- **Play / Pause** (or Space), ±30 s, 1–40× speed, and the slider to jump anywhere. The big
  clock is the battle clock (time left), the small one the replay time.
- **Zoom**: mouse wheel over the map zooms at the pointer (up to 8×), drag to move, double-click (or **Whole map**,
  or 0) shows the whole map; + and − zoom in and out. While zoomed, a small overview shows which part you see.
- **Full view** (or F; Esc to leave) hides the replay list so the map gets the room; the details stay.
- **Debug** draws the map's bounds, the world origin, a grid every 100 units with coordinates and each ship's
  position, plus scale, zoom and camera; for checking that everything is where it should be.
- Details: the kill feed and the **chat** up to the current moment (newest first; click a chat line to jump to
  it) and **Ships**, both teams with health (faded = sunk, dimmer = not in view). The latest chat lines also show
  at the bottom left of the map, as in the game; **Chat** under the map (in a narrow window: in its **View** menu,
  with Trails, Names and Debug) switches that off.

Only what your game client received is shown: enemies appear while someone on your team
had them spotted, as in the battle, and the chat has your team's messages and messages to all, not the enemy team's. Replays need replay recording switched on in the game
and the game installation (Foretop reads the map images and message layout from it).

## 6. Ship Intelligence

Ship Intelligence reads every ship's characteristics, armour and artwork straight
from your installed game client. The first time (and after each game update) it
reads the game files for about ten seconds in the background; the previous data
stays in use until it is done. Nothing in the game folder is changed.

The five pages are tabs under the page name. None of them scrolls: a list shows
the rows that fit and turns pages with the two arrows beside it (or Page Up /
Page Down), and where a narrow window cannot show two or three cards side by
side, buttons above them choose the one on screen.

- **Ship database** lists all 1,246 ships with nation, class, tier, availability
  and key figures, and what all players average in the ship (damage, win rate,
  ships destroyed; from wows-numbers). Filter by name, nation, class, tier and
  availability (the default shows the 954 ships you can obtain). A click on a
  column header sorts all ships. Double-click a ship (or Enter) to open it; tick
  up to four ships and click **Compare ships**.
- **Test ships** (availability "Test ship": ships the game marks as still being
  tested) show only name, nation, tier and class. Foretop shows no damage,
  characteristics, armour, equipment or statistics for them, anywhere in the app,
  and they cannot be compared.
- **An open ship** has five tabs; **Stock / Fully upgraded** in its head switches
  the configuration for all of them.
  - **Overview**: six key figures, the artwork with the description, and every
    characteristic in one list under headings.
  - **Armament**: *Main battery* draws the ship from above with every turret where
    it stands and the arcs it can fire into; below it the guns' figures and the
    turret armour. *Shells* shows one shell at a time (AP, HE or SAP) with its
    figures, a chart of penetration by range (the dashed line is the ship's own
    belt) and the same as a table. The third card lists the secondary battery gun
    by gun, the anti-aircraft zones and the torpedoes; ships with torpedoes can
    switch the drawing to the launchers.
  - **Armour** and **Equipment & upgrades**: the pages of that name, for this ship.
  - **Player performance**: what all players average in the ship, and your own
    results in it. **Open your battles in this ship** opens Battle History with the
    ship in its find box; **All your ships** opens Your ships.
- **Armour viewer**: the hull's armour model from the game files, coloured by
  thickness (the colours are explained under the model). **Profile + plan** shows
  the side and the view from above (the side alone in a low window); **Side**,
  **Top**, **Bow** and **3D** show one view (in 3D drag to rotate, Shift-drag to
  move, wheel to zoom, double-click to reset). Switch layers on and off on the left
  (**Citadel only** shows the citadel, barbettes and steering gear on their own).
  Click a plate to see its thickness, where it sits, and what gets through it: the
  calibre from which AP shells overmatch it (ignore its angle), and the HE
  penetration it takes. **Armour table** lists all plates. Turret armour is listed
  on the Armament tab; it is not part of the model yet. On its own page, type a
  ship's name in the box at the top right to change the ship.
- **Ship comparison**: up to four ships side by side, any tier, nation and class.
  Bars show each value against the largest in its line; the best value is
  highlighted (for reload, dispersion, detectability, turning circle and rudder
  shift, lower is better; these lines carry a ↓).
- **Equipment & upgrades**: every upgrade the ship can mount, slot by slot, with
  the effects the game data gives it; every module with its research and credit
  cost; what changes from stock to fully upgraded; and the consumables.
- **Your ships** (up to 1.13: Ship Statistics): your own random-battle results per
  ship, from the Wargaming API, with the totals above the table. It needs your
  account name, which Foretop picks up from the first battle it sees; you can also
  enter it in Settings → General → Your account.

Values marked **calculated** come from a ballistic model; **theoretical** ones
assume every shell hits and deals full damage. Neither is how players actually do;
that is under Ship Statistics and Player Profiles.

The top-bar search also finds ships: type a ship's name and press Enter.

## 7. Updates

Foretop looks for a new version on GitHub about 20 seconds after it starts and then once a day (Settings →
About → Updates; **Check now** checks at once). When there is one, an **Update x.y.z** button appears in the top
bar. It opens the release notes with:

- **Install and restart** (installed version): downloads the installer, checks it against GitHub's SHA-256,
  closes Foretop, installs the update with a progress bar and starts Foretop again. Settings and history stay.
  **Cancel download** stops the download; it also stops by itself when GitHub sends nothing for 30 seconds. During a
  battle Foretop asks before it closes; if you say no, the checked download is kept and **Install and restart** later
  starts the installer without downloading again.
- **Open download page** (portable version): download the new zip and replace `Foretop.exe`.
- **Skip this version** hides the button until a newer one comes out; **Later** just closes the panel.

If the installer did not install the update (cancelled, or stopped by Windows), Foretop says so at the next start: the
update panel opens with the reason and the path of the installer's log. A check that fails (no connection, GitHub
limiting requests) leaves an update that was already found in place, and Foretop asks again an hour later.

Before it downloads an update, Foretop checks that the release carries the signature of Foretop's publisher for
exactly that installer; the downloaded file is then checked against the signed checksum. "The update was not
installed: ..." with a reason about the signature means this check failed. Nothing was downloaded or run then; do
not install that release by hand either, unless the project's page explains it. Windows itself does not know this
signature, so it may still show a SmartScreen warning for an installer you download yourself.

Downloaded installers are kept in `%LOCALAPPDATA%\Foretop\updates`, only the newest one: shortly after start and
once a day Foretop removes the installers, install logs and unfinished downloads of older versions. The check only
reads the public release page
and sends nothing about you; it needs the GitHub repository to be public.

## 8. Where the numbers come from

- **Official** — battles, wins, damage, XP, frags, survival, planes: straight from
  the Wargaming API.
- **Derived** — averages and rates: simple arithmetic on official numbers.
- **Third-party** — Personal Rating and damage vs. expected: based on the expected
  values published by wows-numbers.com. Karma: WoWS Karma (wows-karma.com).
- **Recent (7 / 28 days)** — Wargaming offers no recent statistics any more, so
  Foretop compares its own snapshots of a player. A player's recent numbers appear
  once Foretop has seen them at least 7 days earlier.

## 9. Settings reference

Settings has seven sections, listed at its left side (in a narrow window: a choice in the page head): **General**,
**Appearance**, **API**, **Interface**, **Data**, **Detection check** and **About**. The page does not scroll; a
section too long for the window turns pages with the two arrows in its head (or Page Up / Page Down). Changes of
all sections take effect when you press **Save**.

| Setting | Meaning |
|---|---|
| Server region | Europe, North America or Asia. Must match the server you play on. |
| Application ID | Your Wargaming ID; stored encrypted for your Windows account. |
| Requests per second | Speed limit towards Wargaming (they allow about 10). |
| Game folder | Empty = automatic. |
| Your account | Your in-game name; filled in from the first battle. Used for Ship Statistics and your results. |
| Detect battles automatically | Turn the watcher off without closing the app. |
| Switch to Live Battle | Jump to the battle when one starts. |
| Show bots | Show AI ships in co-op and operations. |
| Show karma from WoWS Karma | The KARMA column and its lookup; sends the battle's account IDs to wows-karma.com. Off in a new installation; an installation from 1.11.3 or earlier keeps its setting. |
| Colour clan tags by Clan Battles league | Clan tags in the colour of the clan's league and its lookup; sends the clan IDs of the players in the battle to Wargaming's clan site (clans.worldofwarships.eu, .com, .asia). On unless you turn it off; applies from the next battle or Refresh. |
| Theme | System (follows Windows), Dark, Light, Steel (refined dark, higher contrast), Chart Room (light, paper and navy ink), Combat Information Center (near-black, dense, blue vs orange teams), Deep Navy and Gold (dark, deep navy with gold accents and warm white text; your own row is tinted gold) or Wardroom (warm dark, mahogany brown with copper accents, cream text and serif headings; your own row is verdigris green); for the holidays also Neon Christmas (Combat Information Center with a cyan interface, emerald success colours and static lights and snowflakes; nothing moves), a seasonal theme that will be removed again. A theme sets colours, corners, fonts and row height; a font chosen below overrides its fonts. |
| Font | Any font installed on Windows (the list shows each in its own style); Default is Segoe UI. A font with taller lines than Segoe UI is set with Segoe UI's line height, so tiles and rows keep their size. |
| Text size | 90–150 %. Scales the whole interface, so tables and charts keep their proportions; tooltips, menus, drop-down lists, the startup window and the questions Foretop asks follow. The message for a start that failed is a Windows message box and keeps its size. |
| Check for updates | Look for a new version on GitHub after start and once a day (About → Updates). |
| Compact mode | Fewer columns, tighter rows. |
| Start with Windows / minimised | Launch on sign-in. |
| Show the startup screen | While Foretop opens: checks its data, the game folder, the Wargaming API and GitHub for updates, then opens the main window by itself (click or Enter to skip the wait). Never shown when starting minimised. |
| Cache times | How long statistics are reused before fetching again. Your own statistics are fetched again at every battle start and whenever your own profile opens, whatever is set here. |

## 10. Troubleshooting

Run **Settings → Detection check → Run check** first; it names the problem in most cases.

| Symptom | What to do |
|---|---|
| No battle appears | Replays enabled in the game? Game folder found? The check shows both. |
| Check says the game runs "as administrator" | Foretop cannot read where the game is installed and uses the game folder from Settings or the usual install folders. If no battle appears, set the game folder in Settings. |
| "Foretop could not start" | The message names the reason (most often the settings file or the database is in use by another program or another Foretop). Close that program and start again; details are in the newest `foretop-*.log`. |
| "The settings file could not be read" on Live Battle | The file was damaged; Foretop kept it as `settings.json.broken-<time>` and started with default settings. Enter the application ID again in Settings. |
| "written by a newer version of Foretop" | An older Foretop was started on newer data. Install the newer version again; a copy from before the change is in `archive\before-format-<n>\`. |
| "No Wargaming application ID" / "rejected the application ID" | Enter or re-check the ID in Settings, then Test. |
| Everyone shows "Not found" | The server region does not match where you play. |
| "offline data" on rows | Wargaming's API was unreachable; you see the last cached statistics. |
| Rows show "Hidden profile" | That player hid their statistics; Wargaming shares nothing else. |
| Recent / 7-day columns empty | Normal at first: they fill in as Foretop sees players again over the days. |
| Files left in `%LOCALAPPDATA%\Programs\Foretop` after uninstalling | The exe was in use (often a virus scan right after running it). Delete the folder, or it goes after the next restart. |
| Something else | Settings → About → *Open log folder*, and look at the newest `foretop-*.log`. |

## 11. Privacy and fair play

Foretop reads one file the game itself writes for replays. It does not read game
memory, inject code, capture network traffic or automate anything. It talks only to
the Wargaming API (player statistics), Wargaming's clan site (the Clan Battles league of the clans in a battle: clan
IDs only, unless turned off in Settings), wows-numbers.com (PR expected values), wows-karma.com (karma: the account IDs
of the players in a battle, only when turned on in Settings) and GitHub (the update check, which only reads the public
release page).

Foretop has no server and collects nothing: no account, no telemetry, no tracking, and its developer receives none of
your data. Everything it keeps stays on your PC in `%LOCALAPPDATA%\Foretop`:

| What | Kept |
|---|---|
| Your settings (`settings.json`; the application ID is encrypted for your Windows account) | until you change them |
| Your own battle results, your statistics snapshots and your own entry in each recorded battle | until you delete the folder |
| Saved Wargaming answers (statistics, ship lists) | 30 days without use |
| Other players: names, statistics snapshots, battle rosters and their statistics, clan members and departures | **90 days** |
| Recently viewed profiles and your search history (name or account ID, server, and for a profile the clan tag, battles, win rate and Personal Rating of that view) | **90 days**, or until you clear the list |
| Favourite players (the same as for a viewed profile) | until you take the star off |
| Logs | 30 days as files, then in monthly zips, deleted once the whole month is older than 90 days |
| Ship data read from the game (`shipdata\`), ship icons (`icons\`), downloaded updates (`updates\`) | no personal data; only the newest installer is kept |
| A copy of the database from before an update changed its format (`archive\before-format-<n>\`) | **90 days** |
| A database Foretop could not read and set aside (`archive\<date_time>\`) | **90 days** after it was set aside |

Other players' data is deleted automatically after 90 days (shortly after start and then once a day), so a player who
deletes their Wargaming account also disappears from Foretop: the GDPR right to erasure. A recorded battle older than
90 days keeps the battle (time, map, mode, your ship, your statistics) and shows *other players removed after 90 days
(privacy)*; Battle History, a player's past encounters and *Players you meet most* then count only the last 90 days.
The profiles you viewed and the searches you made go the same way. A favourite is the one thing about another player
that Foretop keeps longer: you chose it, and it stays (name, server, clan tag and the figures of your last view)
until you take the star off.
Settings → **Privacy and stored data** says the same and shows what the last cleanup removed. If the PC's clock is
suddenly more than 30 days ahead of the last cleanup, the cleanup waits until the date is still the same 12 hours later,
so a wrong clock cannot delete everything at once. A database Foretop could not read is moved to
`archive\<date_time>\` so it can be recovered; it holds other players' data too, so it is deleted 90 days after it was
set aside. Copy it elsewhere before then if you still need it. Rows deleted from the database are overwritten in the
file. Your own statistics snapshots are kept by your account: the one your battles were recorded for, or the name in
Settings → Your account.

Foretop is not affiliated with or endorsed by Wargaming. World of Warships is a
trademark of Wargaming.
