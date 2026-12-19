# Dr. Feelgood: Mod Conflict analyzer

Checks your enabled mods and tells you, in plain words:

* **which mods can't load** or can't work as meant: a mod listed in your mod list that isn't installed, a broken or empty mod file, a mod whose required mod is missing, turned off or loaded too late, a code mod made for another MeitouClient version, an RE_Kenshi plugin mod (MeitouClient doesn't run those), files a mod needs that don't exist, and the same mod installed twice;
* **which mods conflict**: two mods changing the same thing to different values. It tells you whose value the game uses (the one that loads later) and whose is lost;
* **how to order your mods**: suggested moves, each with its reason and how sure it is (see "Load order suggestions").

It needs MeitouClient 0.33.0 or newer.

## Install

Copy the four files of the release folder (`DrFeelgood.dll`, `meitou.json`, `Dr Feelgood.mod`, `README.md`) to `<Kenshi>/mods/Dr Feelgood/` and enable **Dr Feelgood** in the launcher. Turn it off before multiplayer unless every player has it (see "Multiplayer").

## How to use

1. Enable **Dr Feelgood** like any mod. It can go anywhere in the load order.
2. In the game, open **Mod Settings > Dr Feelgood** and press **Scan my mods**.
3. Wait. A scan reads every enabled mod and takes from a few seconds to about a minute. It runs in the background, so you can keep playing. **Cancel** stops it.
4. Read the **Summary** first (see "The summary" below): it says in plain words whether your mods look fine and what to do. **Open in browser** opens the full report, which starts with the same summary.

The scan **only reads**. It never changes a mod, your mod list (mods.cfg), your save or the game's data, sends nothing over the internet and never runs by itself. The last result is kept and shown again next time. If you change your mods or their order, the page marks it **OUT OF DATE** until you scan again.

## The summary

The first thing on the page and in the full report. It is written for any player: no game-data words, short sentences, and it is worked out from the same findings as the rest of the report, so its numbers always match.

1. **One verdict line**, then plain counts per kind ("1 mod will not work. 1 mod is missing something it needs. 1 mod has a missing file."):
   * "N problems need fixing before you play." Only when there is at least one problem.
   * "Your mods should work, but N things are worth a look." No problems, but something worth a look.
   * "Your mods look fine to play." Nothing of either.
2. **Fix these** (only when there are problems), at most 10, then "and N more". A problem is something that stops a mod working:
   * a code mod made for another MeitouClient version (or one MeitouClient refuses, or one missing its program);
   * a mod the game's own log said is missing something it needs;
   * a missing model or collision file (a file that can make objects unusable) that is not a stand-in;
   * a mod that is not installed, cannot be read or is damaged;
   * a required mod missing or turned off;
   * an RE_Kenshi mod.

   Each item names the mod, then says in one sentence what is wrong and in another what to do, for example "It was made for an older MeitouClient, so the game does not run it. Look for an update, or turn it off." A missing file is named with its kind and file name ("Its collision file "tent.xml" is missing from its folder"). The game's log lines count once per mod. The same problem in several mods is said once ("FASTR and yundao_hair_conversion: Each is missing 1 picture file..."), and each of those mods still counts.
3. **Worth a look** (only when there is something), at most 5:
   * a mod that puts things back the way the original game has them, undoing other mods' changes (one item per such mod);
   * one mod removing something another mod changes (one item per pair; a single thing or dialogue lines say "a small effect"), with "turn off A or B, or look for a version of one made to work with the other";
   * single missing cosmetic files (pictures, icons, hair, plants);
   * smaller can't-load problems (a requirement loading later, an empty mod, an unused mod-list line, built into MeitouClient, two copies);
   * conflicts that change how the game plays (one item per set of mods, with "A patch for them is installed: X." when there is one).
   Each says whose version is used and what to do, or that nothing is needed if you like the result.
4. **You can ignore**, with counts: notes about mods that make the same change, mods made to work together, settings code mods (MeitouPathfinding, MeitouBetterBuilding...) change on purpose, missing files that are stand-ins for mods you don't have, and everything else (smaller differences and hints).
5. **Load order** in one line: "Your load order is fine" or "Moving N mods would help". Dr Feelgood only suggests; it never moves anything.
6. **What this scan cannot see**, in two or three lines, and (in the full report) **how to read the rest**.

