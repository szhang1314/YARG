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
