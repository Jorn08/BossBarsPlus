# <img src="Icon.png" width="56" alt=""> Boss Bars+

Boss Bars+ is a Bloons TD 6 (BTD6) mod that lets you track several bosses at once. Each boss gets its own health bar with the game's original portrait, skull markers, shields, and animations.

![The blue button expands two additional boss health bars and collapses them again](docs/boss-bars.gif)

## How to use Boss Bars+

In BTD Mod Helper's mod settings, select **Boss Bars+** and adjust **Boss Bar Size** (50–125%). Try 75% to fit more bars on screen. Set it to 100% to restore the original size.

Use **Boss Bar Opacity** to make all bars more transparent. At 100% (default) the bars are fully opaque. At 0% the bars disappear. The blue button and scrollbar stay visible at their normal opacity.

When multiple bosses are on the map, click the **blue button** to expand the grid. Click it again to collapse the grid to one bar.

Use **Boss Bar Sorting** to choose which boss appears first.

| Option | First boss shown |
| --- | --- |
| Spawn Order (default) | Oldest active boss, using the lowest object ID |
| Track Progress | Furthest along its own path by percentage |
| Lowest HP First | Fewest remaining hit points |
| Highest HP First | Most remaining hit points |

The order updates every 0.2 seconds. Ties use spawn order. The first boss stays visible when collapsed or scrolling. When BTD6 shows a boss timer, it follows that first boss in both views. During an overtake, other bars fade as they cross the leader so its timer keeps the selected opacity.

At 75% size or smaller, the grid uses two columns when there's room. Read each row from left to right, starting at the top.

Position changes take 0.22 seconds. During an overtake the bar moving back briefly fades to keep the advancing bar readable. Prepared bars pause their updates while hidden and appear immediately when you open the grid. If bosses die as you open it, replacement bars join as they become ready. You can still scroll while bars are loading.

If a BTD6 update changes how the game loads its boss UI and Boss Bars+ cannot identify its own requests, it disables extra bars and the blue button for that match. The original bar remains available. Check the MelonLoader log for a menu loader warning.

## Installation

