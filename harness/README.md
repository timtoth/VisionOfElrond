# JiME Test Harness

A separate BepInEx plugin that lets a test client (a person, a script, or an AI agent such as Claude)
read Journeys in Middle-earth's state and drive the game, so the overlay's features and look can be
tested quickly and repeatably. It works whether the JiME Overlay plugin is enabled or not.

**It changes the game when you tell it to.** Pressing popup buttons and clicking tokens play the game
exactly as clicks would, and the mouse commands move your real mouse. Use it on a test save, not a
campaign you care about.

## How it works

- The plugin runs a small JSON API on `http://127.0.0.1:8317/`. It only listens on this computer, and
  every request needs a token that's newly generated each launch and written to
  `BepInEx\harness\token.txt`.
- `jime.ps1` in this folder wraps the API. Every command prints JSON.
- Screen positions are game-window pixels from the top-left, the same space as screenshots, so a
  token's position from `state` can be passed straight to `move` or used as a screenshot region.
- Screenshots are saved to `BepInEx\harness\screenshots\` and include everything on screen that frame:
  the game, its popups, and the overlay's panel and tooltips.

## Setup

With the game closed:

```
.\harness\jime.ps1 install harness
.\harness\jime.ps1 start
```

`start` launches the game through Steam and waits until the harness answers. The overlay can be
switched on or off for the next launch with `.\harness\jime.ps1 plugin overlay on` (or `off`).
`install overlay` rebuilds the overlay into the game while keeping its on/off state.
`install cleanexit` installs the Clean Exit plugin (see the main README), which stops the game
crashing on close with BepInEx; `plugin cleanexit off` lets you compare without it.

## Commands

| Command | What it does |
|---|---|
| `status` | Scene, whether an adventure is loaded, whether a popup is open, loaded plugins, screen size |
| `state [-All]` | Adventure, round, phase, threat, heroes, enemies (with enemy-bar icon boxes), map nodes (with ids and screen points; `-All` includes hidden ones), open popup |
| `popup` | The open popup's text, buttons and screen box (`open: false` if none) |
| `buttons [-Contains text]` | Every visible menu/UI button (title screen, load game, settings, hero select...) with index, label and screen box |
| `ui <index or label> [-Real]` | Press any visible UI button by label or object name, e.g. `ui Load Game` or `ui Sprite_Options`; exact label, then exact name, then label substring. `-Real` clicks it with the real mouse, for controls that ignore NGUI's click message (e.g. the options gear). Delete/reset buttons are refused without `-Force` (also for `press` on a delete/reset-adventure popup) |
| `press <index or label>` | Press a popup button, exactly like a click |
| `click <nodeId>` | Click a map token or terrain piece |
| `raw GET "/node/script?id=<nodeId>"` | A token's script, read-only: states, actions with message text, transitions (useful when a tooltip preview looks wrong) |
| `focus <nodeId>` | Centre the camera on a node |
| `hover <nodeId>` / `hover-enemy <enemyId>` | Move the real mouse over a node or an enemy icon |
| `move <x> <y>` / `mouse` | Move the real mouse / read where the game sees it |
| `clickat [<x> <y>]` | A real left click at a game-window point, or where the mouse is |
| `shot [-Name n] [-Region r] [-Scale s] [-Padding p]` | Screenshot. Regions: `popup`, `tooltip` (overlay's), `panel` (overlay's), or `'x,y,width,height'` |
| `overlay` | The overlay's panel and tooltip: visible, text, what's hovered, on-screen boxes |
| `log [-After seq] [-Contains text]` | Recent log lines from every plugin and Unity, numbered; pass the last number back as `-After` |
| `start` / `quit` | Launch through Steam and wait / close the game and wait for it to exit; `quit` reports the exit code and whether Windows logged a crash (`crashed`) |
| `install [harness|overlay|cleanexit]` / `plugin <name> <on|off>` | Build a plugin into the game / turn one on or off for the next launch (game closed) |
| `raw <GET|POST> <path> [json]` | Call any endpoint; `raw GET /` lists them all |

## AI-guided testing

An agent tests a feature with the same loop a person would, but reads JSON and screenshots instead
of watching the screen:

1. **Get to the situation.** `start`, then `state` and `popup` to see where the game is. Use `buttons` and `ui` to get through menus (e.g. `ui Load Game`), then advance with
   `press` (e.g. `press Continue`) and `click` until the thing under test is on screen.
2. **Act.** For a tooltip: `hover <nodeId>`. For a prompt rule: trigger the popup and read `popup`.
3. **Check behaviour.** Compare the JSON to what's expected: `overlay` for the tooltip's text and box,
   `popup` for a prompt's text, `log -After <seq>` for warnings or the overlay's diagnostics.
4. **Check the look.** `shot -Region tooltip -Name aragorn-hover` (or `popup`, `panel`) and open the
   PNG. Cropped shots are small and quick to review; take a full `shot` for context.
5. **Iterate.** Change the overlay, `quit`, `install overlay`, `start`, and repeat steps 1-4. Naming
   shots consistently makes before/after comparisons easy.

Useful checks for the overlay's current features:

- **Terrain tooltip:** `state`, pick a node whose `terrain` is set, `hover` it, then `overlay` (text
  should be that terrain's rule text) and `shot -Region tooltip`.
- **Token tooltip:** same with a `Circle_Search` / `Circle_Threat` / `Circle_*` person node; the
  tooltip box should sit just above the token's screen point.
- **Enemy tooltip:** `hover-enemy <id>`; the tooltip should sit above that enemy's `icon` box.
- **Aragorn reminder:** with Aragorn in the party, reach a rally-phase "reset your deck ... scout N"
  popup; `popup` text should end with the Scout +1 line.

## Notes

- The API answers within a frame or two; if the game is minimised, paused by Windows, or loading a
  scene, requests can time out (HTTP 503). Retry after a moment.
- `hover`, `move`, `clickat` and `ui -Real` use your real mouse. They bring the game to the front first and refuse to run if another window is still under the cursor, so a click can never land in another app. Leave the mouse alone while a test runs. `front` brings the game forward on its own.
- Turn the harness off with `[General] Enabled = false` in `BepInEx\config\com.timto.jimetestharness.cfg`,
  or `jime.ps1 plugin harness off` with the game closed.
