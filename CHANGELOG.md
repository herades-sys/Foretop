# Changelog

## 1.14.5 — 2026-12-27

- **New theme: Deep Navy and Gold.** A dark theme under Settings → Appearance → Theme: deep navy surfaces, warm
  white text and gold for the accent, the active page and the main buttons, like a ship's dress uniform. Your own
  row in Live Battle is tinted gold. Rating, class, league and armour colours are those of the other dark themes,
  and every text, rating and league colour keeps a contrast of at least 4.5:1 on every kind of row.
- **New theme: Wardroom.** A warm dark theme, the only dark one that is not blue: mahogany brown surfaces, cream
  text, copper for the accent, the active page and the main buttons, and serif headings as in Chart Room. Your own
  row in Live Battle is verdigris green. Rating, class and league colours follow the other dark themes and keep a
  contrast of at least 4.5:1 on every kind of row.
- **Fixed: the text of the main buttons was hard to read.** "Save", "Search", "Open replay…" and the other main
  buttons showed their text in the normal text colour instead of the colour each theme sets for them: light on a
  bright button in Dark, Steel, Combat Information Center and Neon Christmas (a contrast of 1.6 to 2.5:1), dark on
  blue in Light. The text now has the button's own colour, at least 4.5:1 in every theme: dark on the bright
  buttons of the dark themes, white in Light; Chart Room looks as before. "Delete" buttons show their text in red,
  like their border.

## 1.14.4 — 2026-12-18

- **Your own statistics follow your battles.** Statistics are reused from the cache for an hour, yours included: in
  Live Battle your own row showed the same figures battle after battle, and your own profile lacked the battles
  since it was last fetched. When a battle starts, Foretop now asks Wargaming for your own account and ship
  statistics again (two requests; the other players still come from the cache), and your own profile is fetched
  each time it opens. While the API cannot be reached, the cached figures are shown, marked as such, as before.

## 1.14.3 — 2026-12-06

- **Live Battle: the whole account stands on top.** With both lines of a row shown, the account line (or the line
  of the statistics filter) is now the upper, large one, with the Personal Rating as the badge, and the line in this
  ship is the small one below. "Whole account first" under **Columns** → *Lines in each row*, new in 1.14.2 and off
  there, is now ticked unless you untick it; unticked, the ship line is on top as before. A copy that ran 1.14.2
  keeps what its settings say: there the tick has to be set once by hand.

## 1.14.2 — 2026-12-06

- **Live Battle: "Whole account first".** A new tick under **Columns** → *Lines in each row*: with both lines shown,
  the account line (or the line of the statistics filter) stands on top and is the large one, with the Personal
  Rating as the badge, and the line in this ship is the small one below. Off by default; saved, and the battle page
  under Battle History follows it.

## 1.14.1 — 2026-12-05

The first full release of the redesign (1.14.0 was a pre-release). Everything listed under 1.14.0 is part of it.

- **Fixed: with some fonts the last line of a tile was cut off.** A font chosen in Settings whose lines are taller
  than those of the default font (Yu Gothic, Lucida Sans Unicode, Segoe Print and others) pushed the bottom line out
  of the figures in Analytics and of other boxes with a set height. Such a font now keeps its letters and gets the
  line height of the default font, so every page has the room it was drawn for.

## 1.14.0 (pre-release) — 2026-12-05

- **Win rate, Personal Rating and damage are coloured in six steps** on every page and in every theme: red (weak),
  orange (below average), yellow (average), green (strong), teal (very strong), purple (exceptional). Win rate
  changes step at 46, 49, 52, 56 and 60 %, Personal Rating at 750, 1100, 1350, 1750 and 2100, damage against the
  expected value at 70, 90, 110, 130 and 150 %. Up to 1.13 there were four steps (win rate 47 / 53 / 60 %, Personal
  Rating 1100 / 1550 / 2100, damage 85 / 115 / 150 %), so the same value can now have another colour. An account's
  win rate is coloured from 10 battles, no longer only from 50.
- **Dark theme:** your team is green, no longer teal, because teal is now a rating colour.
- **Live Battle: find box.** "Find a player, ship or clan" above the tables keeps only the rows that match; the team
  averages stay those of the whole teams. **Sort** has a new entry, Player name.
- **Live Battle: a mark beside the name**: "You" for your own ship, "Hidden" for a hidden profile, "Few battles" for
  fewer than 20 battles in the ship.
- **Live Battle header**: the game mode (where the battle's files name one Foretop knows: Domination, Epicenter, Arms
  Race) and the server are chips of their own; the line behind them names your ship. The strip marks the higher of
  the two teams' averages with a small arrow.
- **Live Battle: Export.** Saves the roster on screen as a CSV file, one line per player with the values the tables
  show. The file is outside Foretop's own clean-up of other players' data.
- **Live Battle: sources and colour key** behind the small "i" button beside Columns, and a thin bar under the team
  strip while statistics are being fetched.
- **Player card.** Select a player in either team table (a click, or the arrow keys) and a card opens over the
  other team's side of the page: team, others of the same clan in the battle, ship and the year the account was
  created, the clan's league, the Personal Rating in this ship in a word (*Very strong in this ship*), a table of
  ship against account (battles, win rate, damage, XP, ships destroyed, survived, Personal Rating), damage against
  the average for the ship, what Foretop has seen of the player in the last 7 and 28 days, and the most played
  ships. Below: links to the official profile, wows-numbers, WoWS Karma and the clan, **Open full profile** and
  **Copy name**. The × or Esc closes it. Double-click still opens the profile. On a low window the last blocks of
  the card step out; it does not scroll.
- **Dashboard in the new look, on one page that does not scroll.**
  - **Status tiles** in one strip: game client (with *Run check*), server region, Wargaming API (requests and cached
    responses, with *Settings*), your account with **Open my profile**, and the number of battles monitored with
    **Open battle history**. In a narrow window the server and the API step out; both are in the top bar too.
  - **Live Battle card.** While the game is in a battle: map, battle type, game mode and tiers, whether the
    statistics are ready, the players the game listed, when the battle started, both teams' average win rate and
    Personal Rating around the strength estimate, and **Open live battle**. Between battles the card says what the
    game is doing, in the words of the Live Battle page.
  - **Last detected battle**: how long ago, map, battle type, your ship with class and tier, both teams' averages
    around the strength estimate, **Open battle** and **Battle history**.
  - **Your results and Recent battles share one card**; two buttons at its top switch between them (Recent battles
    alone where there are no results from the last two days). The totals of this session and of today are two lines
    of one small table, with the record (wins and losses) and the damage of all battles together as columns of
    their own.
  - **The lists show as many rows as fit**, in whole rows: more than the 12 own battles, 6 recent battles and 5
    players of 1.13 in a high window, fewer in a low one. Their columns are as wide as their content and step out
    in a narrow window (survived, frags, XP, map, battle type first).
  - **Find a player** in the page head opens Player Search.