The command-line tool prints the same summary first. The report folder gets no extra file for it: the JSON report holds it as `summary`.

## The page

The game's settings boxes show one short line each, so Dr Feelgood writes everything as short lines, one per row, never cut off. Fixed explanations (how to use it, what the scan cannot see) are in the grey text under each row's name.

* **Status**: what the scan is doing, or when the last scan was made, and **OUT OF DATE** if your mods changed since.
* **Report folder**: where the full report is.
* **Summary**: the summary above in short, on at most 3 pages of short rows: page 1 the verdict, the counts and the load order; page 2 "Fix these", one short action per problem (at most 5, then "And N more: see the report."); page 3 "Worth a look" titles (at most 5) and the "You can ignore" counts. A page with nothing on it is left out. **Previous** and **Next** go through the pages. The full sentences are in the full report.
* **Counts**: mods scanned, time taken, and the count of every kind of finding, split by importance.
* **Mods that can't load**, **Top conflicts** (the 10 most important, in the same order as the full report) and **One mod at a time** each show one item at a time. "Showing" says which one ("Problem 2 of 5"). **Previous** and **Next** move between items. Each item starts with a headline (importance, kind of problem, mod or record), then says what is wrong and what to do. A very long item is split into parts ("part 1/2"); Next shows the next part. "One mod at a time" shows each mod's first 5 findings in full and says how many more are in the full report.
* **Load order**: the suggestions in short. It shows how many moves are required and how many are likely, and how many conflicts would get another winner. It also says plainly when your order is already fine. **Showing**, **Previous** and **Next** go through the moves one at a time: which mod, where to, why, and how sure. **Open in browser** opens the full advice. If your mods changed since the scan, the group says to scan again.
* **What the scan cannot see**: the limits of the scan.

The value boxes can be clicked and typed in (the game allows it for every text row), but nothing you type is kept. The game also shows a "Reset" link on rows whose text changed since the game started. On these read-only rows it does nothing, except that a Reset on the Dr Feelgood group header also turns "Show cosmetic findings" off.

## The full report

Written to:

* Linux: `~/.local/share/Dr Feelgood/`
* Windows: `%LOCALAPPDATA%\Dr Feelgood\`

The page shows the exact path. The folder holds:

* `Dr Feelgood report.html`: open it in any browser. It has search, filters by kind, importance and mod, and a list of every mod with its findings. Click a mod in **Per mod** for everything about it: how many records its file holds (made by it, edits of existing records, full copies of records made elsewhere, deletions, and by type), what it requires, its load-order rules, and every finding it is in, the hidden kinds too. Each kind opens when clicked. "Expected" entries show every field with each mod's value and the original value. "Same value" and "Expected" are hidden at first: tick them to show them. A grouped entry shows its count, and its list opens when you click it: every entry with each mod's value, the original game's value and, when it differs from the card's, its own importance. Search also looks inside the lists: a card whose entries match is shown, with the matching entries listed at once. The importance boxes show a card when any of its entries has a ticked importance. The report opens with the summary and prints cleanly (the filters are left out of the print). A missing-files entry counts the files by the other mod or folder they point at and shows the first 20. A known stand-ins entry lists only its first 30 files and says how many more there are (its full count and the counts per mod stay; the JSON has every file), which keeps the report small. When a patch for a pair of mods is installed (a mod the load-order rules know as a patch for both, for example "NWDM LW Patch" for LivingWorld and New Weapons Dissemination Mod), that pair's list and field conflict entries say "A patch for this pair is installed: X." They are still listed: the patch may not cover every entry. The page holds no folder paths from your computer (it says `<Kenshi>`, `<Workshop>` and `~` instead).
* `Dr Feelgood report.json`: all the data, for tools, including every record of every group.

## Load order suggestions

Dr Feelgood **only suggests**. It never writes mods.cfg or any mod file and never changes your load order. It works the suggestions out as part of **Scan my mods**, never by itself, and you move the mods yourself. Every suggestion gives its reason and one of these confidences:

| Confidence | Rule |
|---|---|
| **required** | A mod loads after every mod its .mod file lists as a requirement. A mod that changes or deletes records another enabled mod made loads after that mod (otherwise the maker's records undo the changes). Between two code mods, only a declared requirement counts. |
| **likely** | A mod named as a patch, fix or compatibility patch for another enabled mod ("LivingWorld ally patch"), or whose description says it is a patch for it, loads after it. So does a mod whose description says "load this after X" (or before). These are marked "from a description", so a misread sentence shows. |
| **your rule** | Your own rules, in `rules.json` in the report folder. |
| **your choice** | For every real conflict, who wins now and what to move if you prefer the other mod. Never suggested on its own. |

Nothing is ever suggested about the base game files, or about where a code mod sits among the other mods: code mods make their data changes after every mod file, so their place doesn't matter for data. A mod that only carries an old copy of another mod's record (as Animation - Collection Pack does) gives no rule.

The suggested order keeps every required, likely and your rule, and moves as few mods as it can. Each move puts one mod **just below** a named mod; do them **in the order listed**. Dr Feelgood then scans the suggested order again, in memory, to check it: it must break no required rule, and the report lists every finding it changes. If the rules contradict each other, no order is suggested. The page and the report show the rules that go round in a circle instead.

**Applying a move**: in the Meitou launcher, open **Mods** and sort by **Load order**. Select the mod and drag it by its handle to just below the mod named. You can also use Alt+Up / Alt+Down or the move buttons (1 or 10 places at a time); Ctrl+click selects several mods. The launcher saves the list at once. Its own **Arrange** button also places mods after their declared requirements.

**Your rules**: the first scan makes an empty `rules.json` (no rules) and a `rules.example.json` in the report folder. The format is:

```json
{"rules":[{"mod":"Some patch","after":"The mod it patches","reason":"why"}]}
```

`"before"` works too. Mods can be named by file name or Workshop title. A rule naming a mod that isn't enabled is ignored, and the report says so. The file is read at every scan.

**In the report's Load order tab**:
* the moves, filterable by confidence, with their evidence (the quoted description sentence, or every record behind an "edits records another mod made" rule), and **Copy suggested order** (every enabled mod, one name per line);
* what the suggested order changes: problems fixed, conflicts that get another winner, and the check;
* every rule, and whether your order keeps it now;
* **What if**: pick a mod and a new place, or drag it in the list. The page shows which conflicts change their winner and which rules break or are now kept. Breaking a required rule gets a clear warning;
* **Your choice**: who wins each pair of mods' real conflicts now. Tick the ones you want the other way round, and the page works out the closest order that keeps the rules and your choices. If that's impossible, it says why. Nothing is saved, but you can copy the order.

## Reading the results

| Kind | Meaning | Do I need to act? |
|---|---|---|
| Can't load | The mod (or part of it) won't work. | Yes, each comes with what to do. |
| Real conflict | Mods set the same thing differently; the later one wins. One card per set of mods, with every record and field listed. | Only if you prefer the other mod's value: load that mod later, or use a patch. |
| List conflict | One mod adds or changes a list entry that another removes or changes. One card per set of mods, record type and list ("LivingWorld vs New Weapons Dissemination Mod: 68 entries in the character "weapons" lists, New Weapons Dissemination Mod wins"), with every entry listed. | As above. |
| Deleted and edited | One mod deletes something that another changes. | Usually yes: one of the two mods won't work as its author meant. |
| Replaced whole | A later mod copies a whole record and wipes earlier mods' changes to it. | Load the earlier mod after it, or use a patch. |
| Notice | Something worth knowing, for example a mod whose description says it needs another mod. | Read it; it may be a false alarm. |
| Changes by code mods | A code mod (MeitouPathfinding, MeitouBetterBuilding...) changes a field when the game starts, over other mods' values. That is what the code mod is for, so these are never counted as real conflicts. One entry per code mod and field (whatever the other mods), the lone ones left over one entry per code mod, with the records listed. | No, unless you need the other mod's values for that field. |
| Same value | Mods agree. One entry per set of mods, with the records listed. | No. |
| Expected | A patch doing its job, a mod's own record winning over an old copy, or a code mod changing a record another mod only carries as an old copy. One entry per set of mods and kind, with the records listed. | No. |

Load order can't change code mods' changes: they are made after every mod file is loaded.

The default order puts first what matters most: mods that can't load and the game's log, then mods putting values back to the original game's, deletions, gameplay conflicts, notices, balance and cosmetic conflicts, known stand-ins, code mods' changes, same values and expected ones.

A missing-files entry whose files mostly (90% or more) belong to mods you don't have is marked **known stand-ins, no action needed** and rated cosmetic: Animation - Collection Pack, for example, carries stand-ins for hundreds of mods so it works with them when they are installed. A file counts when it is in a mod that isn't installed, or when the record naming it was made by a mod that isn't enabled. (A report from version 2.1 or older doesn't know who made those records, so only the first rule applies to it until you scan again.)

A "probably needs" notice read from a description is dropped when what it names is only a generic phrase such as "compatibility patch", unless the game's log confirms it. Notices that name a real title or a Workshop item number are kept, and so is everything the game's log says.

Importance: **Critical** (can't load), **Gameplay**, **Balance** (numbers) and **Cosmetic** (names, descriptions, icons, models, colours, sort order). Cosmetic conflicts are hidden on the page unless you tick **Show cosmetic findings**.

Most modded games have many conflicts and run fine. A conflict only means one mod's change is not used.

## What it cannot see

* What code mods change in their code. In the game it sees switches and numbers that a code mod changed in the game data when the game started. It doesn't see lists that code changes, or anything code changes while you play.
* Textures, sounds and models that replace each other by file name, and scripts.
* Whether two mods are *meant* to work together. It guesses from requirements and patch names.
* Load order hints that are only on a mod's Workshop page. It reads the description in the .mod file and `workshop_description.txt`, which 60 of 155 mods in a real list had.

## Multiplayer

Dr Feelgood can't be marked client-only. A server that checks that everyone has the same mods expects every player to have it if one does. **Turn it off before joining or hosting a multiplayer game**, or have everyone install it. Scanning doesn't change what is checked.

## Files

`DrFeelgood.dll`, `meitou.json`, `Dr Feelgood.mod` (an empty placeholder so the game lists the mod) and this README. The `.mod` file's header version (byte 4, now 5) is raised before each Workshop upload. The report folder also gets `rules.json` and `rules.example.json` (your rules; see above).

## Build

Needs the .NET 11 SDK. The repository contains no MeitouClient files.

* **The mod**: `dotnet build -c Release` gives `bin/Release/Dr Feelgood/`, ready to copy (see "Install"). It compiles against `Meitou.References` 0.33.0 from nuget.org, the public reference package of MeitouClient's API, so nothing else is needed. To build against an installed MeitouClient release instead, add `-p:MeitouGameDir=<folder of that release>`, the folder holding `Meitou.Core.dll` and the other game DLLs.
* **The tests and the command-line scan** run MeitouClient's own data readers, so they need an installed MeitouClient release. By default they look in `~/.local/share/Meitou/versions/0.33.0` (where the MeitouClient launcher installs releases on Linux). Point them elsewhere with `-p:MeitouGameDir=<folder>`:
  * `dotnet build tests/CoreTests -c Debug`, then `dotnet tests/CoreTests/bin/Debug/net11.0/CoreTests.dll` (prints each check; the exit code is the number of failures). The tests build a small made-up Kenshi install in a temporary folder; they use no real mod files.
  * `dotnet build tools/Scan -c Release`, then `dotnet tools/Scan/bin/Release/net11.0/drfeelgood-scan.dll --out <folder>` scans the mods of the Kenshi install it finds (or `--game <Kenshi folder>`), without the game's code mods.
* `src/Mod/Page.cs` is generated: edit `tools/PageGen/genpage.py` and run `python3 tools/PageGen/genpage.py`.

## Licence

The code is MIT-licensed (see [`LICENSE`](LICENSE)), copyright 2026 kayser195. Dr Feelgood only reads other mods' files on your computer when you scan; it includes none of their content. MeitouClient is not part of this repository: the build references its public API package, and the tests use an installed release.
