# Backpack Race Fix

Stops backpack crashes in multiplayer and keeps the extra backpack slots from the XSkills "Strong Back" ability visible
and working. For Vintage Story 1.22.7 and 1.22.8.

## What it does

- Keeps the backpack window, the item count and the extra XSkills slots in agreement while bags are being reloaded.
- Redraws the backpack window when its slots change, so slots do not go missing until the next login.
- Prevents crashes when the game, a mod or the mouse reads a slot that is not there for a moment: hovering, picking up
  items, crafting and searching the inventory.
- Prevents a crash in the Hydrate or Diedrate weight check, one in the GUI while logging in or out, and one from
  Vintage Rift starting twice after a reconnect.

It never creates, moves or deletes items. XSkills, Hydrate or Diedrate and Vintage Rift are optional.

## Installation

Put the ZIP, without extracting it, in the `Mods` folder and restart. Everything it fixes happens on the player's side.
On a server it does nothing itself, but it makes the game give it to every player who joins.

`.backpackfix` in the chat shows whether all slots are in order.

## Known limit

On some computers the game's .NET runtime can drop a mod's patches after a while, and XSkills slots then vanish until
the next login. Starting the game with the environment variable `DOTNET_TieredCompilation=0` prevented that in our tests.

## Changes

### 1.2.2
- First public version with the XSkills slot repair. 1.2.0 and 1.2.1 were only used locally.
- Can be required by a server.
- One guard that does not fit another mod or game version no longer keeps the others from loading.
- Problem reports are only put together when they are written to the log. Before, a wrong slot count could cost a lot of time.
- Normal bag reloads are no longer logged.

MIT licence. Made 100% with AI.

**For the Vintage Story developers** — Anego Studios and the original game authors may [reuse any of our own code in the game](UPSTREAM-PERMISSION.md), including in commercial releases.