- **A recorded battle opens on a page of its own under Battle History** ("Battle History › Battle"), with the same
  tables, find box, filters and Export as Live Battle. Up to 1.13 it took the place of the roster on Live Battle;
  now Live Battle keeps the running battle (or what it shows between battles), and a battle that starts leaves the
  recorded one open. The header says where the record comes from (*Live recording* or *From a replay*) and when its
  statistics were captured. **Refresh** shows the roster with today's statistics as before, without changing the
  record; **Recorded statistics** leads back. Columns and the statistics filter are the same on both pages.
- **Delete a recorded battle**: **Delete** on the battle page, after a question. The roster and the statistics
  recorded with it are removed for good. Your own result of the battle (Your results, Analytics) and the replay
  file stay.
- **Battle History in the new look, on one page that does not scroll.**
  - **Filters** in one line above the list: a find box (map, your ship or battle type), battle type, period (all
    time, today, the last 7, 30 or 90 days) and **With statistics only**. They work on the whole history, and the
    line says how many battles are listed ("96 of 412 battles"). An empty result offers **Clear filters**.
  - **Pages instead of scrolling.** The list shows as many battles as the window is high; the arrows under it, or
    Page Up and Page Down, turn the pages ("1–18 of 96"). A click on a column header sorts the whole history, not
    only the page in view; the header shows an arrow, and battles without a value in that column come last.
  - **The list**: the date in few words (*Today, 20:41*, *Yesterday, 18:25*, *3 Dec, 21:17*), your ship with
    class and tier, the ships of both teams, and the strength estimate as a bar between the two shares (**TEAM
    COMPARISON**, up to 1.13 one number under STRENGTH). The battle the game is in right now carries a *Live* mark.
    In a narrow window columns step out, the ship counts and the source first; date, map and your ship always stay.
  - **Import replays** (page head): choose replay files, and their battles are added to the history with the
    roster, without statistics; open one and press **Refresh** for today's statistics. Battles that are in the
    history already are left as they are, and files that could not be read are named. As for every battle, the
    other players are removed from battles older than 90 days.
  - **Export all** saves the battles the filters list (every page) as a CSV file, one line per battle.
  - **Right-click a battle**: **Open battle**, **Export this battle…** (both teams as a CSV file, as Export on the
    battle page), **Compare with another battle** and **Delete…** (asks first; the Delete key does the same for the
    selected battle). The running battle cannot be deleted.
  - **Compare two battles** is a panel that opens over the right of the list while two battles are selected
    (Ctrl+click), no longer a card that is always there. Two battles on different pages are compared from the menu:
    *Compare with another battle* on the first, *Compare with …* on the second. × or Esc closes it.
- **Player Search in the new look, on one page that does not scroll.**
  - **Search by username or by account ID** (two buttons beside the box), **on one server or on all three** (All,
    EU, NA, ASIA; the server of Settings to start with). The search is made when you press Enter or **Search**, no
    longer while you type. Up to 40 players of a server are listed, 20 of each when all servers are searched; the
    line above the table says when more exist. A server that does not answer is named, and the others are listed.
    Digits typed as a username are no longer taken for an account ID: choose **Account ID**.
  - **A table with statistics** in place of the list of names: server, the day the account was created, battles,
    win rate, average damage, Personal Rating and last battle, filled in player by player. They are the same
    statistics as on Live Battle, without karma and clan leagues; win rate and Personal Rating get their colour
    from 10 battles. The table shows as many players as the window is
    high and turns pages with the arrows under it or Page Up and Page Down; a click on a column header sorts every
    player found. In a narrow window columns step out (created and last battle first); player, win rate and PR
    stay.
  - **Filters** above the table: minimum battles, minimum win rate, a rating (*Strong or better* …) and **Hide
    hidden profiles**. They pick from the players found; **Clear** removes them.
  - **Until you search**, the table lists the players of your 30 newest recorded battles, the one met last first,
    with the statistics recorded in those battles. It takes the place of the name chips *From your recent battles*.
  - **Search history** and **Recently viewed** beside the table: a click makes a search again as it was made, or
    opens the profile. The bin clears the search history. In a narrow window both lists step out.
  - **Right-click a player**: Open profile, Add to favourites / Remove from favourites, Copy name. The button
    *Open profile* for a typed name is gone; type the name on Player Profiles to open it directly.
- **Favourites and recently viewed profiles.** The star beside a profile's name, beside a viewed player or in the
  menu of a search result puts a player on your favourites. Every profile you open is added to the recently viewed
  ones, with server, clan, battles, win rate and Personal Rating as they were then. Favourites stay until you take
  the star off; viewed profiles and the search history are removed after 90 days like other players' data, or
  when you clear them (Settings → Privacy and stored data counts them in what the cleanup removed).
- **Player Profiles opens with three lists** while no profile is open: **Your account** (the name of Settings with
  the figures of the last time you opened it, and **Open**), **Favourites** and **Recently viewed** (sortable by
  its columns, with **Clear**, which asks first). Double-click a player, or press Enter, to open the profile on
  the player's own server. An open profile has a back arrow to the lists and the favourite star beside the name.
- **A player's profile in the new look, on one page that does not scroll**, with four tabs:
  - **Head and tiles.** Name, clan, server and the favourite star in one line with **Compare**, **Refresh**,
    **Export**, **Official profile**, **wows-numbers** and a small menu (**Copy name**, **Copy account ID**); in a
    narrow window they are behind **More**. Under it a strip of tiles: victories, defeats, win rate, average
    damage, Personal Rating (with its step in a word), frags, experience, survival, planes and Ranked. The tiles
    that do not fit step out; each has a tooltip that says where the figure comes from.
  - **Overview**: charts of win rate, average damage and battles per day, from the days Foretop looked at the
    player (**Last 28 days** or **Stored history**; a chart needs two such days), recent activity (7 and 28
    days), and battles by ship class and by tier.
  - **An account without battles says so.** Where Wargaming answers with 0 Random battles, a line above the tiles
    says it (and whether the account has a last battle at all), and the empty cards say "No Random battles to
    chart" and "No ship has a Random battle". Up to 1.13 such a profile was a page of dashes.
  - **Ships**: every ship in a table that shows as many rows as fit and turns pages with the arrows or Page Up /
    Page Down. Click a column header to sort all ships. New: a find box for the ship's name, **Minimum
    battles**, a chart of win rate against battles for the ships listed, and a double-click on a ship opens it in
    Ship Intelligence. The tier and class buttons work as before.
  - **Best ships**: the ranking by Personal Rating with its tier and minimum-battles filters, as before.
  - **Battles together**: the battles you recorded with that player, sortable by time, battle, side and ship.
  - **Export** saves the ships listed (with the filters set) as a CSV file.
  - While a profile is open the name box is hidden; the back arrow leads to the lists and the box. Opening
    another player starts on Overview; **Refresh** keeps the tab.
