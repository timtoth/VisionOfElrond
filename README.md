# Vision of Elrond

An in-game tracking overlay for the Steam version of **Journeys in Middle-earth**. It is a
[BepInEx](https://github.com/BepInEx/BepInEx) plugin that draws a small panel over the game showing
live scenario state, on both the tile map and battle maps.

It only reads game state. It doesn't change game files, assets, or your saves.

## What it shows

- Adventure name, and whether you're on a battle map
- **Round 0 setup checklist** at the start of each adventure: role cards, deck building, re-adding
  each hero's titles (listed by name), item cards, shuffling, and placing the starting board. Tick
  items off or press "Setup done"; the checklist resets for each new adventure
- Round and phase (hero / shadow)
- Threat (current / max), darkness, and the thresholds of upcoming threat events
- Heroes with their earned titles and role, e.g. "Aragorn, the Unfallen (Captain)", plus corruption,
  defeated status, last stand difficulty, and a last stand alert
- Enemies in play: units remaining, HP, armor, sorcery, elite and exhausted status. The section
  appears once the first enemy shows up, so adventures without enemies never show it
- Discovered tokens (search, threat, explore, person): what each one showed the last time it was
  clicked, with its options, or "not explored yet". **Find** moves the camera to the token. This
  only covers tokens clicked during the current game session, and never reveals a token before
  you've clicked it

**Hover tooltips** work even while the panel is hidden. They borrow the game's own popup frame, font
and text colour at runtime (nothing is copied), and follow the panel's A-/A+ text size. Game icons
draw as icons where the game's font has them and as words (e.g. "test **Wit**; 3") elsewhere. Set
`[Tooltips] GameStyle = false` for the panel's plain style.

- Hover a terrain piece (bush, boulder, fence...) to see the game's rule text for it and any
  interaction it offers.

- Hover a search, threat, explore or person token on the map to see the prompt and options it
  showed when last clicked. For tokens nobody has clicked yet, it previews the prompt and options a
  click would show (only that first prompt, never outcomes). Set `[Tooltips] PreviewTokens = false`
  to only see what you've already clicked.
- Hover an enemy in the enemy bar at the bottom of the screen to see its units, HP, armor, sorcery
  and status.
- Turn tooltips off with `[Tooltips] Enabled = false`.

Clicks on the panel don't pass through to the game underneath. **A-** / **A+** at the bottom of the
panel change the text size; the panel widens to match and remembers the size.

## Install

1. Download **BepInEx 5.4.x for Windows x86** (`BepInEx_win_x86_5.4.*.zip`) from the
   [BepInEx releases](https://github.com/BepInEx/BepInEx/releases). The game is 32-bit, so the x86
   build is required.
2. Extract it into the game folder, next to `JiME.exe`. By default that is
   `C:\Program Files (x86)\Steam\steamapps\common\Journeys in Middle-earth`.
3. Launch the game once so BepInEx creates its folders, then quit.
4. Copy `JiMEOverlay.dll` into `BepInEx\plugins\JiMEOverlay\`.

## Use

- **F8** shows or hides the panel.
- Drag the panel by its title bar; the position is remembered.
- Settings (toggle key, visible on launch, position, extra setup checklist items) are in
  `BepInEx\config\com.timto.jimeoverlay.cfg`. Add your own checklist steps under `[Setup]`
  `ExtraItems`, separated by `|`.
- If something isn't showing, check `BepInEx\LogOutput.log`.

## Prompt rules

The plugin can add text before or after the game's message popups. Built-in rule: with Aragorn in
the party, a rally phase popup that says "reset your deck and scout 2" gets this extra line: "Heroes
adjacent to Aragorn: **Scout +1** (scout 3)." (Terrain rule text used to be added to the terrain
placement popup; it made those popups too long, so it moved to hover tooltips in 0.9.)

Only the text on screen changes; game rules and saves are not affected.

Two files in `BepInEx\config\JiMEOverlay\` drive this:

- **`prompts.json`**: every text the game has loaded, by localization key, in your game's language.
  The plugin writes it while the game runs and adds new keys as the game loads more text. Use it to
  find the key or exact wording of a prompt. Don't edit it; it gets overwritten.
- **`prompt-rules.json`**: your rules. Edit it any time, even while the game is running; changes
  apply to the next popup. If the file has a mistake, the previous rules stay in effect and
  `BepInEx\LogOutput.log` says what's wrong.

Each rule looks like this:

```json
{
  "id": "aragorn-rally-scout",
  "description": "Aragorn: in the rally phase, heroes adjacent to him scout 1 more than the app says.",
  "enabled": true,
  "when": {
    "heroesInParty": ["Aragorn"],
    "textMatches": "\\breset\\w* (?:your|their|his|her) decks?\\b[\\s\\S]{0,80}?\\bscouts? (\\d+)"
  },
  "append": "Heroes adjacent to Aragorn: [b]Scout +1[/b] (scout {1+1})."
}
```

A rule applies when every condition under `when` holds; leave a condition out to skip it:

- **`heroesInParty`**: any of these heroes is in the party (name contains, ignoring case).
- **`keys`**: the popup uses any of these localization keys from `prompts.json`; `*` is a wildcard,
  e.g. `"UI_RALLY_*"`. This is the most reliable way to target one specific prompt.
- **`textMatches`**: a .NET regex matched against the popup text with formatting tags removed,
  ignoring case. Backslashes are doubled in JSON.
- **`battleMap`**: `true` for battle maps only, `false` for tile maps only.

Rules can only add text; there is no way to replace or remove the game's own wording, and the plugin
refuses to show any result that doesn't contain the original prompt unchanged. `append` adds text
after the popup text, `prepend` before it, separated by a blank line. `[b]bold[/b]`
and `[i]italic[/i]` work. Placeholders: `{1}` inserts what `textMatches`' first `( )` group matched,
`{1+1}` adds 1 to it as a number (`{1-1}` subtracts), `{hero}` is the matched hero's name, and
`{key:SOME_KEY}` inserts the game's own text for a key from `prompts.json`, icons included. Set
`"enabled": false` at the top of the file to turn all rules off.

Built-in rules ship inside the plugin (`default-prompt-rules.json` in this repo). When an update adds
new built-ins, they're added to your file once; a built-in you delete stays deleted, and your edits
are kept. An update can also retire built-ins (listed under `retiredRuleIds`), which removes them
from your file once.

Rules from the 0.5.x `[Reminders]` config section are moved into `prompt-rules.json` automatically
the first time 0.6 runs.

## Build from source

Requires the .NET SDK (any recent version) and the game installed, since the project references the
game's assemblies.

```
dotnet build JiMEOverlay.csproj -c Release
```

The build copies the plugin straight into the game's `BepInEx\plugins\JiMEOverlay` folder. If your
game is installed somewhere else, change `GameDir` in `JiMEOverlay.csproj`. The game only picks up a
new build on restart.

## Crash on exit (Clean Exit plugin)

With BepInEx installed, JiME crashes on about two closes in three, after it has finished quitting: Unity
writes a crash report and Windows logs an APPCRASH (in `mono-2.0-bdwgc.dll` or `ntdll.dll`). It happens
with BepInEx and no plugins at all, and never with the unmodded game, so it's BepInEx with this Unity
version, not the overlay. Saves aren't affected: the game saves before it gets that far.

`cleanexit\` is a tiny separate plugin that fixes it. Once the game and Unity have run every scripted
quit step (the game's own quit handlers, scene teardown, `PlayerPrefs`), it ends the process with exit
code 0, skipping the native teardown where the crash happens. In testing, closes went from mostly
crashing to 0 crashes in 7. Install it with
`dotnet build cleanexit\JiMECleanExit.csproj -c Release -p:Deploy=true`; turn it off with
`[General] Enabled = false` in `BepInEx\config\com.timto.jimecleanexit.cfg`.

## Uninstall

Delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `changelog.txt` and the `BepInEx`
folder from the game folder, or run **Verify integrity of game files** in Steam.

## Disclaimer

Fan-made and unofficial. Not affiliated with or endorsed by Fantasy Flight Games or Asmodee. No game
code, text or assets are included in this repository; `prompts.json` is generated on your own machine
from your copy of the game and should not be shared.
