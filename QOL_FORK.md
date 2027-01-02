# YARG QoL fork

Personal fork of [YARC-Official/YARG](https://github.com/YARC-Official/YARG) carrying small quality-of-life changes.

- Fork: https://github.com/szhang1314/YARG
- Remotes: `origin` = this fork, `upstream` = YARC-Official/YARG
- Base: tag **`v0.15.0`**, the latest stable release, which matches the installed game (its log reports `YARG v0.15`).
  Upstream's README suggests cloning `dev` for development. `dev` has newer features, but it can also have
  unreleased engine/scoring changes and breakage. This fork tracks releases so it plays like the installed game.
  Rebase onto a newer release tag when one ships (see below).
- **`master` is the trunk** (since 2026-12-23): everything is in it, the installed game is built from it, and new
  `qol/<name>` branches start from it and go back through a pull request in this fork (never upstream). `qol/all` was the
  trunk before that; sections below that say "based on qol/all" mean the same line of work.
- Before 2026-12-23 each change lived on its own `qol/<name>` branch cut from the release tag.

## Prerequisites

| Tool | Version | Notes |
|---|---|---|
| Unity editor | **6000.3.5f2** (changeset `3fa8bc678cb0`) | from `ProjectSettings/ProjectVersion.txt` at `v0.15.0` |
| Unity Hub | 4.x | needed to sign in and activate a free Personal licence |
| git-lfs | 3.x | textures, fonts and models are stored in LFS |
| .NET SDK | 8.x | only needed to build/test `YARG.Core` on its own |

Build support: the project uses the **Mono** scripting backend for Windows (no IL2CPP), so the
"Windows Build Support (Mono)" that ships with every Windows editor install is enough. No extra modules are needed.

## Clone (fresh machine)

```
git lfs install
git clone --recursive https://github.com/szhang1314/YARG.git
cd YARG
git remote add upstream https://github.com/YARC-Official/YARG.git
git fetch upstream --tags
git checkout master
git submodule update --init --recursive
git lfs pull
```

## Open and build

1. Unity Hub: **Installs > Install Editor > Archive** (or open `unityhub://6000.3.5f2/3fa8bc678cb0` in a browser)
   and install **6000.3.5f2**.
2. Unity Hub: **Projects > Add > Add project from disk**, then pick this folder.
3. Open it. When asked about Safe Mode, click **Ignore** (upstream's instruction: Safe Mode stops the
   dependency-restoring editor scripts from running). The first import takes a while.
4. Play in the editor: open the main scene (`Assets/Scenes/PersistentScene.unity`) and press Play.
   The editor uses the `dev` data folder (see below).
5. Build a Windows player: **File > Build Profiles**, select **Windows** (target *Windows*, architecture
   *x86_64*), then use **File > Make Test Build** (YARG's own menu item, in `Assets/Editor/MakeTestBuild.cs`).
   It asks for an output folder. Use `Builds/` at the repo root (it is gitignored) or any folder outside the repo.
   The build output is `YARG.exe` plus `YARG_Data/`, etc., in that folder.

**Use "Make Test Build", not plain "Build".** See the next section for why.

## Running next to the installed release (settings isolation)

`Assets/Script/Helpers/PathHelper.cs` picks the data folder under
`%USERPROFILE%\AppData\LocalLow\YARC\YARG\` at compile time:

| How it was built | Data folder |
|---|---|
| Unity editor Play mode | `...\YARG\dev` |
| **File > Make Test Build** (`YARG_TEST_BUILD`) | `...\YARG\dev` |
| File > Make Nightly Build (`YARG_NIGHTLY_BUILD`) | `...\YARG\nightly` |
| Plain File > Build (no define) | `...\YARG\release` (**shared with the installed game. Avoid this.**) |

The installed game uses `...\YARG\release`. A Test Build therefore gets its own settings, profiles, scores and song
cache. It also shows a "Development Build" watermark and logs more. On first launch, add your song folders in its
settings. To reuse profiles, copy `release\profiles` into `dev\profiles` by hand while both games are closed.

Any build can also be pointed at a specific folder:
`YARG.exe -persistent-data-path "D:\yarg-qol-data"`.

Do not run two copies of the game at once if they share a data folder.

## Pulling upstream updates

```
git fetch upstream --tags
# when a new release tag ships, e.g. v0.16.0:
git switch qol/vocal-pitch-band
git rebase --onto v0.16.0 v0.15.0      # move this branch's commits onto the new release
git submodule update --init --recursive
git lfs pull
git push --force-with-lease origin qol/vocal-pitch-band   # only if you accept rewriting the fork branch
```

If you'd rather not rewrite history, cut a new branch instead: `git switch -c qol/vocal-pitch-band-0.16 v0.16.0`,
then `git cherry-pick` the QoL commits onto it. Check `ProjectSettings/ProjectVersion.txt` after each update; a new
release may require a different Unity editor version.

Unity scenes and prefabs merge badly. Upstream's README describes setting up `UnityYAMLMerge` as the git mergetool.
These QoL changes avoid touching `.unity`/`.prefab` files where possible.

## Changelog

### qol/controls-default-background (based on master, 2027-01-02)

Two things the player asked for after the first start of the build with the play fixes.

- **The main menu says Controls.** The entry that opens the Controls screen was called *Players*, from the time when
  it had two tabs. The screen's header reads *Controls* alone, and the hints that said "Players → Controls" say
  "Controls" (`Menu.Main.Options.Profiles` and six hints in `en-US.json`, `ControlsScreen.cs`).
- **YARG's own default background is behind the highway, not black.** "No background during a song" meant the ones that
  distract: a song's own picture, video or venue, and the files of the venue folder. Those two stay off by default
  (*Disable Per-Song Backgrounds*, *Disable Global Backgrounds*); *Disable Default Background* is off again, so every song
  gets the default venue (`SettingsManager.Settings.cs`). The player's settings.json was set the same way (copy:
  `settings.json.before-default-background`). Settings > General > Venues/Backgrounds changes any of the three.

### qol/add-songs-real-parts (based on qol/add-songs-parts, 2027-01-02)

**Add Songs says which parts a chart has, who says so, and counts them after the download.** An audit of the sources
(9,784 Encore charts, 157 RhythmVerse files) showed where the listings go wrong. A part is a part from **10 notes** on its
fullest difficulty, the number the chart generator uses too.

- **The heading above the difficulty rings** says where the parts come from: *counted from the notes* (Encore), *as listed
  by RhythmVerse, checked after the download*, *in your library* (what the game's own scan found) or *counted in the
  downloaded file*. Each result row has the main parts in short: `v/g/d/b/k`.
- **Encore:** a part needs 10 notes, not one. 28 of 9,784 charts lose a main part that is a few stray notes.
- **RhythmVerse:** parts come from the record of the file only; the record of the song is shared by all its files. The
  site marks nearly every Clone Hero file as "lyrics only", so their vocals count only when a level is given and guitar,
  bass and drums are listed too. They show as `v?` and *vocals: probably*.
- **Packs:** no icons. The sheet's own words where it has some ("Alt Quest [Guitar & Drums]": 26 packs), else that it doesn't say.
- **After the download** the notes in the file are counted (a folder, a .sng, a Rock Band package with one song) and the
  panel shows those parts. When parts are missing, a yellow toast says so instead of the green one, and a line under the
  buttons stays: *Has guitar. Not in it, though listed: bass and keys.* Where vocals or drums are missing and the
  generator can work on the chart: *No vocals or drums. Supplement can add them.* A supplement run counts again.
- **Download + Supplement is there for every chart the game can download.** On RhythmVerse, Open in Browser held its
  place; that button now shows only for charts the game can't download, and after a failed download. Rock Band packages
  that Onyx didn't turn into a folder lose the Supplement button once downloaded: the generator can't read them.
- A listing that has the same artist, title and charter as a song of the library shows the library's parts. A song that
  was supplemented has a new title (`(v/d) (HH:MM MM/DD)`) and isn't recognised after a restart, as before.

Checked outside Unity with `tools/parts-tests` (`dotnet run --project tools/parts-tests`; the head of `Program.cs` says how
to give it real charts): the rules and texts, and `ChartPartsCheck` against another program's counts of 3,416 real charts:
the same parts in all of them, the same number of notes in all but 3 (1, 2 and 19 notes apart). About 30 ms per chart. **Not yet seen in
the running game.**

Files: `Assets/Script/Downloads/ChartPartsCheck.cs` and `Assets/Script/Menu/Downloads/ChartPartsText.cs` (new),
`ChartModels.cs`, `EncoreProtocol.cs`, `RhythmVerseProtocol.cs`, `PackSheetParser.cs`, `ChartLibraryIndex.cs`,
`ChartDownloadQueue.cs`, `ChartDownloadMenu.cs`, `ChartQueueSession.cs`, `ChartPacksPanel.cs`,
`DownloadDifficultyRings.cs`, `en-US.json`, `tools/parts-tests`.

### qol/recommended-sort (based on qol/add-songs-parts, 2027-01-02)

**Recommended is a sort of the music library, and the people are gone.** There are no profiles of persons any more, no
"who is playing", nothing to choose before a song is recommended: the list goes by the last songs played on this
computer, whoever played them.

- **Where:** *Sort By > Recommended* in More Options, *Sort* in Filters, or clicks on the sort banner (after Playable).
  Best first, each song with its reason ("Similar to Toxic — shared: pop, electronic").
- **What counts as played:** the score history, `scores.db`, which the History menu also shows: every song played to
  the end, with its date. It was there before this sort, so the list works on the first day. The songs **picked** in the
  time of the profiles (any profile; read from `profiles.db`) count as well when the pick is older than the first score
  record. After that the score records decide: a pick without one was started and left. Not in
  the score history, as the game saves no score for them: songs that were quit, practice, songs slowed down, songs only
  bots played, and songs with modifiers that make a score invalid.
- **How many songs it goes by:** *Settings > Songs > Music Library > Recommended: Last Songs Used*, 5 to begin with, 1 to 20.
  The newest weighs 1, each older one a little less, down to just over a half (with 5: 1, 0.9, 0.8, 0.7, 0.6).
  The weights used to be 1, .75, .56, .42, .32; with those the first 30 came from the newest two songs alone.
- **The ranking** (`RecommendedRanking.cs`): similarity from `similarity.json` times that weight, added up; a song never
  played ×1.15, played over 30 days ago ×1.05, over 7 days ×0.95, else ×0.85; ×1.10 for a never played song that shares
  a genre. The last 15 plays are left out. After what the data calls similar come songs of the same artist or genre, so
  the list is long enough to go on.
- **30 songs, and 30 more:** a red **SHOW MORE** button stands beside "SHOWING RECOMMENDED". With a controller press
  **Select** (Backspace on a keyboard, shown in the help bar), or go to the last row, **SHOW 30 MORE**, and press Green.
  The Red fret stays Back. When the ranking has run out, button and row are gone. It starts at 30 again when the sort
  is chosen or left, when a song was played, and when the game starts.
- **At most 2 songs per artist in every 30.** Songs held back lead the next 30, so none is lost; a page that cannot be
  filled otherwise takes them anyway. Showing more never changes what was already shown.
- **Filters** apply first: it recommends among the songs that pass. A **search** lists every match, as in the other
  sorts; the recommendations are back when it is cleared.
- **With nothing to show it says why:** nothing played yet, the last songs are not in the library, no song passes the
  filters, or the data is still loading. Without `similarity.json` a heading says that only artist and genre are used.
- **Practice Improvement stays, for everybody together:** choose a song, then the sections. Every real player's practice
  loop is logged, without a name, and attempts logged for a profile before count as well.
- **`profiles.db` stays on the disk** and nothing in it is deleted. Its table `PracticeAttempts` is still used, and `Picks` is read.
- **Gone:** the Profiles page and its accuracy graph, creating a profile and its questions, Quickplay's Profile overlay
  (All Songs / Recommended / Played / Not Played), *Who's Playing* in Difficulty Select, picks, and the settings
  `LibraryProfileId` and `LibraryProfileView`. **Players** in the main menu now opens the Controls screen directly.
- **Going back to an older build:** choose another sort first. Older builds do not know this one (number 1000 in
  `settings.json`) and their library can fail to open with it.
- **Tests:** `dotnet run --project tools/recommended-tests` checks the rules outside Unity; `Program.cs` says how to
  print the list for a real score history.

Files: new `Menu/MusicLibrary/MusicLibraryMenu.Recommended.cs`, `Song/Recommendations/RecommendedRanking.cs`,
`Song/Recommendations/OldPicks.cs`, `Song/Recommendations/SimilarityStore.cs` (was in `SimilarityData.cs`), `Practice/` (`PracticeLog.cs`,
`PracticeRules.cs`, `PracticeAttemptRecord.cs`), `Menu/ProfileList/ControlsScreen.cs` (was `PlayersTabs.cs`),
`tools/recommended-tests/`; moved `Menu/PracticeImprovement/` (was in `Menu/Profiles/`) and
`Gameplay/PracticeManager.Attempts.cs`; changed `SongRecommender.cs`, `LibrarySongKeys.cs`, `SongContainer.cs`,
`Scores/ScoreContainer.cs`, `Scores/ScoreDatabase.cs`, `MusicLibraryMenu*.cs`, `PopupMenu.cs`, `Menu/Filters/`,
`DifficultySelectMenu.cs`, `MainMenu.cs`, `MenuManager.cs`, settings, `en-US.json`. No prefab or scene was changed;
none pointed at a script that was moved or removed.

### qol/play-fixes (based on qol/add-songs-parts, 2027-01-01)

Fixes for playing. Each one first looks at what the game can already do.

**A) The replay check after every song is off.** Test builds (what this fork plays) simulated every finished song a second
time and compared the result with the real run. On any difference they showed "Inconsistent Replay Results! ... Please
report this issue to the YARG developers". In the logs of 2026-12-25 to 2027-01-01 that happened after 4 of 56 songs: once
a guitar whose Star Power time differed by 3 ms, three times vocals, which the simulation judges a little differently.
All four times the game was closed within two minutes. The dialog opened before the score screen had put up its own
buttons, so closing it took away the score screen's buttons instead of the dialog's: no Continue any more, and every
press raised an error (18 of them in the first log).

- The check and its two dialogs are compiled out: `#if YARG_REPLAY_CHECK` in `ScoreScreenMenu.cs`, which nothing defines.
  Replays are saved and watched as before, and the band score with bots still comes from the simulation (`GameManager`).
- Also out: "Please report on Discord" in the quick-binding error, and the request to report bugs on YARG's Discord or
  GitHub in the main menu's welcome text.
- Left as they are: History's **Analyze** (Yellow; it only writes its result to the log), the "Replays Are In Beta"
  notice, the Discord / Twitter / GitHub buttons of the main menu, Discord Rich Presence (General > Other), and the
  downloads of source icons, the genre list and the list of contributors from YARG's GitHub (nothing is sent there). Unity's own crash and usage
  reporting is off in the project settings.

Files: `Menu/ScoreScreen/ScoreScreenMenu.cs`, `Menu/Persistent/DialogManager.cs`, `en-US.json`.

**B) Nothing is drawn behind the highway** (changed on 2027-01-02, see qol/controls-default-background above: the default
background is shown again, only a song's own and the venue folder's stay off)**.** What could be there, all loaded in one place for Quickplay, practice and
replays (`VenueLoader.GetVenue`): the song's own background (a `bg.yarground` venue; a video named in song.ini or called
`bg`, `background` or `video` `.mp4/.mov/.webm`; an image `bg` or `background` `.png/.jpg`), a file from the venue folder,
and YARG's default venue, which every other song got. Stock has a switch for each of the three; they are now ON by
default, and in the player's settings.json (copy: `settings.json.before-play-fixes`).