- **Player comparison** (Analytics → **Player comparison**): up to five players side by side.
  - **Add players** by name and server in the box above, with **Compare** on a profile or on the player card, or
    by ticking players in the results of Player Search and pressing **Compare n players** there (five at most).
    The × beside a name takes a player out; **Clear all** empties the comparison. Each player has a colour of
    their own.
  - **Statistics**: win rate, battles, average damage, Personal Rating, experience, frags and survival, and
    battles, win rate and average damage of the last 28 days. The best value of each line is marked. A hidden
    profile shows dashes.
  - **Charts**: win rate and average damage per day for the last 28 days, one line a player, from the days
    Foretop looked at each of them.
  - **Ships in common**: the ships at least two of the players have battles in, with each one's win rate and
    battles; the best win rate among those with 10 battles or more is marked.
  - In a wide window the statistics stand beside the charts or the ships; in a narrow one the buttons at the top
    choose which of them has the page.
  - The comparison lasts until you close Foretop; it is not stored. A player added to it is loaded like an
    opened profile (one statistics request, saved like any other), but is not put on the recently viewed list.
- **Dashboard: the players card has three lists**, chosen with the buttons at its top: **Met most** (as before),
  **Viewed** (the profiles opened last) and **Searched** (the searches made last; a click makes one again on Player
  Search).
- **Live Battle: Retry for one player.** A row whose statistics could not be loaded says "Failed" (up to 1.13:
  "Error") with **Retry** beside it; the row menu has the same as *Load statistics again*. Only that player is asked
  for again, the other rows stay, and the battle in the history gets the player's statistics. Not offered for a
  recorded battle, which shows the statistics of its time.
- **Live Battle between battles** says what the game is doing: waiting for a battle, the game is not running, the
  game folder was not found (with a button to Settings to choose it), or battle detection is switched off (with a
  button to Settings). Below it, the last recorded battle (map, battle type, how long ago, strength estimate) with
  **Open**. In a short window or at a large text size the explanation of how detection works steps out, so the page
  does not scroll.
- **Live Battle without an application ID**: the notice has an **Add application ID** button that opens Settings.
  With a roster on screen it says that ships and players are shown and only the statistics are missing.
- **A dot on "Live Battle" in the sidebar** while the game is in a battle, also when another page or an older battle
  is open.
- **Live Battle rebuilt so that a whole battle fits on screen.** On a 1920 × 1080 screen at a text size of 150 % the
  team tables had room for two of eleven statistics and the page for about nine of twelve players. The page is now
  laid out as follows:
  - **One header line**: map, where the roster comes from, battle type, tiers and team size, date, server and client
    version; Comparison, Refresh and Open replay… on the right.
  - **A strip with both teams' averages** (PR, win rate, damage, battles) around the estimated strength split, in
    place of the line of averages above each table.
  - **Two lines in every cell**: the player in the ship of this battle above, the whole account below. The four ship
    columns (SHIP BTL, SHIP WR, SHIP DMG, SHIP PR) are gone as columns; their values are the upper line of BATTLES,
    WR, DMG and PR. New: average XP in the ship, as the upper line of XP.
  - **The enemy table mirrors the friendly one**, so the statistics of both teams meet in the middle of the page.
  - **Rows share the height of the window** (32 to 46 units for two lines), so 12 players a team are on screen
    without scrolling up to a text size of 150 % on a 1920 × 1080 screen.
  - **In a narrower window** the ship moves under the player's name, then statistics step out: 7 days, XP, battles,
    karma, damage. Win rate and PR always stay. The Columns button shows a dot and names the columns without room.
  - **Sort and filters in one line.** Where the controls have no room they fold into a Filters button that says what
    is set and opens them as a menu, with Reset.
  - **Columns** now also chooses the lines of a row (In this ship, Whole account); the button reads "Columns 5/7".
  - **A set statistics filter replaces the account line.** With Tier VIII+ chosen, the lower line of every cell shows
    the filtered values in place of the whole account and is marked "VIII+"; the whole account stays in the row's
    tooltip. The switch Overall / Filtered / Both is gone.
- **Ship Intelligence in the new look, on pages that do not scroll.** The five pages are tabs under the page name:
  Ship database, Armour viewer, Ship comparison, Equipment & upgrades and Your ships (up to 1.13: Ship Statistics).
  - **Ship database.** Find box, nation, class buttons, tier and availability in one line (in a narrow window the
    find box and a **Filters** button that opens the rest); the table shows the rows that fit and turns pages with the two arrows or Page Up / Page Down. A click on a column
    header sorts all ships, not only the page. New columns: the average damage, win rate and ships destroyed of all
    players in the ship (from wows-numbers, as for the Personal Rating). Columns step out in a narrow window.
  - **A ship opens with five tabs**: Overview, Armament, Armour, Equipment & upgrades and Player performance.
    **Overview** has six figures in a strip, the picture with the description, and all characteristics as one list
    under headings. **Player performance** shows what all players average in the ship beside your own results in
    it, with **Open your battles in this ship** (Battle History with the ship in its find box) and **All your ships**.
  - **Armament tab (new).** *Main battery*: a drawing of the ship from above with every turret where it stands and
    the arcs it can fire into (dead zones cut out), the figures of the guns and the turret armour. *Shells*: one
    shell at a time (AP, HE, SAP) with its figures, a chart of penetration by range with the ship's own belt as a
    line, and the table by range. *Secondary battery, anti-aircraft and torpedoes*: every gun with mounts, reload,
    shell damage, fire chance and penetration; the anti-aircraft zones with reach, damage per second and hit chance;
    torpedoes with range, speed, damage, detectability and the launchers' arcs. Ships with torpedoes can switch the
    drawing between guns and launchers. In a narrow window the three cards become a choice of one.
  - **Armour viewer.** Layers at the left, the model in the middle (the view choice in its head, the meaning of the
    colours under it), and at the right the selected plate or the **Armour table** of all plates. The plate card
    now also says what gets through it: the calibre from which AP overmatches it (thickness × 14.3) and the HE
    penetration it takes. **Profile + plan** shows the profile alone where the window is too low for both.
  - **Ship comparison**: the lines in groups (survivability, main battery, …), a page at a time.
  - **Equipment & upgrades**: the upgrades by slot as one list with the effects under each name; modules, what they
    change between stock and fully upgraded, and the consumables as a second list.
  - **Your ships**: totals in a strip (battles, win rate, Personal Rating, average damage, ships played) above the
    table, which pages, sorts over all ships and has a find box.
  - **Ship data is read again once after this update** (about ten seconds in the background): the saved data gains
    where every gun and launcher stands and where it can train to, the secondary guns' reload and shells, and the
    anti-aircraft zones.
  - Not shown, because the game files give Foretop no verified source for them: the in-game ship ratings (0–100)
    and spotter-aircraft range of the design.
- **Replays in the new look, on one page that does not scroll.** The list, the map with its timeline and the
  details stand side by side; a window too narrow for the three shows one and offers **List / Map / Details** in
  the page head.
  - **Team points, ships afloat and capture points** for the moment on screen, in a line above the map. The points
    are read from the replay itself (both teams start at 150 in Domination; a ship sunk gives and takes points).
    A replay without this data has no such line.
  - **Capture progress on the map**: an arc on the capture point while a team is taking it; the ring is dashed
    while both teams are inside.
  - **Ships sunk as marks above the slider**, in the colour of the side that sank them; a diamond where your own
    ship was involved.
  - **Details** as cards: Battle (map, type and mode, your ship, result, length, game build), Kill feed, Chat and
    Ships (both teams with health). In a low window they turn pages.
  - **The list** has a filter box (map or ship) and shows the replays that fit, a page at a time; Page Up / Page
    Down turn the pages.
  - **The controls under the map** fold in a narrow window: the map layers (Trails, Names, Chat, Debug) into a
    **View** menu, the speeds into a list. Without a battle clock in the replay, the clock shows the replay time.
  - **Full view** keeps the details beside the map.
