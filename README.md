# <img src="Icon.png" width="56" alt=""> Boss Bars+

Boss Bars+ is a Bloons TD 6 (BTD6) mod that lets you track several bosses at once. Each boss gets its own health bar with the game's original portrait, skull markers, shields, and animations.

![The blue button expands two additional boss health bars and collapses them again](docs/boss-bars.gif)

## How to use Boss Bars+

When multiple bosses are on the map, click the **blue button** to the right of the main health bar. The other bosses' bars appear below it. Click the button again to hide them.

If the bars don't all fit on screen, drag the scrollbar to see the rest. With only one boss on the map, there are no extra bars to show.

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

## Testing

The automated tests check how the mod handles delayed or failed attempts to load a health bar. You can run them from the project folder with the .NET SDK alone, even without BTD6 installed.

```powershell
dotnet run --project tests/BossBarAttachmentRetry.Tests.csproj
```

<details>
<summary>In-game checks for contributors</summary>

The game's boss interface can change between BTD6 versions. Build against the installation you plan to test.

- **Scrolling and collapsing.** Spawn more bosses than fit on screen. Scroll in both directions, then collapse and reopen the list. Only visible rows should stay active. Collapsing the list should release all extra bars, and reopening it should show the current bosses.
- **Switching the main boss.** With at least three bosses active, expand the list. Switch the main bar from boss A to boss B while A is still alive. A should immediately appear in the list, and B should appear only in the main bar.
- **Delayed loading.** In a debug session, make the first attempt to load a bar return no usable `BossUI`. Keep the boss alive and check that a later attempt restores the bar. If it's the fallback main bar, the blue button should return too. End a match while a bar is loading and check that a late callback cannot add it to the old match.

</details>

## Releasing a new version

GitHub Actions runs the tests and builds the mod on pull requests and pushes to `main`. To publish an update, set the same new version (`X.Y.Z`) in `BossBarsPlus.csproj` and `ModHelperData.cs`. After the checks pass on `main`, the workflow creates a GitHub release with that version as its tag and attaches `BossBarsPlus.dll`. Existing releases stay unchanged.

## License

Boss Bars+ is available under the [MIT License](LICENSE).
