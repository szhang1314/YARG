# YARG QoL fork

Personal fork of [YARC-Official/YARG](https://github.com/YARC-Official/YARG) carrying small quality-of-life changes.

- Fork: https://github.com/szhang1314/YARG
- Remotes: `origin` = this fork, `upstream` = YARC-Official/YARG
- Base: tag **`v0.15.0`**, the latest stable release, which matches the installed game (its log reports `YARG v0.15`).
  Upstream's README suggests cloning `dev` for development. `dev` has newer features, but it can also have
  unreleased engine/scoring changes and breakage. This fork tracks releases so it plays like the installed game.
  Rebase onto a newer release tag when one ships (see below).
- Each change lives on its own `qol/<name>` branch cut from the release tag. The fork's `master` is left as upstream's.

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
git checkout qol/vocal-pitch-band     # or whichever qol branch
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
  Green/Right = next value, Left = previous, Blue/Red = back to results. While typing, menu keys are disabled.
- **Already in library:** marked `IN LIBRARY` (same artist + song + charter) or `OTHER CHART IN LIBRARY` (same artist
  + song). This is a name match: YARG's song hash is a SHA-1 of the notes file and Encore's `md5` is a different 16-byte
  hash (it isn't even the MD5 of the .sng), so hashes can't be compared. Case, accents, punctuation and rich text
  are ignored. Marks update as downloads finish.
- **Folder:** shown next to the Download button. Defaults to the last-used folder (`LastChartDownloadFolder`), else
  the first song folder. *Change Folder* (Orange) lists your song folders and *Browse...* (YARG's folder browser); a
  folder outside your song folders is flagged. With no folder yet, Download asks for one first.
- **Download queue:** downloads run one at a time in order; each can be cancelled from its row, the details panel, the
  queue panel or with Select. The `.sng` is downloaded to `<name>.sng.part`, checked (HTTP 200, Content-Length
  matches, `SNGPKG` header), then moved to `Artist - Name (Charter).sng`. If that file exists you're asked before it's
  replaced. Charts with a video background are fetched as `_novideo`. Leaving with downloads pending asks first.
- **Library refresh:** when you leave the menu after at least one download, YARG runs the normal full song scan
  (from the main menu; from the music library, the library refresh). The scan reuses cached entries, so only new
  files are parsed.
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