- **Clans in the new look, on one page that does not scroll.** The search box is in the page head; **Search
  results** and **Tracked clans** are two tabs with a paged table each. An open clan has its figures in a strip
  (members, commander, created, joined, left, last check) and four tabs: **Members** (sorted over all members by a
  click on a column, with a box to find a member, win rate in its rating colour), **Joined**, **Left** and **About**.
  While a clan loads, **Cancel** stops it; Esc or the arrow beside the name leads back to the lists. A search that
  failed says so and has **Try again**.
- **Settings in the new look, in seven sections** listed at the side (a choice in the page head in a narrow
  window): General, Appearance, API, Interface, Data, Detection check and About. The page does not scroll; a long
  section turns pages. Every setting of 1.13 is there and **Save** works as before, for all sections at once.
  Settings opens on API while no application ID is saved. Texts that point into Settings name the new sections.
- **Analytics in the new look, on pages that do not scroll.** The page has five tabs: **My performance**, **My
  ships** and **My tiers** (your own results), **Battle overview** (the earlier *Recorded battles*: who you met)
  and **Player comparison**. Every figure and calculation is the one of 1.13.
  - **One part at a time.** Each tab of your own results has its parts as buttons under the filters: Summary, Last
    battle, Trends, Battles and Compare periods; Best and worst, Damage and win rate and Compare ships; By tier,
    Compare tiers and PR over time. The part chosen fills the page, and each tab remembers its part. Up to 1.13
    all of them stood under each other on one long page.
  - **Filters in one line**: source (whole account or recorded battles), tiers, classes, period, **Ships** and
    **More**, which opens every filter (tier shortcuts, minimum battles, dates, nation, battle type) with the
    labels of the filters that are set. A narrower window keeps the source and the tiers in the line; a narrow one
    has the parts as a list and **Filters** and **Ships** as two buttons.
  - **Nothing scrolls.** Tables show as many rows as fit and turn pages with the arrows or Page Up and Page Down;
    a click on a column header sorts all rows, not only the page in view. The figures of the summary and of the
    last battle are tiles that turn pages; bar charts turn pages on one scale; cards that do not fit side by side
    (Battle overview, Best and worst, a low window) turn pages of whole cards.
  - **A part with nothing to show says why** and offers the way out: *Show recorded battles* for a part that goes
    battle by battle while the whole account is chosen, *Show the whole account* while nothing is recorded yet,
    *Clear filters* where the filters leave no battle.
  - **Damage and win rate, Compare ships:** a **Chart / Table** switch in place of the table under the chart. **PR
    over time:** the lines are chosen behind the **Lines** button. **Battle overview:** four figures in a strip
    above the cards; the ten maps and your ships or battle types are on the second page of cards where the window
    has no room for all six.
- **Fixed: a profile opened in the first seconds after the start kept ships without name, tier and class.** The
  ship list and the game's ship data load in the background; a profile opened before them listed "Unlisted ship"
  lines and had no shares by class and tier until it was opened again. Now the profile on screen takes the ships
  as soon as they arrive.
- **Fixed: tracked clans were checked in development runs that were meant to leave the network alone.** The timer
  that checks tracked clans started as soon as the Clans page was created, not when the app asked for it. In
  normal use nothing changes: the checks start with the app as before.
- **Changed for existing settings:** a hidden ship column of 1.13 or earlier has no counterpart any more. If all four
  were hidden, the ship line is off; otherwise the ship line shows, hidden ship columns included. A statistics
  filter that was set to Overall or Both now shows filtered values, like Filtered before. The Teams /
  Comparison switch is now one Comparison button, and the badge beside each team name ("TIER VI+", "RANKED") is
  replaced by the label of the account line and the text of the Filters button.
- Not part of this version: the battle overlay of the design.

## 1.13.1 — 2026-12-04

- **Fixed: lists that open from a button were too large at a text size above 100 %.** Since 1.12.0 the column list of
  Live Battle, every drop-down list, the ship list of the Analytics filters and the name suggestions of the profile
  search took the text size twice: at 150 % they came out at 225 %, larger than the rest of the interface, and the
  column list no longer fitted the screen (the "Show all" button and the note below the list were cut off). They now
  have the text size of the window they open in. Tooltips and right-click menus were not affected.

## 1.13.0 — 2026-12-04

- **Clan tags in the colour of the clan's Clan Battles league.** In the team tables of Live Battle, a clan tag now
  has the colour the game gives it: purple for the Hurricane League, green for Typhoon, gold for Storm, silver for
  Gale and bronze for Squall. The tag of a clan that has not played Clan Battles stays grey. The row's tooltip names
  the league. As in the game, the colour is that of the league the clan reached in its latest season, also between two
  seasons. The four dark themes use the game's own colours; Light and Chart Room use darker colours of the same hues,
  which can be read on a light row.
- **Where the league comes from.** The documented Wargaming API does not give it. Foretop asks Wargaming's clan site
  (clans.worldofwarships.eu, .com and .asia) once per clan in the battle and reuses the answer for 12 hours. Only
  clan IDs are sent: no application ID and no account IDs. Wargaming does not document this interface and may change
  it; when it cannot be reached or answers in another form, the tags stay grey and everything else works as before.
  Settings → Game → *Colour clan tags by Clan Battles league* turns the lookup off. The league is kept with a recorded
  battle; battles recorded before this version have no colours.

## 1.12.1 — 2026-12-03

The remaining items of the December 2026 audit. No new features.

- **Your results.** A battle without a result now says why. With a hidden profile it reads "your profile is hidden,
  so the Wargaming API gives no totals to measure the battle from"; when the account totals could not be read while
  the battle ran it says that instead. Before, both looked like a battle type the API keeps no totals for.
- **Replays.** Opening a replay no longer holds up the pages that read the game's files (Ship Intelligence, the
  replay facts of your battles) until it is decoded: only the short read of the definitions and of the map does.
  One replay is decoded at a time, and choosing another replay stops the decoding of the one before.
- **Battle History and Ship Database in a narrow window.** Column headers are no longer cut off; the table scrolls
  sideways instead.
- **Colours.** The selected row in the Dark theme is easier to tell from the others. The team colours that were
  hard to read as text in three themes are lighter (blue in Combat Information Center and Neon Christmas, red in
  Steel). The replay list shows its selection in the theme's colours instead of Windows' own.
- **Questions Foretop asks** (closing during a battle to install an update, opening a file, saving the CSV) appear in
  a window in Foretop's theme and text size instead of a Windows message box. The message for a start that failed
  stays a Windows message box: it must work when nothing of Foretop could be loaded.
- **Readme.** The screenshots show the current pages.
- **For developers.** Tier and class texts, two value converters, the rating of one battle and two steps of the
  statistics cache are written once instead of several times (`ShipLabels`, `RatioToWidth`, `AllEqual`,
  `PersonalRating.OfBattle`). `docs/themes/themes.json` is in step with the generated theme files again: 1.12.0 had
  put the border colour of input fields and one team colour into the generated files only.