Follow the [BTD Mod Helper installation guide](https://gurrenm3.github.io/BTD-Mod-Helper/wiki/Install-Guide) to set up MelonLoader and BTD Mod Helper. Launch BTD6 and check that the **Mods** button appears on the main menu. Choose one of the installation methods below.

### Mod Browser

1. Open **Mods** and select **Mod Browser**.
2. Search for [Boss Bars+](https://gurrenm3.github.io/BTD-Mod-Helper/mod-browser?selected-mod=Jorn08%2FBossBarsPlus&unverified=true) by **Jorn08**. If it doesn't appear, enable **Show Unverified Mod Browser Content** in BTD Mod Helper's settings and refresh the list.
3. Download the mod and restart BTD6.

### Manual installation

1. Close BTD6 and [download BossBarsPlus.dll](https://github.com/Jorn08/BossBarsPlus/releases/latest/download/BossBarsPlus.dll) from the [latest release](https://github.com/Jorn08/BossBarsPlus/releases/latest).
2. Open the `Mods` folder inside your BTD6 installation. It's the folder that contains `Btd6ModHelper.dll`. If you installed an earlier version of Boss Bars+ under a different filename, remove that copy first.
3. Copy `BossBarsPlus.dll` into `Mods` and start BTD6.

## Build from source

Skip this section if you already have `BossBarsPlus.dll`.

The build uses files from your local game installation. Launch BTD6 once with MelonLoader and BTD Mod Helper installed to generate those files, then close the game. Install a [.NET SDK](https://dotnet.microsoft.com/download) that can build projects targeting `net6.0`.

Clone this repository or download and extract its source code. Open PowerShell in the folder containing `BossBarsPlus.csproj` and run the command that matches your installation.

**Default Steam folder on Windows**

```powershell
dotnet build -c Release
```

**Other installation folders**

Replace the example path with the folder containing `BloonsTD6.exe`.

```powershell
dotnet build -c Release '-p:BloonsTD6=D:\SteamLibrary\steamapps\common\BloonsTD6'
```

The build creates `bin/Release/net6.0/BossBarsPlus.dll`. Follow steps 2 and 3 under [Manual installation](#manual-installation) to try it in the game.

<details>
<summary>Developer builds with diagnostics</summary>

Release builds always exclude the diagnostics setting, detailed logging and timing code. A saved value from a development build has no effect on a release. To include diagnostics, explicitly enable them in a Debug build.

```powershell
dotnet build -c Debug -p:BossBarDiagnostics=true
```

Install `bin/Debug/net6.0/BossBarsPlus.dll` for local testing.

In this build, **Boss Bar Diagnostics** is off by default. To troubleshoot a missing button or overlapping bars, turn it on in Mod Helper, spawn three bosses, open the grid, close it, then reopen it. Search `MelonLoader/Latest.log` for `[BB+]` before launching the game again. You can turn logging off in Mod Helper.

With diagnostics enabled, look for a `click` summary on the next frame. `appliedFrame` identifies the frame that applied the change. `wasReady` and `ready` describe the page before and after the click. `displayed` counts extra bars. Detailed layout snapshots sample up to three extras to limit renderer queries.

- `timerOwner` identifies the first displayed boss, whose native timer is allowed to show. The game decides whether a timer is active. `anchor` identifies the boss supplying the layout origin.
- `scan` describes the sorting refresh. A click can defer a scheduled refresh by one frame. A lost primary, lost pinned leader or sort change triggers an immediate refresh. `discovery=True` means the refresh also scanned all bloons. The mod can re-rank known bosses immediately and postpone discovery by one frame. A promotion that uses this path logs `discoveryDeferred=True`.
- `retiring` counts hidden bars awaiting disposal after a page change. The mod releases up to four prepared bars per frame and can reuse them if you scroll back. Ending a match clears the entire cache immediately.
- `hudMs` measures the mod's HUD work. The breakdown covers checks, scanning and sorting, finding the game UI, primary setup, measurement, page preparation, resuming, layout, parking and placement. `resumed` counts every attempt to resume a parked bar, including promotion and HP track recovery. `resumeMs` includes the synchronous native updates and excludes that time from the surrounding phases.
- `nextDeltaMs` is Unity's frame interval, which includes other game work. The phase timings describe CPU work in the HUD callback and cannot establish the total time from input to display.

Other layout changes can produce detailed snapshots. The `sort mode` entry lists visible boss IDs in display order, with path percentages or current HP when applicable. The anchor supplies the layout origin and can differ from the leader. Compare `applied` immediately after layout with `before` on later frames, before the next layout pass. Coordinates are in the controls' canvas. Cell 0 is the first visible slot and -1 indicates a hidden bar. Compare `requested` with the group's alpha and the HP image's `inheritedAlpha`. A `visibility-changed` entry records the first unexpected change for that UI instance.

</details>

## Testing

The automated tests cover boss discovery, native UI ownership, sorting, paging, animation, visibility, diagnostic limits, and delayed or cancelled loads. You can run them from the project folder with the .NET SDK alone, even without BTD6 installed.

The expansion regression runs the mod's click handler, native bar loading and layout code with simulated Unity objects. It checks a nine-boss grid at 60% size and 70% opacity, including clicks during loading, repeated toggles, and the next-boss countdown. A 40-boss scenario checks both directions of the toggle when a replacement first becomes usable, including scan timing and the number of visible bars. The tests also check that the measured phases add up and that changing the sort order on collapse immediately shows the correct leader. Additional scenarios scroll to the last page, change the sort order with the original bar off screen, lose an HP image, promote a parked survivor and cancel pending loads.

The tests sample inherited timer opacity throughout an overtake, check the first frame after a hidden bar's opacity is reset and exercise control positioning at different canvas sizes and scales. The simulated handles record requests for release. Actual Addressables cleanup, Harmony patches, rendering and input still require in-game verification.

```powershell
dotnet run --project tests/BossBarAttachmentRetry.Tests.csproj -c Release
dotnet run --project tests/BossBarAttachmentRetry.Tests.csproj -c Debug -p:BossBarDiagnostics=true
```

<details>
<summary>In-game checks for contributors</summary>

The game's boss interface can change between BTD6 versions. Build against the installation you plan to test.

- **Scrolling and collapsing.** Spawn more bosses than fit on screen. Scroll in both directions, then collapse and reopen the list. Cached rows should be invisible and ignore clicks while collapsed. Reopening should show the current bosses.
- **Sorting and promotion.** In solo Sandbox, spawn Bloonarius, Vortex and Lych. Switch between Lowest HP First and Highest HP First. Verify the leader against the displayed HP values with the grid open and closed. Defeat the first boss spawned while the grid is open. The next leader should appear once and the other bars should remain visible. Repeat with enough bosses to scroll to the last page.
- **Delayed loading.** In a debug session, make the first attempt to load a bar return no usable `BossUI`. Keep the boss alive and check that a later attempt restores the bar. If it's the fallback main bar, the blue button should return too. Restart while a bar is loading and verify that the previous match's bars never reappear.
- **Overtakes and healing.** Let a boss heal as it drops behind another in the sort order. Check that the heal animation plays once when its bar reappears. Collapse and reopen the grid to check that old heals do not replay.

</details>

## Releasing a new version

GitHub Actions runs the tests and builds the mod on pull requests and pushes to `main`. To publish an update, set the same new version (`X.Y.Z`) in `BossBarsPlus.csproj` and `ModHelperData.cs`. After the checks pass on `main`, the workflow creates a GitHub release with that version as its tag and attaches `BossBarsPlus.dll`. Existing releases stay unchanged.

## License

Boss Bars+ is available under the [MIT License](LICENSE).