- With all three on, the screen behind the highway is plain black: the scene's own camera clears to black, and the
  background image, the dimmer and the venue picture stay switched off.
- To get one back: **Settings > General > Venues/Backgrounds**, switch off *Disable Per-Song Backgrounds* (the song's
  own), *Disable Global Backgrounds* (the venue folder) or *Disable Default Background* (the default venue). All three
  are in plain sight now; stock hides two of them under the advanced settings.
- Not a background, and unchanged: a chart's own highway picture (Graphics > Skins > *Use Chart Skins*), which lies on
  the highway, not behind it. Of 1,548 songs looked at (folders and .sng files), 52 had an image, 9 a video and 1 its own
  highway picture (Floral and Fading).

Files: `Settings/SettingsManager.Settings.cs` (defaults), `SettingsManager.cs` (the two switches shown).

**C) "Configure" is gone from a control's side panel.** That was stock 0.15's drum lane layout menu, behind the rows
*4-Lane Drums Highway*, *Pro Drums Highway* and *5-Lane Drums Highway* in Players > Controls. The three rows are taken out
of the list of rows a game mode shows (`GameModeExtensions.PossibleProfileSettings`), so no dead button is left; the menu
and the prefabs are untouched. One saved layout was not the default: *temu drums*, 4-lane, in the order red, blue, yellow,
green. It is back to red, yellow, blue, green in profiles.json (copy: `profiles.json.before-play-fixes`), because without
the menu it could not have been changed any more.

File: `Helpers/Extensions/GameModeExtensions.cs`.

**D) The calibrator sets one number at a time, for any control, and says which.**

What the three calibrations do (read from `SongRunner`, `BasePlayer` and `TrackElement`):

- The game has one clock, and notes are judged on it. Each number says how late something is against that clock.
- **Audio Calibration** is the sound, one number for everybody. The music is sent out that many ms early, because
  speakers play it late (Bluetooth, a TV and a soundbar most of all). Change it when the speakers or headphones change.
- **Video Calibration** is the picture, one number for everybody. The notes are drawn that many ms early, because a
  screen shows them late (a TV most of all). It never changes what counts as a hit, only what you see. Change it when
  the notes cross the line before or after the beat you hear although your hits count. There is no test for it.
- **Input Calibration** is one control (a guitar, a kit, a keyboard, a microphone: Players > Controls, side panel). Its
  presses count as that many ms earlier, on top of the sound. For an instrument that comes in later than the others: a
  wireless kit, a MIDI adapter, a Bluetooth controller.
- Tapping along to ticks measures the sound and the instrument together, and nothing can tell the two apart. So the
  calibrator asks which number the result goes into.

The calibrator (Settings > General > Calibration > Open Calibrator):

- Its first screen is a list of every number: **The sound, for everybody** (Audio Calibration), then every connected
  control with its own number (Input Calibration, with a sign: +35), then the picture and the own numbers of controls
  that are not connected. Up / Down choose a row, Green starts its test, and the chosen row is the only number that
  changes.
- **A control's row:** only that control may tap, on any fret, key or pad (a MIDI kit needs no menu buttons). Its own
  number becomes *measured - sound*. Nobody else moves.
- **The sound:** anything may tap, also a keyboard nobody plays on; whoever taps first is the one that counts. The sound
  becomes *measured - that control's own number*. Every own number stays, so everybody moves by the same amount, which
  is what new speakers do to everybody. A kit that was calibrated once is right again without a second test.
- **A microphone** is listed with its number but has no test: there is nothing to tap. Its number can be typed in its
  side panel. (Possible later: a clap test. The game already hears a clap, for percussion notes, in steps of 40 ms; but
  the microphone also hears the ticks from the speakers, so it needs trying with a real one.)
- While it listens, any button is a tap, so there is no Back: without a tap it returns to the list after 20 seconds.
  The result screen names the number that changed, with its old value, and how many taps were counted.
- **Auto Calibrate Audio** (pause menu) listens to every player on a highway. With more than one person in the song,
  each one's change goes into their own number and the sound stays, so nobody moves anybody else. Alone, a control that
  has its own number gets the change there; alone and at 0, the sound moves, and the controls that have their own number
  are moved the other way and stay where they were (other controls at 0 follow the sound).
- The tap count is now read better: several presses of one tap (a fret and the strum, a button bound for the menu and
  for the game) count once; taps ahead of the tick give a negative number instead of a positive one; delays over 375 ms
  are no longer folded back (stock read 450 ms as 300).

Checked without a person: `tools/calibration-tests` (`dotnet run`, plain .NET 8, it compiles `CalibrationRules.cs`
itself): 277 checks of the rule, of auto calibration alone and in a band of four, and of the tap count, which gives stock's number
in all 48 series where stock was right. Nobody has played the calibrator on a real instrument yet. To try:

1. Settings > General > Calibration > Open Calibrator. The list shows *The sound, for everybody: 198 ms* and a row for
   every control that is switched on, each with *own: 0 ms*.
2. Choose *temu drums*, press Green on any other controller (or Enter), hit a pad once, then hit along with the ticks
   for 15 seconds. Expected: "Listening to temu drums" under the count, then "temu drums: its own number is now ... ms
   (was 0). The sound stays at 198 ms." with 12 or more taps counted. A number between -40 and +80 is plausible.
3. The same on a guitar's row, tapping a fret or the strum bar.
4. Back in the list: both own numbers are shown, and the sound is still 198.
5. Play a song on the kit and on the guitar. Hits on the beat should read PERFECT more often than before, and not
   drift to EARLY or LATE.
6. Only if the speakers or the TV changed: choose *The sound*, tap on the main guitar. Expected: the sound changes,
   the own numbers stay.
7. To undo by hand: Audio Calibration is in Settings, each own number is *Input Calibration* in the control's side
   panel (0 = none).