## 1.12.0 — 2026-12-03

Fixes from the December 2026 audit (its P0, P1 and P2 items). No new features.

- **Starting.** A start that fails (settings file or database in use, no write access) now says why, writes the reason
  to the log and ends. Before, Foretop could stay running without a window and block every later start. A settings
  file that cannot be read as JSON is set aside as `settings.json.broken-<time>` and Foretop starts with default
  settings; a settings file that is only in use stops the start instead, so your settings are never overwritten with
  defaults. Values outside their range (edited by hand) are brought back into it.
- **Database.** Before a new version changes the database's format it saves a copy to
  `archive\before-format-<n>\` (removed by the cleanup after 90 days). A database written by a newer Foretop is no
  longer opened by an older one (it says so and keeps the file as it is).
- **Privacy cleanup and the PC's clock.** When the clock is suddenly more than 30 days ahead of the last cleanup, the
  cleanup waits until the date is confirmed 12 hours later, so a wrong clock cannot delete 90 days of data at once.
- **Replays.** A replay with damaged position data no longer freezes Foretop. While the game is updating, replays and
  the replay facts of your battles wait instead of being marked "could not be read" for good; battles marked that way
  by earlier versions are tried again.
- **Ship data.** Data read while the game was updating is no longer saved as the new build's, which hid new ships
  until the cache was deleted by hand. A cache that holds another build than its name says is read again.
- **Your results.** Two battles waiting for their result at the same time (you left one early) are told apart by the
  ship that gained the battle; when that is not possible the result carries a note. The battle rating is shown and
  summed for Random battles only: the values it compares with are averages of Random battles. Ratings stored for
  Ranked and Co-op battles stay in the database but are no longer shown.
- **Battle History.** Battles watched live are saved again in the cases where they were skipped.
- **Analytics → My performance.** The battle table no longer goes empty after a reload.
- **Game started as administrator.** Foretop now sees that the game is running and uses the folder from Settings or
  the known install folders. Before, it said "Game is not running" whatever folder was set.
- **Updates.** A check that fails (no network after sleep, GitHub's rate limit) keeps an update found earlier and is
  tried again an hour later instead of a day later. The download can be cancelled and gives up when the server sends
  nothing for 30 seconds. When the installer did not install the update, the next start says so and names the
  installer's log. During a battle Foretop asks before it closes to install.
- **Answers in an unexpected form** from the Wargaming API, wows-numbers, WoWS Karma and GitHub are treated as "not
  available" instead of an error message.
- **Keyboard and screen readers.** Every control shows where the keyboard focus is, controls without a text have a
  name for screen readers, and in Replays Space presses the focused button instead of always playing or pausing.
- **For developers.** A second test project for the app layer (`tests\Foretop.App.Tests`) and a GitHub Actions
  workflow that builds and tests every push.

The audit's P2 items:

- **Ranked battles in a division** are counted: Ranked statistics (Live Battle, profiles, your results) are now the
  sum of solo and division battles. Before, only solo battles were read.
- **Without a connection.** Once a request has failed on all its retries, the next ones are tried once for a minute
  instead of four times each, so a battle's table gives up in seconds, not minutes. A failed download of the expected
  values (wows-numbers) is not tried again for 15 minutes; an older table keeps being used meanwhile.
- **Live Battle.** A name the API rejects shows "Player not found" for that player only, not an error for the whole
  battle. A row can no longer stay on "Loading ship statistics…" because two updates arrived in the wrong order.
  While you look at an older battle and a battle is running, **Back to current battle** returns to it. With every
  answer already saved, a battle's statistics no longer load on the thread that draws the window.
- **Battle detection.** Switching detection off and on during a battle finds the running battle again. A battle file
  that cannot be read is logged once per version of the file, not at every poll.
- **Your results.** A battle that starts while the API cannot be reached shows "In battle" and gets its result if the
  API answers during the battle (before: "No result" for good). A battle Wargaming never counted is given up after a
  day also while Foretop keeps running, not only at the next start.
- **Battle History after a time change.** After a daylight-saving or time-zone change, a battle opened again from its
  replay updates its entry instead of adding a second one, and its replay facts are found again.
- **Analytics.** A chart's own filter combined with "Last N battles" picks from those N battles only. A ship or
  nation picked for the whole account stays picked and shown after switching to Recorded battles. When your per-ship
  statistics cannot be reloaded, the totals already shown stay and the note gives the reason. The "Battle rating"
  trend (Rolling and Overall average) now gives the same number as the PR card for the same battles.
- **Replays and Ship Intelligence.** Opening a second replay while the first is still being read shows the second.
  Ship data read again (after a game update) no longer takes you from Armour, Statistics or Comparison back to the
  ship's profile; a comparison shows the new data, and Stock / Fully upgraded applies to it at once.
- **Damaged files.** A damaged or crafted replay or game data file can no longer make Foretop reserve huge amounts of
  memory; it is reported as unreadable.
- **Errors.** The error box says that Foretop keeps running and where the log is, appears once per error instead of
  once per repeat, and offers to close Foretop at the third error within a minute. An error that ends Foretop is
  written to the log first. Messages on the pages give the reason in plain words ("The server could not be reached")
  instead of the technical text. Background work that fails is logged instead of being lost.
- **Logs.** One damaged monthly zip no longer stops the archiving of the other months; a log is deleted only after
  its zipped copy was compared with it byte for byte; log entries that could not be written are counted and reported
  in the next entry.
- **Privacy cleanup.** A database that was set aside as damaged (`archive\<date_time>\`) is now **deleted 90 days
  after it was set aside** (before: kept until you deleted it), because it holds other players' data like the live
  database. Deleted rows are overwritten in the database file. The account named in Settings → Your account keeps
  its snapshots even if no battle of it was recorded yet.
- **Memory and background work.** The index of the game's files (about 94 MB) is released after 5 minutes without
  use and read again in about a third of a second when needed. The status refresh stops while the window is minimised
  or another page is shown. Opening Foretop no longer searches for the game folder or lists the installed fonts for
  the Settings page; both happen when that page needs them. Changing a setting no longer rebuilds the battle tables
  unless it affects them.
- **Keyboard.** In every table whose rows open on a double-click, Enter on the selected row does the same.
- **Readability.** In all six themes every text colour now has a contrast of at least 4.5:1 on its background (the
  Light theme's secondary text and coloured values are darker, the Dark theme's faintest text is lighter), input
  boxes and tick boxes have a clearer edge, and sunk ships in the replay's team lists are easier to read.
- **Narrow windows and large text.** The page list scrolls when it does not fit. Nothing is cut off at the smallest
  window size any more in Live Battle's second toolbar, the Ship Intelligence tabs, the ship profile, the Replays
  list, Battle History and the Analytics filters. Tooltips, right-click menus, drop-down lists and the startup
  window follow Settings → Text size.
- **Loading, empty and error states.** Dashboard, Battle History, Statistics and My performance say when they are
  loading; Battle History, the replay list and the Ship Database say when there is nothing to show; Dashboard and
  Statistics show an error instead of staying empty; errors in Player Search, Battle History and the application ID
  test are red.
- **Theme switch.** Cards and chart bars take the new theme's colours at once.
- **Installer.** Uninstalling removes Foretop's "Start with Windows" entry when it points at the removed
  installation. Running the installer by hand while Foretop is open asks Foretop to close first.
- **For developers.** The development switches (`--snapshot`, `--open`, …) are compiled only into Debug builds and
  builds made with `-p:DevSwitches=true`; a release logs the switches it ignored. `--data-dir`, `--minimized`,
  `--software` and `--anonymize` work in every build. `build\build.ps1` refuses uncommitted changes (`-AllowDirty` for
  a trial build, marked by `NOT-FOR-RELEASE.txt`), starts from clean output, restores the package versions recorded in
  `packages.release.lock.json`, checks the version of the built exe and writes `SHA256SUMS.txt` in the form
  `sha256sum -c` reads. `global.json` names the .NET SDK. The PR formula exists once (`PersonalRating.FromSums`).

Decisions taken after the audit:

- **Updates are checked against the publisher's signature.** Until now an installer was checked against GitHub's
  checksum only, which comes from the same place as the file: someone who took over the GitHub account could have
  published an installer that passes. Every release now carries a signature of its installer
  (`Foretop-<version>-x64.msi.sig`), made with a key that is kept off GitHub. Foretop checks it before it downloads
  anything, and does not install an update whose signature is missing or not the publisher's ("The update was not
  installed: ..."). An old installer cannot be offered again as a new version. Versions up to 1.11.3 do not check and
  update as before; from this version on, a release without the signature file is not installed automatically.
  Windows SmartScreen still warns about a downloaded installer: that needs a bought code-signing certificate.
- **Karma is off until you turn it on.** A new installation no longer sends the account IDs of the players in your
  battles to WoWS Karma unasked; Settings → Game → *Show karma from WoWS Karma* turns the column and the lookup on.
  An existing installation keeps its setting (on, unless you turned it off).
- **Ranked battles waiting for their result at the update.** At its first start this version closes such a battle
  without a result ("No result", with the reason in the tooltip). Its totals at the start were read by the version
  before, solo battles only; measured against the new sum it would have shown every division battle you ever played
  as one result. Ranked battles started with this version are measured as usual.
- **For developers.** `build\build.ps1` signs the installer (`build\signing-key.ps1` makes and keeps the key; `-Unsigned`
  for a trial build) and refuses to build a release when the key is missing or is not the one in the source. The app
  tests no longer start the whole app: with a Foretop running on the PC they failed and brought its window to the
  front.

## 1.11.3 — 2026-12-02

- **Old update installers are removed.** The updater kept every downloaded installer (about 57 MB each) with its
  install log and script in `%LOCALAPPDATA%\Foretop\updates`. Now only the newest version's files stay; older ones and
  unfinished downloads are removed shortly after start and then once a day.

## 1.11.2 — 2026-12-02

- **Privacy: other players' data is deleted after 90 days.** Foretop keeps everything on your PC and has no server;
  now data about other players (names, statistics snapshots, battle rosters and their statistics, clan members and
  departures, old log archives) is also removed automatically once it is 90 days old, shortly after start and then once
  a day. A player who deletes their Wargaming account thereby also disappears from Foretop (GDPR right to erasure).
  Recorded battles older than 90 days keep the battle and your own entry and say *other players removed after 90 days
  (privacy)*. Your own results stay. A new **Privacy and stored data** card in Settings explains what is stored, for how
  long and what is sent where, and shows what the last cleanup removed.

## 1.11.1 — 2026-12-01

- **Live Battle: SHIP DMG.** A new column shows each player's average damage in the ship they are playing in this
  battle (DMG stays their average over all ships). It is coloured against that ship's expected damage from
  wows-numbers, from 10 battles in the ship; it can be sorted ("Ship avg damage") and turned off under Columns.

## 1.11.0 — 2026-11-30

- **Live Battle: choose the columns.** A new **Columns** button (and right-click on a column header) lists the
  statistics columns with a tick each: battles, win rate, damage, XP, PR, karma, ship battles, ship win rate, ship PR
  and the last 7 days. Untick the ones you don't want; both teams follow, and the choice is kept for the next start.
  Player and ship always show; **Show all** brings everything back.
- **Neon Christmas theme.** A seasonal theme for the holidays (Settings → Theme), removed again after the season;
  anyone still using it then goes back to System. Combat Information Center's layout, font and dense rows with a cyan
  interface, emerald success colours, a thin row of small cyan, green and red lights under the top bar, a green and red
  line under the logo and three snowflakes in the sidebar. All of it is static (no animation). Rating, class, team and
  armour colours are unchanged. Switching to another theme removes the decorations.
- **Fixes.** A damaged replay with a huge packet size is reported as a cut-off packet instead of failing to open. A
  replay whose `playerName` is not text no longer breaks the player list. Counting your battle result no longer
  holds up the next battle's starting totals while ship statistics and expected values are fetched.

## 1.10.1 — 2026-11-26

- **Battle History: YOUR PR.** A new column shows your Personal Rating in each battle (the wows-numbers formula on
  that one battle, with the expected values of that day; the same battle rating as in Analytics). It fills in about
  30 s after the battle, also while the page is open ("…" until Wargaming counts the battle); "—" for replays and for
  battles counted together with another one; the tooltip says why. The compare panel shows it too.

## 1.10.0 — 2026-11-18

- **Clans.** A new page finds a clan by tag or name and shows its details (members, creation, commander and founder,
  renames, description), who joined in the last 30 days (official join dates) and every member with rank, join date,
  days in the clan, Random battles, win rate and last battle; double-click opens a profile. **Who left** is recorded by
  Foretop, because the Wargaming API lists only current members: each time Foretop checks a clan it compares the list
  with its previous check and shows departures with the dates between which they happened. *Track* checks a clan every
  6 hours while Foretop runs. Live Battle: right-click a player → *Open clan*.
- **Live Battle: statistics of other game modes.** A Mode list above the tables switches every column between
  Random, Ranked, Co-op and Operations, or follows the battle on screen (*Battle's mode*). Battles, win rate, damage,
  XP, ship battles and ship win rate, the tier filter and the team averages all follow it; the badge next to the team
  name says which mode is shown. PR, ship PR and 7 days exist for Random only and are left out in other modes;
  Operations have no damage or kills in the API ("—", never 0); win-rate colours apply to Random and Ranked only. The
  other modes come with the same API calls (no extra requests); statistics cached by older versions are fetched again
  once, or used as they are when the API cannot be reached.

## 1.9.0 — 2026-11-18

- **Karma from WoWS Karma.** Live Battle has a KARMA column: each player's in-game karma as WoWS Karma
  (wows-karma.com, a community site) reports it, negative in red. The row tooltip adds the site's own karma and its
  performance, teamplay and courtesy ratings; right-click → *Open on WoWS Karma*. One request per battle for all
  players (Europe, North America and Asia each have their own WoWS Karma), reused for 6 hours; players the site does
  not know show "—". Settings → Game can turn it off. In a narrow window the column steps aside after 7 days, XP and
  ship win rate.

## 1.8.2 — 2026-11-18

- **Right-click menus follow the theme.** The Live Battle row menu (open profile, official profile, wows-numbers,
  copy name) used the Windows light menu, where the dark themes' light text was almost unreadable. Menus now use the
  theme's panel, text and highlight colours.

## 1.8.1 — 2026-11-18

- **Live Battle: ship battles and ship PR in their own columns.** SHIP BTL (battles in the ship of this battle) and
  SHIP PR (Personal Rating in that ship) sit next to SHIP WR; before, ship battles were a small grey number after the
  ship win rate and ship PR was only in the tooltip. Ship PR is coloured from 10 battles in the ship. In a narrow
  window they step aside after 7 days, XP and ship win rate, before PR and damage.

## 1.8.0 — 2026-11-17

- **Startup screen.** While Foretop opens it checks, and shows: its data, the game installation, the Wargaming API
  (one light request with your application ID: connected, offline, ID missing or rejected) and GitHub for a newer
  Foretop. It hands over to the main window by itself (a few seconds longer when something needs attention; a click
  or Enter opens Foretop at once). Each check gives up after 6 s and carries on in the background. Not shown when
  Foretop starts minimised; Settings → Interface can turn it off.
- The theme generator is now in the repository (`tools/themes/make_theme_xaml.py`).

## 1.7.1 — 2026-11-16

- **Live Battle tables: full player and ship names.** Columns are sized to what they show (measured, not fixed
  widths), with the same widths in both team tables so they line up; spare width goes to the player and ship names.
  Ship names like Rhode Island, Petropavlovsk, Ignis Purgatio, Charles Martel and Oktyabrskaya Revolutsiya are no
  longer cut. When the window is too narrow, less important columns step aside first (7 days, XP, ship win rate, PR,
  damage; the team header says which) and come back when there is room; battles and win rate always stay. Only in a
  very narrow window are names shortened, splitting the space so the fewest are cut; hovering a row shows the player
  and ship in full. Number headers are right-aligned over their values.
- Developer switch `--window` can now be larger than the monitor (tests of 2560×1440 and 3440×1440 on a smaller screen).

## 1.7.0 — 2026-11-16

- **Replays from an older game version** are read with that version's definitions when the game still has its files
  (it keeps the previous version after an update): player names, teams and events are no longer lost. Otherwise the
  replay opens with a note that some details may be missing. Repeated replay warnings are shown once.
- Test ships in Live Battle: account values only, a TEST tag before the ship name, and "—" instead of 0 battles.
- **Three new themes** in Settings → Theme, besides Dark and Light: **Steel** (today's dark look with higher contrast and
  team colours that differ in lightness), **Chart Room** (light, paper and navy ink with brass, serif headings) and
  **Combat Information Center** (near-black, sharp corners, Bahnschrift, blue vs orange teams that colour-blind players
  tell apart). Themes now set corner radii, interface and heading fonts and table row height, not only colours; the
  font chosen in Settings still overrides the theme's. The replay map keeps readable team colours on light themes.
- Filter chips keep their height in taller rows, show the checked state clearly and react to the mouse.
- Player Search finds a player by account id (digits, as in profile links).
- Profiles opened from a battle use that battle's server.
- A game update while Foretop runs: the previous complete game version is used until the new one is fully written, and
  Ship Intelligence reads the new version when shown.
- Battle results of one check are stored together (all or nothing), and the API calls no longer hold back the start of
  the next battle.
- Logs older than 30 days are packed into one zip per month under the data folder's archive (nothing is lost).
- Ship profile: other torpedo modules of the ship are named next to the torpedoes.
- Replays keep the images of at most six maps in memory.
- **Analytics → My performance: filter toolbar and tier analysis.** Source (whole account or recorded battles), tiers
  (several, Shift+click ranges, VI+ / VIII+ / X+ shortcuts), minimum battles per ship, period, class, nation, ships
  and battle type, shown as removable labels; every section follows. New: best and worst performing ships (PR, win
  rate, damage, battles), average damage and win rate per ship / tier / class, ship comparison with totals, tier
  performance table (click a tier to filter), tier comparison (two or three groups, absolute and relative
  differences), PR over time for several tier lines with the account PR as reference. Each chart can add its own class
  filter, which only narrows. All values are totals ÷ battles; missing values stay "—".
- Replays: damaged, cut-off or unusual replay files show a message instead of the error dialog; one unreadable replay
  no longer stops reading the others for battle details; very large unpacked sizes are refused. Playback pauses when
  you leave the page.
- API requests: the request queue can no longer stop (which would have left every lookup waiting).
- Updates are installed only with GitHub's checksum and only from GitHub over https.
- Refresh on a recorded battle never saves, also when pressed twice, and uses the battle's server.
- Ship Database: most premium ships (game group "special") are now "Premium", not "Special"; ship data is read again
  once for this.
- Live Battle: "7 days" / "28 days" show "—" instead of months of activity when the last snapshot is old; class and tier
  filters also apply to ships the API list omits. Profiles opened from a battle use the real name with --anonymize.
- Player Search checks the name format before asking the API; offline players without a cache say "unavailable"
  instead of "no data"; Ship Statistics no longer keeps the previous account's figures; a battle whose end was missed
  no longer holds back later results; a damaged game index during a game update is a readable error.
- Database: indexes for the history list and the result checks (schema 6).
- **Replays: positions were off on most maps.** The map size was read from the game's map settings in only one of
  the two forms the game uses; 53 of 58 maps fell back to one fixed size, so ships, capture points and smoke were
  drawn up to 14 % too far out (maps of 32 km) or pulled towards the centre (smaller maps). Fixed; every element now
  goes through one shared transformation.
- Replays: zoom at the pointer (wheel, + / −, up to 8×), drag to move, double-click for the whole map, overview
  while zoomed; **Full view** (F); **Debug** overlay (bounds, origin, coordinates, scale, zoom); the timeline gets its
  own full-width row; side panels slimmer on small windows; trails meet their ship.
- **Refresh** on a recorded battle no longer replaces the statistics recorded at the time, and opening the replay of
  a battle recorded live keeps the live statistics.
- Saving Settings no longer clears the account name learned from a battle.
- Battles are recorded in History also without an application ID, and when their statistics load is interrupted.
- Cancelled API requests (an abandoned battle, an old search) are dropped at once instead of using request slots.
- Faster start (ship data read in the background) and no UI pauses for a profile's recorded battles; no reloads every
  2 minutes after a battle unless a result changed; missing ship icons are not re-requested on every update.
- The update notice comes back after a restart. Map names on Dashboard and History use the game's names. Fixes for
  the 7-day column under a tier filter, stale-cache dates, date sorting on the Dashboard, CSV export to an open file,
  chart hover after a data change, chart fonts, "% WR" without data, plural texts.
- Best performing ships also ranks ships the API's ship list omits (tier from the game files).
- Audit report: docs/AUDIT_2026-11-16.md.
- README: screenshots of Live Battle, My performance, Replays and Ship Intelligence.
- Player Profiles → **Best performing ships**: filter by tier (All tiers, or any of I–XI together) and minimum
  battles (1+, 5+, 10+, 20+, 50+, 100+ or custom; 20+ by default). The ranking, title and scale follow at once; the
  line under the filters shows the active filters, how many ships match and which ships are not ranked (no PR,
  unknown tier). Kept for the session. PR per ship is unchanged.
- Developer switch `--anonymize` (player names → "Player 1, 2…", clan tags hidden) for publishing screenshots.

## 1.6.0 — 2026-11-15

- **Analytics → My performance**: your own battles over any period (last battle, last 5 … 100, all, date range) with
  battle type, class and tier filters: last-battle report, period statistics, trend charts with hover details
  (per battle, rolling, overall average), battle history with search, filters, CSV export and click-to-open, period
  comparison, tier analysis (recorded battles and your whole account) and ship performance. Each value is tagged API,
  replay or calculated; unknown values show "—".
- New per-battle data: spotting damage, potential damage, main battery and torpedo hits/shots (your ship's totals
  before and after the battle), base XP, team position by damage, kills and time survived (from the replay, checked
  against the API), battle rating (PR formula on one battle, calculated). Stored with each result and not
  recalculated later.
- Dashboard: "base XP" was the XP the API counts, including Premium Account and bonuses; it is now labelled XP.
- Database: an error while opening is no longer taken as a damaged file straight away. Foretop retries, lets SQLite
  check the file, and only then sets it aside, moving the database and its log files together (a file in use stops
  the move). Before, a database could be set aside without its newest data.
- Line charts show the battle or value under the mouse.
## 1.5.0 — 2026-11-15

- **Live Battle: statistics filter by tier.** All tiers, Tier V+ … X+ or Tier XI only: battles, win rate, damage, XP
  and PR are recalculated from each player's per-ship statistics (weighted totals; PR over the same ships). Overall /
  Filtered / Both views, a badge on each team table, team averages and strength estimate follow; the player tooltip
  shows overall and filtered side by side with kills, survival and K/D. Remembered if you want. Recorded battles keep
  their filtered values. The old "Tier" filter for rows is now called "Ship tier".

## 1.4.0 — 2026-11-15

- **Updates from GitHub.** Foretop checks for a new release after start and once a day. An **Update** button in the
  top bar shows the release notes; **Install and restart** downloads the installer, verifies it against GitHub's
  SHA-256, installs it and starts the new version (the portable version opens the download page instead).
  **Skip this version**, **Later**, and in Settings → About: automatic check on/off and **Check now**.

## 1.3.0 — 2026-11-15

- **Sidebar can collapse** to the page icons only (Collapse at the bottom, or Ctrl+B); page names show as
  tooltips, and the choice is remembered.
- **Player Profiles: tier and class filter** above the ship list, like the ship carousel filters: pick any tiers
  (I–X, ★) and classes (DD, CA, BB, CV, SS); a line adds up battles, win rate and average damage of the ships
  shown.
- **Settings: font and text size.** Pick any font installed on Windows, and a text size from 90 to 150 % (the
  whole interface scales, so nothing gets crowded or cut off). Both apply on Save.
- **Licence:** Apache License 2.0 (LICENSE, NOTICE), with THIRD-PARTY-NOTICES.txt for the .NET runtime and packages;
  all three ship next to Foretop.exe.

## 1.2.1 — 2026-11-15

- **Replays: chat.** The battle chat (team and all) plays along with the replay: the latest lines at the bottom left
  of the map, as in the game (switch with **Chat**), and the full log up to the current moment beside the kill feed,
  with the sender in their team colour. Click a line to jump to it.

## 1.2.0 — 2026-11-15

- **Replays**: new page that lists the game's replays and plays one back on the minimap: ship tracks with heading,
  health and names, ships out of view at their last known position, sunk ships, capture points with owner, smoke,
  battle clock, team lists and kill feed; 1–40× speed. Decoded with the client's own entity definitions.

- **Test ships** (the game's "demo without stats" ships, 52 in the current build) show no damage and no statistics
  anywhere: only name, nation, tier and class are read from the game; their pages show a notice instead of
  characteristics, armour and equipment; they cannot be compared; per-ship player results for them are not shown and
  do not count towards PR; Dashboard results and Replays hide their damage and hit points.
- Ship Database: the list no longer comes up empty ("0 of 1,246") after the ship data is reloaded while the page is
  open (the nation filter lost its value).
- Armour viewer: thickness bands use five distinct hues (violet, teal, green, amber, red) instead of shades of
  amber, and plates within a band are a little darker or lighter by thickness, so neighbouring plates stand apart.
- Armour viewer: the hull can no longer be dragged out of its panel; it stays inside, or covers the panel when
  zoomed in.
- Settings: a saved application ID is no longer shown; the field appears again with "Change".

## 1.1.0 — 2026-11-15

Renamed from Broadside to Foretop (settings and data move over on first start) and
rebuilt on the Foretop design.

- New shell: sidebar with Dashboard, Live Battle, Player Search, Player Profiles,
  Ship Intelligence, Battle History, Analytics and Settings; back/forward, breadcrumb,
  Ctrl+K search for players and ships, API and region status.
- Ship Intelligence, read from the installed game client: Ship Database (1,246 ships,
  filters), ship profiles with shells and penetration by range, Armour Viewer (the
  hull's armour model in profile, plan, bow and rotatable 3D views, zone toggles,
  plate details), Ship Statistics (your results per ship), Ship Comparison (up to
  four ships) and Equipment & Upgrades. Read once per game build in the background.
- Your results on the Dashboard: victory or defeat, damage, base XP, frags and
  survival for each of your Random, Ranked and Co-op battles, with totals for this
  session and today (from your account totals before and after each battle).
- Map names from the game client ("Tears of the Desert" instead of "naval mission").
- Live Battle: long player and ship names end in "…" instead of being cut off; the
  "7 days" column only shows when someone has 7-day data.
- Settings: "Your account" for the account name.
- Themed scroll bars.

## 1.0.0 — 2026-11-14

First release.

- Live Battle: automatic detection from `replays\tempArenaInfo.json`, both teams with
  win rate, battles, damage, XP, Personal Rating, ship stats and recent activity;
  colour coding, sorting, class and tier filters, progressive loading.
- Team comparison with averages, composition and a strength estimate.
- Player profiles: overall, ranked and recent statistics, most played and best ships,
  class and tier breakdown, all ships, win-rate history, shared battles.
- Battle history (reopen with the statistics of the time, compare two) and a
  statistics page across recorded battles.
- Open any `.wowsreplay` to see its teams.
- SQLite cache with compression, 30-day pruning and offline fallback; priority request
  scheduling within Wargaming's rate limit.
- Settings: region, encrypted application ID, game folder, theme (System, Dark,
  Light), compact mode, start with Windows, cache times, detection check.
- Per-user MSI installer and portable zip; self-contained, no .NET install needed.

Known limitations: battle results are not available (not in the file the game
writes); recent statistics build up from Foretop's own snapshots because Wargaming
removed its recent-stats endpoint; no national flags (not provided by the API).