Files: `Helpers/CalibrationRules.cs` (new: the arithmetic, plain C#), `Helpers/PlayerCalibration.cs`,
`Helpers/AutoCalibrator.cs`, `Menu/Calibrator/Calibrator.cs` (the scene is stock: the screen is its one text and the help
bar), `en-US.json`, `tools/calibration-tests/*` (new).

### qol/drum-calibration (based on master, 2026-12-31)

**Drums can be calibrated, separately from guitar.** The calibrator only listened to menu buttons, and a MIDI kit has none
bound, so it never heard the pads. It now listens to the pads of every connected drum profile as well.

*The rule below, drums only, was made general a day later: every control can have its own number, and the calibrator
asks which number to set. See qol/play-fixes, D. What stays from this branch: pads are heard, and presses are timed by
their input time stamp.*

- Calibrating on a **drum kit** sets *Input Calibration* of that drum profile, on top of the shared audio calibration.
- Calibrating on **anything else** sets the shared *Audio Calibration*, as before. Drum profiles that were calibrated are
  moved the other way, so their timing stays as it was; one that never was (0) follows the shared value.
- Changing *Audio Calibration* by hand moves everybody, drums included: that is the one to use for new speakers.
- *Auto Calibrate Audio* in the pause menu follows the same rule, and no longer takes a player's own offset for an error.
- Presses are timed by their input time stamp, as during a song, not by the frame that noticed them.

**Recommendations know generated charts again.** The song key strips today's title tag, `(v/g/d) (HH:MM MM/DD)`; before, such
a song never matched its entry in `similarity.json`.

Files: `Assets/Script/Helpers/PlayerCalibration.cs` (new), `AutoCalibrator.cs`, `Menu/Calibrator/Calibrator.cs`,
`BasePlayer.cs`, `Song/Recommendations/SongKey.cs`.

### qol/note-names (based on master, 2026-12-31)

**Vocals: the note names along the left edge of the lane are the guide again.** The half wheel that turned with the voice
(PR 2, 2026-12-30) was tried in play and taken out. The note being sung stands beside the pitch arrow, as before the wheel.

### Combo scoring (on qol/all, 2026-12-23)

**One multiplier, built by the combo, for every instrument, and a results screen that shows how well notes were
timed.** It runs next to YARG's own scoring, which keeps going underneath untouched (no change in YARG.Core), so
replays and profiles stay valid. Setting: **Settings > General > Gameplay > Combo Scoring** (default ON, from the next song on);
off is stock YARG scoring and looks. Approved from a proof of concept made of real saved games.

- **Notes:** PERFECT within ±35 ms = 100 points, EARLY / LATE = 75, MISS = 0. Notes the engine plays along by itself
  (the rest of a roll, trill or slide after its first note, drum-fill hits) are PERFECT. In a keys chord every key is
  judged by when it went down. Held notes: 50 points per beat, at the multiplier of the moment, so a score never drops.
  The 35 ms follow the song speed like the hit window does.
- **Multiplier:** 1.0x + 0.1 per hit in a row, up to 4.0x at 30. A miss or an extra press starts again at 1.0x. The
  combo is the engine's (a keys chord is one step, a drum chord one per pad). Bass has no 6x any more.
- **Star Power** is a separate ×2 with its own points on the results.
- **Vocals:** a phrase sung in full adds 10 to the combo, anything less resets it. 500 / 750 / 1,000 / 1,250 / 1,500
  points per phrase (Beginner to Expert) × the share that was sung × the multiplier. Percussion hits are 100 ×
  multiplier on top.
- **Percentage** = average worth of a note, rounded down (vocals keep YARG's). **Stars** = share of the best possible
  score (all PERFECT, no break, no Star Power): 5 / 12 / 22 / 50 / 75 %, gold 95 %. Star Power counts towards them.
  Solo and ending bonuses are YARG's amounts.
- **Band score:** all players plus the band bonus for overlapping Star Power, by YARG's rule. Band stars: YARG's
  formula on the new cut-offs.
- **On the highway:** a panel under the strike line (combo, multiplier, percentage, a bar that fills up to 4.0x, blue
  with a ×2 tag during Star Power, gold when full) replaces the round badge; the combo number is gold while nothing was
  missed. The word above it: PERFECT / EARLY / LATE / MISS at once, TOO EARLY / TOO LATE for a press just outside a
  note's window, OVERSTRUM / OVERHIT for any other extra press ("Show Hit Timing" still turns the word off).
  Singers get the same panel under the lyrics.
- **Results:** percentage with one decimal, counts of PERFECT / EARLY / LATE / MISS (AWESOME / STRONG / GOOD OR OKAY /
  MESSY OR AWFUL for vocals), best combo, average multiplier, extra presses, Star Power points. *Show Advanced* adds a
  timing graph (±70 ms), the average timing and what the score is made of.
- **Saved scores:** `scores.db` gets a `ScoringSystem` column in `GameRecords` and `PlayerScores` (0 = YARG, filled in
  for all older rows; 1 = combo scoring). High scores and library stars only show those of the active scoring; nothing
  is deleted, and play counts and history cover both. Replay files and the totals in
  `profiles.db` keep YARG's own scores.

Checked: the scorer against 147 saved games (674 performances), also scored a second time by an independent script; a
perfect bot reaches the best possible score on 232 songs, all instruments (a few songs differ slightly: two held notes on
the same key, or notes too dense for the bot; percussion hits of singers come on top). Keys chords and slides were
checked with scripted key presses on 118 songs, because no saved game uses the keys engines.

Known limits: jumping around in a replay leaves the band bonus approximate, as in stock YARG (each player is simulated
on their own). Star Power's end can differ by a few points with the frame rate, also as in stock.

Files: `Assets/Script/Gameplay/Scoring/ComboScorer.cs` (the rules, plain C#) and `ScoringStyle.cs` (new),
`Assets/Script/Gameplay/HUD/ComboPanel.cs`, `Assets/Script/Menu/ScoreScreen/ScoreCards/ComboStatsView.cs`,
`Assets/Script/Scores/ScoringSystem.cs` (new), `Assets/Resources/ScoringStyle.asset`,
`Assets/Art/Textures/Gameplay/Scoring/*`; `BasePlayer.cs`, `TrackPlayer.cs`, `VocalsPlayer.cs`, `GameManager.cs` +
`GameManager.Loading.cs` + `GameManager.Profiles.cs`, `TrackView.cs`, `VocalsPlayerHUD.cs`, `HitTimingDisplay.cs`, `HighwayCameraRendering.cs`,
`ScoreCard.cs`, `VocalsScoreCard.cs`, `ScoreScreenMenu.cs`, `ScoreScreenContainer.cs`, `ScoreDatabase.cs`,
`ScoreContainer.cs`, `GameRecord.cs`, `PlayerScoreRecord.cs`, `SettingsManager*.cs`, `en-US.json`.

Also fixed: the pitch readout next to the singer's needle was drawn on its side (`VocalsPlayer.PitchReadout.cs`); it is
upright now, left of the needle. It shows only the note being sung ("F#4", green on the target), no distance.

### qol/supplement-charts (based on qol/all)

**Download + Supplement: a downloaded chart gets the parts it's missing (vocals, drums, bass, keys) from the
rhythm_game_generator, run as a separate background program.** The generator lives outside the game (Python + GPU
models, branch `supplement` of the generator repo); YARG only runs its `scripts/supplement_chart.py`, the same
"run the player's program" pattern as Onyx. Hand-charted parts are never touched: new tracks are appended to
notes.mid (every existing track byte-identical), on the chart's own tempo map; the original is kept as `.orig`;
song.ini (inside the .sng) gets `supplemented = vocals,drums,...` and the name an `(HH:MM MM/DD)` tag. A `notes.chart`
cannot hold sung notes, so once vocals were made it becomes a `notes.mid` that plays the same (the generator converts it).

- **Download + Supplement button** in Download Songs' details panel, in the Open in Browser slot (that button
  shows only for charts the game can't download, and after a failed download, since qol/add-songs-real-parts). Once the
  chart is downloaded this session it reads *Supplement* and runs on the installed
  file without downloading again. It opens a popup with two optional fields: a **YouTube URL** (better audio for
  the generator; it is lined up with the chart audio by cross-correlation first and only used when it matches) and
  **lyrics** (plain text or LRC, multi-line; empty = the chart's own timed lyrics, else the generator's online lookup). Popup keys: Green = Start,
  Red = Cancel, Yellow = type the URL, Blue = type the lyrics; menu keys are off while typing (Esc ends typing).
- **First use** asks for the generator folder (the one with `scripts/supplement_chart.py`), saved as the hidden
  setting `SupplementGeneratorPath`. Python is the generator's `.venv` unless `SupplementPythonPath` is set in
  settings.json.
- **Settings > Song Manager > Download Songs > Auto-Supplement Downloads** (default **OFF**): supplement every
  download that installs playable (.sng or a chart folder; CON packages and archives left to extract are skipped).
  Off by default because it needs the external generator installed, and each song is minutes of GPU work.
- **One run at a time, for the whole game:** `ChartSupplementQueue` runs one script at a time, on a worker thread at
  below-normal priority. The generator also holds a machine-wide lock, runs every part in its own process so its memory
  is freed at once, and waits (shown in the queue row) until enough memory is free. Only an hour without any output
  counts as a hang.
- **The download queue belongs to the game, not to the menu.** Downloads and supplement runs wait in one list in the
  details column of Download Songs, which shows every job and scrolls. **Run While You Play** (in the list's header and in
  Settings > Song Manager > Download Songs; default **ON**) decides what happens when the menu is left:
  - ON: everything goes on, also during a song, with the same toasts and the supplement that follows a download.
  - OFF: the queue pauses, and a toast says how many are left. What is running is stopped and waits in its old place;
    opening Download Songs again lets everything go on in the same order.
  - One rule for both, `ChartQueueSession.ApplyBackgroundSetting`: the queue works while the menu is open or the switch
    is on. There is no "leaving cancels your downloads" dialog any more.
- **Every row can be taken off the list**, whatever its state, with its X or with Green on it. The queue is the third
  area of the menu: Blue goes Results > Filters > Queue. A waiting job is dropped, a running one stopped first (a chart
  is only written at the very end of a run, so a stopped one leaves it as it was), a finished or failed one only leaves
  the list: files stay, and the chart keeps its library mark and its Supplement button. A download takes the supplement
  that was to follow it along. Each chart has one row: Retry and Download Again replace the finished one.
- **Nothing outlives the game:** `ChartProcesses` keeps track of the outside programs (the generator, Onyx, bsdtar) and
  stops them and their children when the game closes. On Windows they are also in a job object that ends them when the
  game crashes or is ended in the Task Manager; if that can't be set up, it is logged and they would go on after a crash.
- **The queue is remembered:** `ChartQueueStore` keeps waiting and running jobs (with a pasted URL and lyrics, and the
  supplement that was to follow a download) in `chart_downloads/queue.json` in the data folder, written after every change
  to a temp file that then replaces the old one. At the next start they are back in the same order, but paused, whatever
  the switch says, until Download Songs is opened once; a toast says how many. What was running starts over. A file that
  can't be read is logged and counts as empty. Finished and failed rows aren't kept.
- **Interrupted files:** a stopped download is deleted and downloaded again from the start. When the game ended too
  abruptly to clean up, the next start deletes exactly what that job can have left: `<name>.part`,
  `<name>.part.extracting` (and its `.raw`), `<package>.converting` and Onyx's project in the temp folder.
- A chart or package that is gone when its turn comes ends as a failed row with the path; the next job goes on.
- **Progress:** the row shows the state and a second line (the generator's current step, its report, the reason a
  download failed, else charter and source); the details panel shows the selected chart's run. Each finished run toasts
  its summary: parts added, parts skipped with the generator's reason (bass below its 0.30 confidence gate, no drum
  stem...), parts already charted, and whether the YouTube audio was used.
- **Library refresh:** once the menu is closed and the game is idle in the main menu or the music library (never during a
  song, a dialog or the loading screen), one normal scan picks up what changed. New songs wait for the downloads still
  running, changed charts for all supplement runs.

Checked in the running game (a test build on a scratch data folder, driven by a script, with stand-ins for the
generator and Onyx): taking waiting, running, finished and failed rows off with the mouse and with a controller; leaving
with the switch on and off, also into a song and back; the switch over a restart and from Settings; closing the game in
the middle of a run (no process stays) and of a conversion; and that a stopped run leaves the chart byte for byte as it
was. Also closing and killing the game in the middle of a run, a real download and a conversion, then starting it again;
damaged queue files; and one run of the real generator while a song was
played. `ChartSupplementer` was also checked with an external .NET harness against the real script.

Files: `Assets/Script/Downloads/ChartSupplementer.cs` (runs the script, parses its JSON lines, pure C#),
`ChartSupplementQueue.cs` and `ChartDownloadQueue.cs` (one job at a time each, for the whole session), `ChartQueueStore.cs`
(the queue over a restart), `ChartProcesses.cs` (the outside programs),
`Assets/Script/Menu/Downloads/ChartQueueSession.cs` (the background rule, toasts, supplement after
download, library rescan), `ChartQueuePanel.cs` (the list), `ChartSupplementFeedback.cs` (state and report texts, settings
lookup), `SupplementPopup.cs` (the popup, in the game's own dialog frame: `QolKit/QolDialog.cs`), `ChartDownloadMenu.cs`
(button, focus), `MenuManager.cs` (`CurrentMenu`), `SettingsManager*.cs` (two toggles and two hidden paths), `en-US.json`.

### qol/add-songs-parts

**Add Songs shows the parts an Encore chart really has.** It showed the `diff_*` values the charter typed into song.ini,
which can name parts without a note ("Floral and Fading" by aRandumDude: guitar only, listed with bass, drums and keys).
Encore also scans the notes (`notesData`), and that now decides; a part without a stated difficulty shows 0. In a sample of
167 charts (2027-01-01) 8 claimed parts they lack and 4 had vocals they didn't list; four downloaded files matched the
scan. RhythmVerse charts show what is listed for the file until they are downloaded, then what was counted in it: see
qol/add-songs-real-parts. File: `Assets/Script/Downloads/EncoreProtocol.cs`.

### qol/download-formats (based on qol/all)

**Every file type Add Songs downloads now ends up playable: .rar/.7z are extracted, and Rock Band files with
encrypted audio are converted with Onyx when it's installed.** Checked by downloading popular songs of each type
from each source and running them through YARG.Core's real song scan (`CacheHandler.RunScan`) before and after.

- **File format support** (share = of the RhythmVerse `yarg` listing's directly downloadable links, by first bytes;
  Encore is all `.sng`; Packs are browse-only):

  | Type | Share | Saved as | Loads in YARG before | After this branch |
  |------|-------|----------|----------------------|-------------------|
  | `.sng` (Encore, some RV) | all of Encore | `.sng` file | yes | yes |
  | `.zip` (CH folder inside) | 32% of RV | extracted folder | yes | yes |
  | `.zip` holding a Rock Band CON | some RV zips | extracted folder with the CON | only if its audio is unencrypted | converted with Onyx (below) |
  | CON, unencrypted audio (mogg 0x0A) | ~1 in 7 sampled RV CONs | `_rb3con` file | yes | yes |
  | CON, encrypted audio (mogg 0x0B-0x0D: Magma/C3 customs) | most RV CONs (65% of RV links are CONs) | `_rb3con` file | **no**: badsongs.txt "Mogg file uses unsupported encryption" | converted to a CH folder with Onyx (about a minute each); without Onyx: "Needs Onyx" + Locate Onyx |
  | CON holding several songs (pack), encrypted | rare | `_rb3con` file | no | left as-is: Show File, convert with Onyx's Quick Convert |
  | `.rar` (RAR4 tested; libarchive also reads RAR5) | ~1% of RV, 13 of 64 Packs Drive files | `.rar` file (manual extraction) | no (YARG ignores archives silently) | extracted into a folder with the system's bsdtar |
  | `.7z` | ~1% of RV, 21 of 64 Packs Drive files | `.7z` file (manual extraction) | no | extracted the same way |
  | Drive file shared with a `resourcekey` | a few RV links | nothing (Drive sign-in page) | no | downloaded: the key is now passed on |
  | MediaFire, MEGA, Drive/Dropbox folders, Xbox store pages (official DLC) | ~25% of RV entries | - | browser only | browser only (unchanged) |

- **.rar / .7z** are extracted with `bsdtar` (libarchive), which Windows 10/11 ships as `C:\Windows\System32\tar.exe`
  (also looked for in `/usr/bin`, Homebrew). Same rules as zips: staged in `<name>.part.extracting`, a single top folder
  flattened, `__MACOSX` dropped, absolute/`..` entries refused (listed first, and bsdtar refuses them too), 8 GB cap.
  Nothing is bundled. Without a bsdtar the old behaviour stays (saved as-is, **Show File**, extract by hand).
- **Encrypted Rock Band audio**: after each install `ChartConCheck` opens every CON/LIVE package in the result (the
  file, or the extracted folder) with YARG.Core's `CONFile` and reads each `.mogg`'s version: YARG.Core plays only 0x0A
  (unencrypted) and 0xF0 (YARG's own); anything else is skipped by the scan. The game never decrypts anything itself.
  - With **Onyx** (https://github.com/mtolly/onyx, GPL-3.0, a separate program: *not bundled*), the download goes
    to **Converting** and `OnyxConverter` runs the player's `onyx.exe`: `import <con> --to <tmp>`, adds a `ps` (Clone
    Hero) target to `song.yml`, `build song.yml --target ps --to <folder>`. The result (song.ini, notes.mid, song.ogg,
    album art) replaces the CON as `Artist - Song (Charter)/`. Found at `Program Files\OnyxToolkit\onyx.exe` (the
    installer's default; the desktop exe also runs these commands), or wherever **Locate Onyx...** pointed
    (`OnyxPath` setting). 15 min timeout; Cancel works mid-conversion and leaves the CON as it was.
  - Without Onyx: status **Needs Onyx**, a warning toast, the details panel links the Onyx releases page, and the
    browser button becomes **Locate Onyx...** (file picker; converts right away). A failed conversion shows Onyx's
    last output line and **Convert with Onyx** retries. Packs of several songs are left to Onyx's Quick Convert.
  - Stems follow the source: of 6 converted samples one (Them Bones) came out with drums/guitar/rhythm/vocals stems,
    the other five as a single mixed `song.ogg` (no per-instrument muting on those).
- **Google Drive**: links carrying `resourcekey=` (files shared before Drive's 2021 change) now pass it on; before,
  Drive answered with a sign-in page.
- Not changed: official Xbox store DLC and game rips (encrypted official content) stay browser-only; PS3 `.pkg` and
  Wii files never appear in the `yarg` listing.
- Code: `ChartArchives` (bsdtar runner), `ChartConCheck`, `OnyxConverter` (all pure C#), `ChartInstaller` (rar/7z
  path), `ChartDownloadQueue` (`Converting` state, `EncryptedCons`, `Convert(job)`, `OnyxPath`), `RhythmVerseLinks`,
  `ChartDownloadMenu` (statuses, hints, Locate Onyx / Convert with Onyx), `SettingsManager.Settings` (`OnyxPath`),
  `en-US.json`.

### qol/ui-consistency (based on qol/all)

**One main menu, one look.** The QoL screens are now built from runtime clones of stock YARG pieces (header,
list, rows, sidebar, buttons, fonts, menu palette) through a small kit, and the main menu is regrouped.

#### Menu map

Since qol/recommended-sort **Players** has no tabs: it opens Controls directly, and Improvement begins with the song.

| Main menu | Opens | Notes |
|---|---|---|
| Quickplay | stock music library | unchanged |
| **Practice** | **Practice hub** (`PracticeHubMenu`, `MenuManager.Menu.PracticeHub`) | rows: **Song Practice** (stock practice: music library in Practice mode), **Pitch Practice**, **Improvement** (profile → song → sections); the side panel describes the selected row; Back → main menu |
| **Players** | one screen, header tabs **Profiles \| Controls** (`PlayersTabs`) | Profiles = our `ProfilesMenu` list; Controls = the stock Profiles/connections screen (`ProfileListMenu`) with the same header injected. **Left/Right** (or clicking a tab) switches; the tabs swap the top menu (`MenuManager.SwapTopMenu`), so Back from either tab returns to the main menu. If `profiles.db` is unavailable, Players opens on Controls |
| History | stock | |
| Settings | stock | |
| **Remote Play** | Remote Play dialog | the stock Credits entry, renamed and rewired (same slot) |
| Exit | stock | |

Removed as top-level entries: Pitch Practice, Practice Improvement, Controls, Profiles. Kept paths: a profile
page's **Practice Improvement →** row; Quickplay's Profile overlay → Create Profile (still ends at the main
menu; header tabs are hidden while creating); the Who's Playing / no-microphone / no-players hints now say
**Players → Controls**. The prefab's persistent onClick targets are unchanged (`MainMenu.Practice` now opens the
hub, `MainMenu.Profiles` opens Players), so there is no prefab edit. The menu keeps the stock layout and sizes (2026-12-04: the
scrolling `MainMenuLayout` and the cloned Add Songs entry were removed at the user's request). Add Songs
lives in Quickplay's More Options popup (**Add Songs...**, after Scan Songs).

#### The kit (`Assets/Script/Menu/QolKit/`, namespace `YARG.Menu.QolKit`)

Stock pieces are found on the registered menus (`QolStock`: Profiles list, History, Settings), cloned under a hidden
inactive staging object, stripped of their behaviours (only UnityEngine/TMPro components stay) and placed. A missing
piece logs once and falls back to a plain equivalent.

| Class | API | Cloned from |
|---|---|---|
| `QolScreen` | `Create(name, Menu? menu, sortingOrder?)` → inactive host; `Header`, `Body` (between the 160 px header and the 75 px help bar), `Register()`, `Split(out listArea, out QolPanel sidebar, width = 725, sidebarHeader)` (also static `Split(area, …)`) | Profiles list's canvas + scaler |
| `QolHeader` | `Create(parent)`; `SetTitle(title, subtitle?)` (single / double header); `SetTabs(IReadOnlyList<QolTab>, selectedId)` (null hides the strip); `ShowTab(id)` (no event); `StepTab(dir)`; `TabChanged`, `Back`; `SelectedTab`, `HasTabs` | History's header (HeaderTabs, red back button, gradients) |
| `QolList` | `Create(name, parent)`; `AddRow(text, detail?, height = 64, confirmOnClick)`, `AddLabel`, `AddSection(text)`, `AddCustomRow(height, navigatable)` + `Commit(row, navigate = true)`; `Clear()`, `RemoveLast()`, `SelectedRow`, `SelectedIndex`, `Select(i)`, `ScrollTo`; `SelectionChanged` (keyboard/controller selection scrolls into view) | Profiles list's ScrollView; profile row (background, 2 px border, SelectionGradient highlight); list header |
| `QolPanel` | `Create(name, parent, header = true, headerHeight = 90)` → `Rect`, `Body`, `Title`; `Strip(name, parent)`; `ListBackground(name, parent)` | Profiles sidebar art + its header strip; list background |
| `QolDialog` | `Create(name, parent)` → `Title`, `Content` (1220 x 405); `AddButton(name, text, color, onClick)` | the message dialog: tint, frame, title, button row |
| `QolButton` | `Create(name, parent, background, onClick, out label, fontSize?)`; `CreateChip(name, parent, out label, fontSize?)` → `QolNavItem`; `SetColor(button, label, bg)` | the sidebar's Edit Profile round button |
| `QolInput` | `Create(name, parent, placeholder, fontSize?)` | Settings search field |
| `QolNavItem` | `Confirmed`, `Adjusted(dir)`, `SelectedChanged`, `ConfirmOnClick` | (was `DownloadNavItem`) |
| `QolText` | `Create(name, parent, QolTextStyle, alignment, size?)`, `Apply(text, style, size?)`, `Font/Size/ColorOf(style)`. Styles: Title, Subtitle, Section, Row, RowDetail, PanelTitle, Body, Caption, Button | font/size/style read from stock TMPs (header title, sub header, list header, profile name, setting description, sidebar title, button label) |
| `QolColors` | `Text, Dim, Disabled, Section, Accent, Highlight, Positive, Negative, Warning, ButtonPrimary/Secondary/Cancel/Dark/Disabled`; `Faint(a)`, `WithAlpha`, `Hex`, `Tint`, `TextOn(bg)` | every value is read through the `MenuData.Colors` getter, which returns `MenuSkinManager.ApplyColors(_colors)`, so menu skins apply (verified: nothing reads `_colors` directly, and no hard-coded colour is left in the migrated screens' chrome) |
| `QolListScreen` | base MonoBehaviour: `Create<T>(menu, name, sidebarWidth)`; `Build()`, `Back()`, `AddEntries`, `OnSelectionChanged`, `OnTabChanged`, `LeftRightSwitchesTabs`; helpers `SetTitle`, `AddHeading/AddLabel/AddRow`, `RebuildScheme` (Green/Red/Up/Down; Left/Right = tabs or Change) | screen + list + side panel + hint caption |

Dialogs stay `DialogManager` (`QolDialog` is for popups with fields no stock dialog has); overlays stay `PopupMenu`.

#### Audit (before → after), against stock Profiles list / History / Music Library / Settings

| Screen | Fonts | Colours | Header | Rows / selection | Help bar |
|---|---|---|---|---|---|
| Pitch Practice | TMP default font (not Barlow), title 56 bold centred → kit Body/Caption (Barlow via stock TMPs), sizes kept | full-screen (0.02, 0.02, 0.04, .94) overlay, white text, white .6 dim, selection (1, .83, .23) → stock list background art, `QolColors.Text/Dim/Highlight` | none (centred title, no back button) → stock header with title + red back (does what Red does on each screen) | custom 1100×58 rows, white .08 highlight → same rows, `Faint(.08)` highlight, Highlight-coloured text | own schemes on the stock help bar → unchanged |
| Downloads | Barlow found by name, own sizes → `QolText` styles | `DownloadMenuUi` constants (panel black .55, rows white .05/.08, selected white .20, chips white .10, input black .6, dim white .6) and `#5BD67A / #E8C547 / #FF6B6B` status colours → stock panel/row art, `QolColors.Positive/Highlight/Negative` | own 46 pt bold title + coloured tab chips → stock header, sources as stock header tabs | own alternating rows + white overlay → stock row shell + stock selection gradient; filter chips = stock dark buttons with the stock selection outline | unchanged |
| Profiles / Improvement (`ProfileMenuBase`) | own title 46 bold, subtitle 24, rows 24, hint 21 → stock header (single/double), Row/RowDetail/Caption styles | black .55 panels, alternating rows, white .20 selection; legend `#73BFFF / #FFD14D` → stock list + sidebar art; graph series and legend from `Accent` (.75 alpha) and `Highlight` | own title text → stock header (+ Players tabs on the list page) | own rows → stock row shell / selection | unchanged scheme; Left/Right also switch Players tabs on the list page |
| Create flow + tabs | as Profiles | as Profiles | own title → stock header, tabs hidden | Genres/Artists/Songs stay **list rows** (» marks the active one, Left/Right cycle) so navigation is unchanged | unchanged |
| LineChart | default font labels → `QolText` Caption (axis 18) | grid white .12 → `QolColors.Faint()`; series colours come from the kit | — | — | — |
| Practice hub / Players | built on the kit | kit | stock header (Players: tabs) | stock list rows | Green/Red/Up/Down (+ Left/Right tab switch on Players) |

**Couldn't match stock exactly:** dense lists use 64 px rows (the stock row is 98) with the Row font at 0.85 so long
lists fit; Pitch Practice's setup rows stay custom (centred value with clickable < > arrows); the Downloads
details pane keeps its own layout inside a stock sidebar, its queue is a kit list with 48 px rows; Controls keeps its stock
prefab body, and the injected Players header replaces its `GenericHeader` at runtime; the lane, graph and progress
bars keep their own drawing.

#### Files

- New: `Assets/Script/Menu/QolKit/*`, `Main/PracticeHubMenu.cs`, `Profiles/PlayersTabs.cs`.
- Changed: `Main/MainMenu.cs`, `MenuManager.cs` (`Menu.PracticeHub`, `SwapTopMenu`), `Profiles/*Menu*.cs`,
  `Profiles/LineChart.cs`, `Downloads/ChartDownloadMenu.cs`, `Downloads/ChartPacksPanel.cs`,
  `PitchPractice/PitchPracticeMenu.cs`, `PitchPractice/PitchPracticeLane.cs` (label font), `en-US.json`
  (`Menu.PracticeHub.*`, `Menu.Players.*`, main-menu label "Players", colour placeholders in the graph legends,
  "Players → Controls" hints).
- Removed: `Downloads/DownloadMenuUi.cs` (`DownloadNavItem` became `QolKit/QolNavItem`).
- No prefab or scene edits.

### qol/profiles (based on qol/all) — superseded by qol/recommended-sort

The profiles of persons are gone since qol/recommended-sort; of what follows, only the relabelled strings and Practice
Improvement (now for everybody together) remain.

**Profiles are people; instrument connections are controllers.** What stock YARG calls a *profile* (binding,
instrument, settings) is an **Instrument Connection** in this fork (relabelled strings below). A **Profile** is a
person. A profile's **recommendations come only from its own picks** (and its onboarding answers), never from what
it played or on which instrument: in a group rotating instruments, the recommendations follow whoever *picked* the
song, not whoever happened to play guitar on it. Replaces the qol/people design (a person owning connections),
which is removed.

- **Storage:** `<persistent data>/profiles.db` (sqlite-net, separate from `scores.db`, whose schema is untouched).
  Tables: `Profiles` (Id, Name, CreatedAt), `Seeds` (onboarding answers: ProfileId, Kind 0 genre / 1 artist /
  2 song, Display, Key, SongChecksum, Position), `Picks` (ProfileId, Date, SongChecksum, SongKey, SongName,
  SongArtist, Genre), `Performances` (ProfileId, Date, ConnectionId, SongChecksum, SongKey, SongName, SongArtist,
  Genre, Instrument, Difficulty, Percent 0–1, NotesHit, NotesMissed, Score, Stars, IsFc, SongSpeed),
  `PracticeAttempts` (ProfileId, Date, SongChecksum, SongKey, SongName, SongArtist, SectionLabel, SectionNames
  `|`-separated, StartTime, EndTime, Speed, Instrument, Difficulty, NotesHit, NotesMissed, Completed),
  `ConnectionProfiles` (ConnectionId → ProfileId: who last played through a connection) and `Meta`.
  Deleting a profile deletes all of its rows.
- **Migration:** a qol/people `people.json` becomes profiles once (same id and name, no answers); each linked
  connection becomes its "who's playing" default. `people.json` / `peopleLastViewed.json` are renamed to
  `*.migrated`.
- **Profiles menu** (main menu → **Profiles**, a runtime clone of a main-menu button placed after History):
  the list (`+ Create Profile`, then each profile with its pick/play counts; **Yellow** renames, **Blue** deletes
  after a Cancel/Delete confirmation) and a profile's page: Instrument and Genre filter rows (**Left/Right**, they
  combine), **Practice Improvement →**, Rename, Delete, then the recent picks and recent plays. The right side is
  the **performance graph**: accuracy (notes hit %) per play over time, with a rolling average of the last 5 plays,
  and a stats line (plays, average, last-5 average, FCs). The graph is a small `MaskableGraphic`
  (`LineChartGraphic`), no packages.
- **Create profile** (from the list, or from Quickplay's Profile overlay): a name (YARG's rename dialog, unique
  ignoring case, at most 32 characters) and a menu of three tabs, **Genres / Artists / Songs**, with the hint that
  *only one is needed*. The chosen tab lists its answers (choose one to remove it) and `+ Add …`, which opens a
  picker of the library's genres (most songs first), artists or songs (A–Z; **Yellow** searches; already-chosen
  answers are not listed). Each tab takes 1–10 answers, no repeats (matched on the normalised song key text, so
  "Beyoncé" = "beyonce"). The same limits are checked again by `ProfileStore.Create` before anything is written.
  Finishing always lands on the **main menu**.
- **Seed weighting** (`TasteWeights`, `SongRecommender`): every answer becomes a fading pseudo-pick. A tab shares a
  budget of 1.5 between its answers (one answer weighs 1.5, like one-and-a-half newest picks; ten weigh 0.15 each),
  times `fade = max(0, 1 − picks / 10)`: the answers are gone after 10 real picks. A song answer is a seed like a
  pick (its similar songs) plus the song itself at 0.8 w; an artist answer adds the artist's songs at 0.8 w and the
  neighbours of up to 5 of them at 0.5 w × similarity; a genre answer adds the library songs whose song.ini genre or
  similarity genre tags match, at 0.6 w. Reasons: "You chose …", "You like …".
- **Recommendations** (`SongRecommender.Recommend(profileId, …)`): pick seeds are the profile's last 5 distinct
  picks (weights 1, .75, .56, .42, .32), `base = Σ weight × similarity` with the same offline fallback as before
  (same artist 0.55, same genre 0.35), plus the answer terms. `score = base × freshness × genre bonus`: never picked
  ×1.15, last picked > 30 days ago ×1.05, > 7 days ×0.95, else ×0.85; ×1.10 for a never-picked song sharing a
  genre with a seed. The last 15 picks are dropped, at most 2 per artist. No instrument, difficulty or tier factor
  any more (plays are not taste).
- **Attribution:** *the picking profile gets credit for the pick; everyone who played gets performance credit.*
  - **Pick:** only a song started from **Quickplay** (song, setlist or show) counts, for Quickplay's current profile.
    The library arms the pick (`ProfilePicks.Arm`), Difficulty Select commits it when gameplay loads (one pick per
    song started) and returning to the library disarms it. Practice, Play With Replay and anything reached from
    History are never picks. Picks are the only taste history.
  - **Who's playing:** Difficulty Select has a **Who's Playing** row per human player (when profiles exist): No
    Profile or a profile. It defaults to the last profile used on that connection (`ConnectionProfiles`).
  - **Performance:** `GameManager.EndSong` writes one `Performances` row per player with a profile, after the stock
    score write. Bots, sitting out, replays, watching a replay and practice are skipped.
  - **Practice attempts:** `PracticeManager` logs one attempt per player with a profile when a loop completes or is
    restarted (`ResetPractice`), when a new section/range is chosen (`SetPracticeSection`), and when practice is
    quit (`ForceQuitSong`). A cut-short attempt needs at least one hit note; nothing is logged without notes.
- **Practice Improvement** (main menu → **Practice Improvement**, after Pitch Practice; More Options →
  **Practice Improvement…** in the Practice library; or a profile's page): choose a profile, then a practiced song
  (most recent first), then the sections: a **Speed** filter row (All or each speed practiced), then one row per
  practiced section in song order, "Solo 2: 41% → 78% over 12 tries" (the means of the first 3 and the last 3
  tries). The selected section is graphed (each try plus a rolling average of 5), next to the **weakest sections**
  (lowest mean of their last 3 tries).
- **Quickplay's Profile overlay** (**Select** in the music library, "Profile" in the help bar): the More Options
  popup opened in a profile mode, same look, navigation and Back. Entries:
  - **Change Current: <name/None>** → None and every profile; choosing one makes it current and returns to the
    overlay. The current profile is the picking profile.
  - **Create Profile…** → the create flow above (the new profile becomes current), ending on the main menu.
  - With a current profile, the views (the current one marked »): **All Songs** (stock list), **Recommended**
    (up to 30 songs, best first, each with its reason), **Played** (songs the profile picked or has a performance
    for, newest pick/play first), **Not Played** (the rest, in the current Sort). Choosing a view applies it and
    closes the overlay.
  - Views compose with search, Sort and **Filters**: the view narrows the song set first and the filters apply on
    top; Recommended recommends *within* the filtered set (stock "Recommended Songs" hides itself under filters,
    this one does not). Played and Recommended keep their own order (the sort-info banner says so); Not Played
    follows the Sort.
  - The header reads `QUICKPLAY · SAM · RECOMMENDED` (`QUICKPLAY · SAM` for All Songs). With None the library is
    exactly stock. Current profile and view are remembered in `settings.json` (`LibraryProfileId`,
    `LibraryProfileView`). While a profile is current, stock's connection-based Recommended Songs section is hidden.
- **Relabelled UI strings** (kept from qol/people, `en-US.json` only, code identifiers unchanged):
  `Menu.Main.Options.Profiles`, `Menu.ProfileList.Name` ("Instrument Connections"), `Menu.ProfileList.ActiveProfiles`
  ("Active Connections"), `Menu.ProfileList.AddProfile` ("Add Connection"), `Menu.ProfileInfo.Name` ("Edit
  Instrument Connection"), `Menu.Toast.ProfileCreated`, `Menu.DifficultySelect.WarningPlayerNoInputDevice`,
  `Menu.DifficultySelect.WarningVocalistNoMicrophone`, `Menu.MusicLibrary.NoPlayersConnected`,
  `Menu.PitchPractice.NoMicrophone`.
- **Removed from qol/people:** `Player/PeopleStore.cs`, `Menu/ProfileList/ProfileSidebar.People.cs` and the
  sidebar's Person row hooks, `LibraryPerson`/`LibraryPersonSelection`, the Select person switch, the
  `QueryPlayer(s)RecentPlays` / `GetRecentPlays` / `PlayerPlayRecord` score queries (`Scores/` is stock again), the
  library edits of qol/recommendations (`MusicLibraryMenu*.cs`, `RecommendedSongs.cs` are back to stock plus small
  hooks), and their strings.
- **Tests:** there is no EditMode test assembly; the rules are plain C# (`Profiles/ProfileRules.cs`: form limits,
  validation, `TasteWeights`, `AttributionRules`) and were checked with an external .NET 8 console harness that links
  `ProfileRules.cs` and `SongKey.cs` (42 checks).

Files: `Assets/Script/Profiles/` (new: `ProfileRules.cs`, `ProfileRecords.cs`, `ProfileStore.cs`,
`ProfilePicks.cs`), `Assets/Script/Menu/Profiles/` (new: `ProfileMenuBase.cs`, `ProfilesMenu.cs`,
`ImprovementMenu.cs`, `LineChart.cs`), `Menu/MusicLibrary/LibraryProfileView.cs` (was `LibraryPerson.cs`),
`MusicLibraryMenu.ProfileView.cs` (new), `MusicLibraryMenu.cs`, `MusicLibraryMenu.SortFilter.cs`,
`MusicLibraryMenu.Playlist.cs`, `ViewTypes/SongViewType.cs`, `PopupMenu.cs`, `DifficultySelectMenu.cs`,
`Gameplay/GameManager.Profiles.cs` (new), `GameManager.cs`, `Gameplay/PracticeManager.Profiles.cs` (new),
`PracticeManager.cs`, `Menu/Main/MainMenu.cs`, `Menu/MenuManager.cs` (`Profiles`/`Improvement` menus,
`PopToMainMenu`), `Persistent/GlobalVariables.cs`, `Settings/SettingsManager.Settings.cs`,
`Song/Recommendations/SongRecommender.cs`, `en-US.json`.

### qol/people (based on qol/all) — superseded by qol/profiles

People owned instrument connections and the recommendations followed the person behind the first signed-in
connection. Replaced by qol/profiles above (profiles are independent of connections; recommendations follow picks).
Its `people.json` is migrated into `profiles.db` on first start. Only its UI relabels (Instrument Connections) remain.

### qol/note-skins (based on qol/all)

**Custom note skins: play with your own gem images.** Drop PNGs into a folder, pick the folder per instrument
connection (YARG profile), and those
images replace the theme's note models gem type by gem type. Anything the folder doesn't have keeps the selected
theme's model, so a partial skin works.

- **Folder:** `<persistent data>/custom/noteSkins/<SkinName>/`, e.g. for a Test Build
  `%USERPROFILE%\AppData\LocalLow\YARC\YARG\dev\custom\noteSkins\My Skin\` (`release\` for a plain build). The folder
  is created on first use. Images: `.png` (preferred), `.jpg`/`.jpeg`. File names are case-insensitive.
- **Setting:** Instrument Connections menu (stock YARG's "Profiles"), sidebar, **Note Skin** (right under Note
  Theme): `Default (theme)` or a folder name. Per instrument connection, like the theme (not per person). The folders are rescanned every time the sidebar opens or shows a profile, and a skin
  whose files changed is reloaded at the next song. The choice is stored in
  `<persistent data>/noteSkinSelections.json` (profile id -> folder name), not in the profile itself: `YargProfile`
  lives in the YARG.Core submodule, which this fork doesn't modify. Hidden for Vocals and Pro Keys.
- **Clone Hero naming:** there isn't a Clone Hero note skin format to copy. Clone Hero's own docs list highways,
  backgrounds, icons and colour profiles as custom content, but no notes
  (https://wiki.clonehero.net/books/clone-hero-manual/page/other-custom-content), and the v1.1 changelogs only mention
  rebuilt built-in textures (https://clonehero.net/2026/04/30/ch-v1.1-release.html). "CH note skins" in the community
  replace the game's internal texture atlases (e.g. `fiveFretAtlas.png` through the third-party
  https://github.com/sergioadair/Cool-Mod-For-CloneHero), with no per-gem files and no documented layout. So the
  names below are this fork's own, using Clone Hero's lane colour names. Cutting single gems out of a CH atlas
  and naming them this way works.
- **File names** (`<c>` = `green`, `red`, `yellow`, `blue`, `orange`. Each lookup tries the names left to right and
  uses the first file that exists; if none exists, that gem uses the theme model):

  | Gem | Five-fret guitar / bass, 5-lane keys | Drums (4-lane / pro / 5-lane) |
  |-----|------|------|
  | Strum note / drum pad | `<c>`, `note` | `<c>`, `note` |
  | HOPO | `<c>_hopo`, `hopo` | |
  | Tap | `<c>_tap`, `tap` | |
  | Open note (full width) | `open` | |
  | Open HOPO/tap (full width) | `open_hopo` | |
  | Cymbal | | `<c>_cymbal`, `cymbal` |
  | Accent / ghost tom | | `<c>_accent`, `accent` / `<c>_ghost`, `ghost`, then the pad names |
  | Accent / ghost cymbal | | `<c>_cymbal_accent`, `cymbal_accent` / `<c>_cymbal_ghost`, `cymbal_ghost`, then the cymbal names |
  | Kick (full-width bar) | | `kick` |
  | Kick in a dedicated kick lane | | `kick_lane` |
  | Star power version of any image | add `_sp`: `green_sp`, `green_hopo_sp`, `open_sp`, `red_cymbal_sp`, `kick_sp`, ... | |

  Drum colours follow the colour profile's pads: 4-lane red/yellow/blue/green (cymbals use the same colour names),
  5-lane red/yellow/blue/orange/green. Five-fret and keys share the same images. Wildcard notes, 6-fret and pro keys
  always use the theme.
- **Colours:** a lane image (`green.png`) is drawn as-is unless `tint = true`. A generic image (`note.png`, `hopo.png`,
  `cymbal.png`, ...) is meant to be grey/white and is always multiplied by the colour profile's note colour, so one
  image can cover every lane. A star power note uses its `_sp` image if there is one; otherwise the normal image is
  multiplied by the profile's star power colour. Missed notes take the miss colour (tinted) or are greyed (untinted).
  Drum activation notes pulse only when tinted.
- **skin.ini** (optional, in the skin folder; `key = value`, `;` comments, sections ignored):

  | Key | Default | Meaning |
  |-----|---------|---------|
  | `tint` | `false` | multiply lane images by the colour profile's note colours |
  | `scale` | `1.0` | gem size multiplier (0.1-3) |
  | `orientation` | `camera` | `camera`: stand up parallel to the screen (Clone Hero's sprite look); `flat`: lie on the highway, image top pointing down the track |
  | `sustain_<c>` | (theme) | sustain colour for a lane, `#RRGGBB`, e.g. `sustain_green = #28C83C` (five-fret and keys; not while star power is shown, not when missed) |

- **Size:** gems are 90% of a lane wide (times `scale`), open notes and kicks 95% of the highway; the height follows each
  image's aspect ratio. So a 128x128 image gives a round gem, and a 1024x80 image a thin bar.
- **Rendering:** the theme prefab is built as before and a textured quad is added next to the model inside each note
  group (`NoteSkinQuad`). When a pooled note spawns, its element picks the lane (the colour profile's fret index) and
  the note group shows either the quad or the theme model. The quad is tilted by the track camera's pitch so it faces
  the screen, and lifted so its bottom edge sits on the highway; that is computed when the note appears, not every frame.
  Shader `Assets/Resources/NoteSkinUnlit.shader` (`YARG/NoteSkinUnlit`): unlit, alpha-blended, `Cull Off`, no depth
  write, queue Transparent+10, `_MainTex * _Color`. It uses `highways.hlsl`'s `YargTransformWorldToHClip`, like the
  other highway shaders, so gems follow the per-highway cameras, curvature and the far-end fade.
- **Performance:** each image is loaded once per skin (`Texture2D.LoadImage`, mipmapped, then made GPU-only) with one
  shared material. Tints go through a `MaterialPropertyBlock` and are only set when they change. The note prefab is
  built once per theme+style+skin and cached by `ThemeManager` like theme prefabs; pooled notes copy it, so nothing
  is allocated per note. The quad mesh is shared.
- **Models:** not supported. `.obj` files are ignored. Images only.
- **Example skin:** `Assets/StreamingAssets/noteSkins/Example Circles/`, generated by
  `python tools/make_example_note_skin.py` (Pillow): outlined circles per colour, HOPO (white ring), tap (dark centre),
  `_sp` strum gems (cyan with a coloured ring), diamond cymbals, open and kick bars, and a commented `skin.ini`. It shows
  in the dropdown as **Example Circles (example)** with no download needed. A user folder with the same name replaces it.
  Accents/ghosts fall back to the pad images, and HOPO/tap/cymbal star power to the tinted normal image, so the
  fallbacks get exercised too.

Known limits:
- The settings menu's highway preview still shows the theme's notes.
- Changing a skin's files during a song takes effect at the next song.
- The skin choice is stored by profile id, so it stays with a profile on this machine only and isn't exported with it.

Files: `Assets/Script/Themes/NoteSkins/NoteSkin.cs` and `NoteSkinManager.cs` (new),
`Assets/Script/Gameplay/Visuals/TrackElements/NoteSkinQuad.cs` and `INoteSkinTarget.cs` (new), `NoteGroup.cs`,
`NoteElement.cs`, `Guitar/FiveFretGuitarNoteElement.cs`, `Drums/FourLaneDrumsNoteElement.cs`,
`Drums/FiveLaneDrumsNoteElement.cs`, `FiveLaneKeys/FiveLaneKeysNoteElement.cs`, `Themes/ThemeManager.cs`,
`Gameplay/Player/TrackPlayer.cs`, `Menu/ProfileList/ProfileSidebar.cs` + `ProfileSidebar.NoteSkins.cs` (new; the row
is a runtime copy of the theme row, so no prefab change), `Assets/Resources/NoteSkinUnlit.shader` (new),
`Assets/StreamingAssets/noteSkins/Example Circles/*` (new), `tools/make_example_note_skin.py` (new), `en-US.json`.

### qol/skins-chart-menu-bg (based on qol/all)

**Three skin additions: per-chart skins, menu skins, and a choice of how global backgrounds rotate.** No scene or
prefab changed.

**A) Per-chart skins.** A song can carry its own look. It is applied automatically while that song plays and
reverted when gameplay unloads. Setting: **Graphics > Skins > Use Chart Skins** (default ON).

- **Highway image:** the song folder's `highway.png`, `highway.jpg` or `highway.jpeg`. These are Clone Hero's names
  for a per-song highway, so charts that already ship one just work. Sources:
  - [CH wiki, Custom Content > Song-specific Content](https://wiki.clonehero.net/books/guides-and-tutorials/page/custom-content).
    Clone Hero's toggle for it is "Song Highways".
  - The [SNG format's file registry](https://github.com/mdsitton/SngFileFormat), which lists `highway.{png,jpg,jpeg}`.

  The image replaces the highway preset's background layer for every track player on the song (parallax 1, as for a
  preset `background.png`). The side pattern, colours and waviness stay the player's own. Clone Hero's animated
  `highway.webm` is not supported. CH has no per-song colour or note-skin files.
- **`yarg_skin.json`** (optional, in the song folder):

  ```json
  {
    "highwayPreset": "Name or GUID",
    "colorProfile":  "Name or GUID",
    "cameraPreset":  "Name or GUID",
    "highway": { "BackgroundBaseColor1": "#101020", "BackgroundPatternColor": "#FF66AA", "StarPowerColor": "#00E5FF" }
  }
  ```

  - Presets are looked up by GUID or by name (case-insensitive, built-in presets first). An unknown name logs a
    warning and keeps the player's own preset.
  - `highway` takes any `HighwayPreset` colour field: `StarPowerColor`, `BackgroundBaseColor1/2/3`,
    `BackgroundPatternColor`, `BackgroundGrooveBaseColor1/2/3`, `BackgroundGroovePatternColor`. Colours are
    `#RRGGBB` or `#RRGGBBAA`. The colours are applied to a copy of `highwayPreset`, or of the player's own highway
    preset if none is named.
- **.sng:** YARG.Core's public `SngFile` exposes the packed files (its listing names are lowercase), so a
  `highway.png` or `yarg_skin.json` inside a `.sng` works too. CON packages are not supported.
- **Players:** each player's in-memory colour profile, camera and highway preset are swapped
  (`YargPlayer.OverridePresets`) right after `RefreshPresets` in `CreatePlayers`, and restored in
  `GameManager.OnDestroy`. Only parts the chart defines change. The profile's saved preset ids are never touched.
  The highway image and camera only affect track players (vocals have neither). Replays of the song get the same
  skin.

**B) Menu skins.** Folders in `<persistent data>/custom/menuSkins/<Name>/`. Setting: **Graphics > Skins > Menu Skin**
(Default / one entry per folder; the list is re-read each time the settings are shown), plus **Open Menu Skins
Folder**.

- **`background.mp4` / `background.webm`** (video, looped, muted) **or `background.png/.jpg/.jpeg`.** Video wins if
  both exist. The background fills the screen (cropped, not stretched) on an overlay canvas at sorting order -100,
  so it sits over the 3D menu backdrop (`MenuBackground.prefab`) and under every menu: main menu, music library,
  settings, profiles and so on.
  - It is added at runtime by `MainMenuBackground` in the menu scene only.
  - The score screen keeps its stock backdrop: it has world-space UI that an overlay would cover.
- **`skin.json`** (optional):
  - `"accent"` sets `BrightButton`, `HeaderPrimary`, `HeaderSelectedPrimary`, `HeaderSecondary`, `SubheaderPrimary`,
    `ActionPrimary` and `SetlistPrimary`.
  - `"text"` sets `BrightText`, `PrimaryText`, `TrackDefaultPrimary` and `TrackSelectedPrimary`.
  - `"secondaryText"` sets `TrackDefaultSecondary`, `TrackSelectedSecondary` and `HeaderTertiary`.
  - `"colors": { "<any MenuColors field>": "#hex" }` is applied last.
  - `"backgroundDim": 0-1` adds a black overlay on the background.
- **How colours are applied:** through YARG's one central palette, the `MenuColors` asset behind `MenuData.Colors`.
  The getter now returns a skinned copy (rebuilt only when the skin changes); the asset itself is never modified.
  Only UI that reads `MenuData.Colors` changes: music library rows and headers, dialog and colored buttons, the
  Downloads menu, and similar. Colours baked into prefabs stay stock. Already-drawn screens pick up a new skin when
  redrawn (scroll the list or reopen the menu).
- **Example skin:** the first time the menuSkins folder is needed (the menu scene loads, or the folder button is
  pressed) it is created with **`Example/`**: a generated 960x540 purple-to-teal gradient with pink diagonal
  stripes (`background.png`) and a `skin.json` (pink accent, white text, light-blue secondary text, green/red
  confirm/cancel, dim 0.2). If you delete it, it is not recreated (only a missing menuSkins folder triggers it).

**C) Global background mode.** **What stock does:** when a song has no background of its own (or Disable Per-Song
Backgrounds is on) and global backgrounds are enabled, `VenueLoader` lists the venue folder (`*.yarground`, `*.mp4`,
`*.mov`, `*.webm`, `*.png`, `*.jpg`, `*.jpeg`, subfolders included, plus the launcher's `.yarground` venues). It
then picks **uniformly at random every song**, with no memory, so repeats are common. Two stock problems:

- An image that fails to load was retried forever (an infinite loop if every image is broken).
- Upper-case extensions (`.PNG`) were dropped.

New setting **General > Venues/Backgrounds > Global Background Mode**:

- **Shuffle Each Song** (default): a random file, never one of the last 3 picks (or N-1 with N files).
- **Fixed**: always the file chosen in the new **Fixed Global Background** dropdown, which lists the files above.
  If that file is missing or can't be loaded, it shuffles instead.
- **Sequential**: the next file by path order each song, wrapping around. The position is kept in the hidden
  `LastGlobalBackground` field in settings.json, so it carries across restarts.

A file that fails to load is skipped and the next candidate is tried. Disable Per-Song Backgrounds, Disable Global
Backgrounds, Disable Default Background and Song Background Opacity work exactly as before. The mode only decides
which global file is used.

Files:

- New: `Assets/Script/Skins/ChartSkin.cs`, `MenuSkinManager.cs`, `MenuSkinBackground.cs`;
  `Settings/Types/MenuSkinSetting.cs`, `GlobalBackgroundFileSetting.cs`.
- Changed: `Venue/VenueLoader.cs` (modes, no-repeat, skip failures), `Player/YargPlayer.cs`
  (`OverridePresets`/`ClearPresetOverrides`), `Gameplay/GameManager.cs` and `GameManager.Loading.cs` (begin/apply/
  revert), `Gameplay/Player/TrackPlayer.cs` and `Gameplay/Visuals/TrackMaterial.cs` (chart highway texture),
  `Menu/Common/Data/MenuData.cs` (skinned palette), `Menu/Main/MainMenuBackground.cs` (adds the background),
  `Settings/Types/DropdownSetting.cs` and `Menu/Settings/Visuals/DropdownSettingVisual.cs` (`RefreshOnShow` for
  folder-backed dropdowns), `SettingsManager.cs`, `SettingsManager.Settings.cs`, `en-US.json`.

### qol/recommendations (based on qol/all)

Since qol/recommended-sort the recommendations are a sort of the library and go by the last songs played; that section
has the current rules. The similarity data and the matching of songs below are unchanged.

**Song recommendations from a similarity dataset.** Since qol/profiles the recommendations belong to a *profile*
(a person) and come from its Quickplay picks and onboarding answers only; they are shown by Quickplay's Profile
overlay (Recommended view), not in the stock "Recommended Songs" section, which is stock again. See qol/profiles for
the current algorithm, attribution and UI; this entry keeps the similarity data and song matching, which are
unchanged.

- **Similarity data** (optional): `similarity.json` from `scripts/music_similarity.py` in the rhythm_game_generator
  repo (MusicBrainz/ListenBrainz/Discogs genres and artist similarity, top 20 similar library songs per song).
  - Copy it to `<persistent data>/recommendations/similarity.json`, e.g. for a Test Build
    `%USERPROFILE%\AppData\LocalLow\YARC\YARG\dev\recommendations\similarity.json` (`release\` for a plain build).
  - Or point at it from `settings.json` (game closed): `"RecommendationsDataPath": "C:\\path\\to\\similarity.json"`
    (a folder holding `similarity.json` works too). Empty/null = the default location.
  - Loaded on a background thread when the library opens (≈12 MB, about a second); reloaded when the file changes.
    The log says `Recommendations: loaded N songs` and `Recommendations: X of Y library songs matched`.
  - Missing or unreadable file: everything still works with the offline fallback below.
- **Matching songs to the data:** song key = `key_text(artist) + "|" + key_text(name)`, ported exactly from
  `rhythm_gen/music_meta.py` (`SongKey.cs`: strip a trailing `HH:MM MM/DD` tag, NFKD, drop combining marks, lowercase,
  `&` → ` and `, non-`[0-9a-z]` runs → one space, trim). Checked against Python on all 2,375 library entries plus
  tricky strings (0 differences), and 20 random song.ini songs from the library were all found in the data.
  If a key is unknown, the chart's path relative to a song folder (or the data's `library_root`) is tried
  (CON files: the title picks between the songs in one file).
- **Algorithm:** see qol/profiles. (Originally seeded from the score database's recent plays with instrument,
  difficulty and tier factors and a Select "person switch"; all of that was removed by qol/profiles.)

Files: `Assets/Script/Song/Recommendations/` (new: `SongKey.cs`, `SimilarityData.cs` (+`SimilarityStore`),
`LibrarySongKeys.cs`, `SongRecommender.cs`), `Menu/MusicLibrary/LibraryProfile.cs` (new; `LibraryPerson.cs` since
qol/people), `RecommendedSongs.cs`,
`MusicLibraryMenu.cs`, `MusicLibraryMenu.SortFilter.cs`, `ViewTypes/SongViewType.cs` (reason text),
`Scores/ScoreDatabase.cs` (`QueryPlayerRecentPlays`, `PlayerPlayRecord`), `Scores/ScoreContainer.cs`,
`Settings/SettingsManager.Settings.cs` (`RecommendationsDataPath`), `en-US.json`.

### qol/more-sources (based on qol/all)

**Download Songs gets two more sources: RhythmVerse (searchable) and Packs (browse-only).** Tabs on the title row:
**Encore | RhythmVerse | Packs**, clickable, or **Start** / **Left/Right** (while browsing results) to switch. Switching
waits 0.6 s before searching, so cycling through tabs sends no requests. Search text and filters carry over.

- **RhythmVerse** (rhythmverse.co), through the endpoint its own song browser uses (`POST /api/yarg/songfiles/list`, or
  `/songfiles/search/live` when there's text: `list` refuses text). The `yarg` path limits results to files YARG can
  play. Every form field was checked against the live server, which rejects fields it doesn't know.
  - Filters map to `instrument[]`, `tierinstrument[]` + `tier[]` (difficulty needs an instrument there; the status
    line says so), `song_length[]` (fixed ranges <3/3-5/5-7/7-10/10+ min, so "5-8 min" becomes 5-10 and the status
    line says it's approximate). The fifth chip is **Sort** (Relevance/Newest/Most Downloaded/Song Title/Artist)
    instead of Search In: RhythmVerse searches titles, artists and charters at once.
  - Rows show the file format, size and host; album art from RhythmVerse; library marks use the same index as Encore.
  - **Download links, by host** (each checked on real links from the listing):

    | Link | In game |
    |------|---------|
    | Hosted by RhythmVerse (`/download_file/...`) | downloaded |
    | Dropbox file (`/s/`, `/scl/fi/`) | downloaded via `dl=1` |
    | Google Drive file (`/file/d/ID`, `open?id=`, `uc?id=`) | downloaded via `drive.usercontent.google.com/download?id=ID&export=download&confirm=t`; an HTML answer (quota, sign-in) fails with "use Open in Browser"; a `resourcekey` is passed on since qol/download-formats |
    | Any other URL ending in .sng/.zip/.rar/.7z | tried directly; a web page instead of a file fails the same way |
    | MediaFire, MEGA, Dropbox/Drive folders, store pages, anything else | **Open in Browser** only (the main button becomes Open in Browser) |

    Every download is checked: HTTP status, `Content-Type: text/html`, Content-Length, then the file's first bytes.
  - **What gets saved** (by the first bytes, not the URL), in the chosen folder:

    | File | Saved as |
    |------|----------|
    | `.sng` | `Artist - Song (Charter).sng` |
    | `.zip` | extracted into the folder `Artist - Song (Charter)/` (a single top folder inside the zip is flattened; `__MACOSX` skipped; zip-slip safe; 8 GB cap) |
    | CON / LIVE (Rock Band) | `Artist - Song (Charter)_rb3con` as-is (YARG scans extension-less files as CON) |
    | `.rar` / `.7z` | since qol/download-formats: extracted like a zip with the system's bsdtar. Without one: `Artist - Song (Charter).rar/.7z` as-is: YARG can't read them, so a toast and the details panel say to extract it, and **Show File** opens it in the file explorer. Not added to the library marks. |

    An existing chart triggers the Replace dialog as before; if the file turns out to be a different type than
    expected, it gets a " (2)" name instead of overwriting something else.
- **Packs**: the community "Clone Hero Songs, Setlists, and Backgrounds/Highways Master List" Google Sheet, as sections
  (Guitar Hero, Rock Band, Community Setlists & Packs, CSC Monthly, Verified Charters, Discographies, Albums...) and
  their packs (566 links when written). Browse-only: packs are mostly Google Drive folders, which need an API key and
  hit quota limits, so **Green / Open in Browser** opens each one. **Blue** jumps to the next section, **Orange** opens
  the sheet itself, **Select** reloads; typing in the search box filters the list locally.
  - Links come from the sheet's public `htmlview/sheet?headers=false&gid=...` page (one per tab; tabs listed by the
    `htmlview` page), which keeps cell hyperlinks; the CSV export drops them and the html/xlsx exports and `pubhtml`
    need a sign-in. Sections are the big (16pt+) cells; a row of plain cells under a section is its column headings.
  - Cached for a day in `<persistent data>/chart_downloads/packs_sheet.json`; an older copy is used (and labelled) if
    the sheet can't be fetched. If nothing can be read, the panel says so and offers **Open Sheet in Browser**.
- **Politeness** (both sources): one search and one download at a time, `User-Agent: YARG-QoL-Fork`, at most two
  retries with backoff for timeouts/429/5xx.
- Code: `IChartSource` gained `Website`, `TextFields`, `Sorts` and `GetQueryNotes`; RhythmVerse is a second
  implementation (`RhythmVerseChartSource`, `RhythmVerseProtocol`, `RhythmVerseLinks`). Shared HTTP code moved to
  `ChartHttp`, and installing (move/extract) to `ChartInstaller`. The queue takes charts from any source
  (`RemoteChart.Source`). Packs are a separate provider (`PackSheetSource`, `PackSheetParser`, `ChartPacksPanel`).

### qol/pitch-practice (based on qol/vocal-lane-view)

**Pitch practice mode: sing target pitches and learn to stay inside the scoring band.** Main menu > **Pitch Practice**
(right under Practice). Everything is built in code as an overlay canvas, so no scene or prefab changed; the menu entry
is a runtime clone of the Practice button.

- **Setup:** singer (any active profile with a bound microphone), difficulty Easy/Medium/Hard/Expert (the band shown
  next to it is that profile's engine preset, built with `VocalsPreset.Create`, so Casual/Precision/custom presets
  count), exercise, hold time (default 1.0 s), reference tone on/off. Choices are remembered until the game closes.
  - **Random Notes:** 8/12/16/24 notes from Low (G2–G3), Mid (C3–E4), High (A3–C5) or Wide (G2–C5), never the same
    note twice in a row.
  - **Scale Walk:** the major scale up and back down from a root note (E2–C5).
  - **Intervals:** root and root + interval (minor 2nd to octave), alternating.
- **Practice screen:** a vertical lane showing the target ±7 semitones. The target is drawn like `qol/vocal-pitch-band`
  draws notes: dim outer band ±`PitchWindow`, solid stripe ±`PitchWindowPerfect`, harmony-1 colour. Pitch labels come
  from the lane-view helpers (`VocalTrack.GetPitchLabelLevel` / `GetPitchLabelText`). The sung pitch is a needle plus a
  3-second trail, **folded into the target's octave** exactly as the engine ignores octaves
  (`min(mod(sang-target,12), mod(target-sang,12))`), coloured green (full credit), yellow (partial) or red (out).
  A readout shows cents off ("+23¢") and the zone, with the partial credit percentage.
- **Clearing a note:** each mic update (40 ms) adds `credit × 40 ms` to the note's hold time, where credit is the
  engine's: 1 inside the perfect window, a linear ramp to 0 at the window edge, 0 outside. The time is cumulative per
  note (drifting out pauses it, it doesn't reset). Reaching the hold time clears the note and the next one starts.
- **Reference tone:** a 1 s soft synth tone (fundamental plus a little 2nd/3rd harmonic) before each note, synthesized
  into an in-memory WAV and played through `GlobalAudioHandler.LoadCustomFile`, the calibrator's path (Unity audio is
  disabled in this project). The mic is ignored while it plays and for 0.3 s after, so the speaker can't score.
  Yellow replays it, Blue skips the note, Red ends the session.
- **Summary:** notes cleared / total, skipped, average pitch error in cents (all voiced frames while singing),
  time in full credit, partial credit and out of band, session length. Green practises again with the same settings,
  Red goes back to setup; Red on setup returns to the main menu.
- **Mic:** the profile's bound `MicDevice` through `MicInputContext` (the class `VocalsPlayer` uses), so the pitch
  detector, mic sensitivity setting and monitoring are the same as in a song. Leaving the practice screen stops the
  device's pitch output and clears its queue; the device itself stays bound to the profile.

Known limits:
- Players with a mic must already be signed in (active profiles). There is no device picker in this screen.
- The overlay uses TextMeshPro's default font (Liberation Sans), not the menu font.
- No microphone latency compensation: the trail shows the pitch when its frame arrives.

Files: `Assets/Script/Menu/PitchPractice/PitchPracticeMenu.cs` (new: screens, navigation, mic and scoring loop),
`PitchPracticeLane.cs` (new: the lane), `PitchPracticeExercise.cs` (new: targets and the engine's credit rule),
`PitchPracticeTone.cs` (new: reference tone), `Assets/Script/Menu/Main/MainMenu.cs` (menu entry),
`Menu/Navigation/NavigatableButton.cs` (`ReplaceOnClickEvent`), `Menu/Navigation/NavigationGroup.cs`
(`InsertNavigatableAfter`), `en-US.json`.

### qol/vocal-lane-view (based on qol/vocal-pitch-band)

**Bigger vocal notes: lane height, pitch zoom and pitch labels, with a live preview.** All new settings are in
**Settings > Graphics > Gameplay**, below "Show Pitch Window on Vocal Notes". Their defaults reproduce stock exactly.

- **Vocal Lane Height** (1.0–2.0, default 1.0). Makes the lane taller. It is a *vertical-only* stretch of the vocal
  camera's view, so the scroll speed and the look-ahead time are unchanged. Lyrics and pitch labels are counter-scaled,
  so they keep their size. The vocal HUD under the lane moves down with it. The lane is capped at runtime: with other
  instruments' highways on screen, the lane plus its HUD must end above the middle of the screen (highways use the bottom
  55%), which allows about 1.5 on 16:9. With vocals only, the limit is 85% of the screen, so 2.0 always fits.
- **Vocal Pitch Zoom** (1.0–3.0, default 1.0). Divides the *minimum* visible span (stock: 20 semitones plus 10% padding)
  by the zoom. The span never shrinks past the notes of the current range, so notes can't leave the lane. This mirrors
  how stock already guarantees fit, so zoom 1 is the stock formula unchanged (`VocalTrack.GetViewRange`).
- **Vocal Zoom Follows Phrases** (default off). Many charts have no range shifts, so their single range covers the whole
  song and zoom has little room. With this on, the chart's range shifts are replaced by one shift in the gap before each
  phrase (merged if phrases are under 1 s apart). Each range covers every pitched note that can be on screen until the next
  shift, including the look-ahead, so incoming notes are never clamped at the edge. Shifts take at most 0.5 s.
- **Show Pitch Labels on Vocal Lane** (default off). Note names along the left screen edge of the lane, following the
  view as it shifts and zooms. Only natural notes are labelled, and C carries its octave (C4 = MIDI 60, middle C). The
  densest set that doesn't overlap is chosen: every natural, then C/E/G, then C/G, then C. At the stock size this is
  C/E/G; zoom or lane height adds the rest. The labels use the lyric font and material, white at 55% alpha.
- **Live preview:** the Graphics tab's preview now shows a scaled-down vocal lane across the top of the highway preview,
  where it sits in game. It is a UI mock (`Settings/Preview/VocalLanePreview.cs`), but it uses `VocalTrack`'s constants and
  formulas for the view range, semitone height, pitch window band (the selected engine preset, Expert) and label choice.
  It redraws on every setting change, so it follows the sliders as you drag them.

Known limits:
- The lane-height stretch also makes the other vocal-track art taller: the pitch arrow, talkies, percussion notes,
  phrase lines and the countdown. Lyrics and labels are the only things counter-scaled.
- At a high zoom, a note at the very edge of the range can have its pitch-window band (from `qol/vocal-pitch-band`) poke
  slightly past the lane edge on Easy/Medium. The note itself always fits.
- The preview does not apply the runtime height cap, because the cap depends on which players are in the song.

Files: `Assets/Script/Gameplay/Player/Vocals/VocalTrack.cs` (zoomed `GetViewRange`, lane height),
`VocalTrack.LaneView.cs` (new: phrase-following ranges, pitch labels), `VocalLyricContainer.cs` (lyric counter-scale),
`Assets/Script/Gameplay/HUD/TrackViewManager.cs` (taller vocal image plus cap),
`Assets/Script/Gameplay/Visuals/HighwayCameraRendering.cs` (vertical-only stretch),
`Assets/Script/Settings/Preview/VocalLanePreview.cs` and `Settings/Metadata/PreviewBuilders/VocalLanePreviewBuilder.cs`
(new: preview), `SettingsManager*.cs`, `en-US.json`.

### qol/chart-downloads (based on qol/vocal-pitch-band)

**Search and download community charts in game, from a dedicated full-screen Downloads menu** (no audio previews).
Charts come from the Encore index (enchor.us), the same one the open-source downloader Bridge uses.

- **Where:** Main menu, **Blue / key 4 "Download Songs"** in the help bar (also clickable). In the music library:
  **More Options (Orange) > Download Songs...**. Both open the same menu.
- **Layout:** search bar on top; a filter row under it; results on the left (name, artist, charter, length and the
  `IN LIBRARY` / `OTHER CHART IN LIBRARY` mark, plus inline download status/progress and a Download/Cancel button);
  details on the right (album art, album, year, genre, charter, length, video background yes/no, difficulty per part
  from Encore's `diff_*`), the destination folder with *Change Folder*, a big Download button, and the download queue.
- **Search:** type and press Enter (or *Search*); an empty search lists the newest charts. Results load 25 at a time
  with infinite scroll (mouse wheel, or moving down near the end of the list).
- **Filters** (cycle with Left/Right or click / right-click; a search runs 0.6 s after the last change):
  *Instrument* (Any/Guitar/Bass/Drums/Keys), *Min* and *Max Difficulty* (0-6), *Length* (under 3, 3-5, 5-8, over 8,
  under 10 min) and *Search In* (Everything/Song/Artist/Charter). Encore's quick search ignores difficulty and
  length, so those filters use Encore's advanced search, which has no free-text field: with text, pick Song/Artist/
  Charter in *Search In* for them to apply (the status line says so otherwise).
- **Navigation:** keyboard, controller and mouse, with the help bar. Results: Green = Download, Red = Back,
  Yellow = Search box, Blue = Filters, Orange = Change Folder, Select = Cancel Download, Up/Down = move. Filters:
  Green/Right = next value, Left = previous, Blue = the queue, Red = back to results. Queue: Green = Remove (on the
  switch: Change), Up/Down = move, Blue/Red = back to results. While typing, menu keys are disabled.
- **Already in library:** marked `IN LIBRARY` (same artist + song + charter) or `OTHER CHART IN LIBRARY` (same artist
  + song). This is a name match: YARG's song hash is a SHA-1 of the notes file and Encore's `md5` is a different 16-byte
  hash (it isn't even the MD5 of the .sng), so hashes can't be compared. Case, accents, punctuation and rich text
  are ignored. Marks update as downloads finish.
- **Folder:** shown next to the Download button. Defaults to the last-used folder (`LastChartDownloadFolder`), else
  the first song folder. *Change Folder* (Orange) lists your song folders and *Browse...* (YARG's folder browser); a
  folder outside your song folders is flagged. With no folder yet, Download asks for one first.
- **Download queue:** downloads run one at a time in order; each can be cancelled from its row, the details panel, the
  queue list or with Select. What leaving the menu does: *Run While You Play* under qol/supplement-charts. The `.sng`
  is downloaded to `<name>.sng.part`, checked (HTTP 200, Content-Length matches, `SNGPKG` header), then moved to
  `Artist - Name (Charter).sng`. If that file exists you're asked before it's replaced. Charts with a video background
  are fetched as `_novideo`.
- **Library refresh:** once the menu is left and no download is running, YARG runs the normal full song scan (from the
  main menu; from the music library, the library refresh). The scan reuses cached entries, so only new files are parsed.
- **Politeness:** plain `User-Agent: YARG-QoL-Fork`, `source: "api"` (we never claim to be Bridge or the website).
  One search at a time (a new one cancels the old), one download at a time, album art only for a selection that
  has rested 0.35 s (cached), nothing prefetched, and retries limited to 2 (2 s and 4 s backoff).
- **Sources are pluggable:** `IChartSource` (`SearchAsync` / `DownloadAsync` / `GetAlbumArtAsync`) with one
  implementation, `EncoreChartSource`.

Files: `Assets/Script/Downloads/*` (source interface, Encore protocol/client, download queue, naming, library index),
`Assets/Script/Menu/Downloads/*` (the menu, built in code on a host registered with `MenuManager`, so no prefab or
scene changes), `MenuManager.cs` (`Downloads` menu + `RegisterMenu`), `MenuObject.cs` (`Initialize`),
`Menu/Main/MainMenu.cs` and `Menu/MusicLibrary/PopupMenu.cs` (entries), `Menu/Common/Dialogs/ListDialog.cs`
(navigatable list buttons and scroll-follow, used by the folder picker), small hooks in `Dialog.cs` and
`NavigatableBehaviour.cs`, `SettingsManager.Settings.cs` and `en-US.json`.

### qol/vocal-pitch-band (based on v0.15.0)

**Vocal notes drawn as the true pitch hit window.** Stock YARG draws every vocal note 1.5 semitones thick, no matter
how far off-pitch you can sing and still score. With this change each note shows the engine's actual window for the
player's difficulty and engine preset (read live from `VocalsEngineParameters`, so Casual/Precision/custom presets
are respected):

- **Dim outer band:** ±`PitchWindow` semitones, where credit is nonzero.
  Defaults are Easy 1.7, Medium 1.4, Hard 1.1, Expert 0.8.
- **Solid inner stripe:** ±`PitchWindowPerfect` (= `PitchWindow × PerfectPitchPercent`, 0.6 by default), where credit is full.
- Slides (`+` notes) ramp exactly as before. The band follows the same line, matching `VocalNote.PitchAtSongTime`.
- **Harmonies:** each part uses the window of the player singing that part. If two players sing the same part, the
  narrowest window is drawn, so landing inside the band scores for both. If nobody sings a part, the narrowest window
  of all vocal players is drawn.
- **Beginner** (window 6.0) lets every pitch score, because the engine's pitch distance ignores octaves and never
  exceeds 6 semitones. A band would be meaningless there, so the stock note is drawn.
- Setting: **Settings > Gameplay > "Show Pitch Window on Vocal Notes"** (default ON). Turning it off restores the stock look.

Known limits:
- The note shader (`VocalsColorFade.shadergraph`) takes alpha only from its screen-edge fade and ignores the colour's
  alpha. So the outer band is a *dimmed* colour (40% brightness) rather than truly translucent. Real translucency
  needs the shader graph's Alpha multiplied by `_BaseColor.a`, which is a small edit to make in Unity's Shader Graph editor.
- A LineRenderer's width is perpendicular to each segment, so on steep slide ramps the band is slightly taller than
  ±window vertically.
- On Expert with default settings the stock look was already close to the real window (1.5 vs 1.6 semitones outer,
  0.94 vs 0.96 inner). The difference is largest on Easy/Medium/Hard and with custom presets.

Files: `Assets/Script/Gameplay/Player/Vocals/VocalTrack.cs` (`SemitoneHeight`, `TryGetPitchWindow`),
`Assets/Script/Gameplay/Visuals/VocalElements/VocalNoteElement.cs` (band widths and colours),
`Assets/Script/Settings/SettingsManager*.cs` and `Assets/StreamingAssets/lang/en-US.json` (toggle).
