# Hades II Boon Overlay

A free Windows overlay that ranks offers beside the in-game cards and explains how each choice fits your build. Press **F9** to check your build plan.

![Boon choice screen with each Hera boon ranked beside its card](docs/images/boon-ranking.png)

## Getting started

- Use the Steam version of Hades II on 64-bit Windows 10 or 11 with .NET Framework 4.8.
- Set the game to English or Korean and install Windows text recognition (OCR) for that language. Korean OCR can also read English cards.
- Download [BoonOverlay.exe](https://github.com/tonnykwon/hades2-boon-overlay/releases/latest/download/BoonOverlay.exe) from [GitHub Releases](https://github.com/tonnykwon/hades2-boon-overlay/releases) and run it before or after starting the game. You don't need a mod manager, Python, or the .NET SDK.
- If you downloaded the source code, [build the EXE](#build-from-source) first.

| Control | Action |
| --- | --- |
| F8 | Show or hide the overlay |
| F9 | Open or close the build plan |
| Right-click the tray icon | Change language, open the log, manage startup, or quit |

If the overlay misses card names, choose the game's language from the tray menu. Automatic detection uses the game's language setting first, then the Windows display language. The overlay restarts itself when you change the game's language.

## Reading recommendations

Rankings use [build guides](docs/guide-sources.md), your latest save, and the offers recognized on screen. The app has dedicated plans for 15 aspects across all six weapons. Other aspects use the base plan for their weapon. The plan can lag behind until the game saves.

- **DPS** estimates the damage a boon adds against one target. A trade shows the change from your equipped boon. If the current effect is unknown, the overlay labels the new estimate as having no baseline.
- **Ω** assumes a full charge and enough Magick. For example, `Attack +20 · Ω +35 DPS` means the boon adds 20 DPS to regular attacks or 35 DPS to fully charged attacks. The two numbers are separate.
- **Cast** damage is shown per second while active or per hit for a single blast.
- **Ties** can be resolved by a difference of at least 1 DPS when both regular Attack or Special changes are known.

Estimates omit critical hits, backstabs, speed bonuses, and interactions with other boons. Some moves have irregular hit timing, including skulls, orbiting flames, and rockets. A missing estimate does not mean zero damage.

## Build plan and keepsakes

Press **F9** to see the recommended Arcana cards, boons, hammers, and keepsakes for your weapon.

![Build plan for the Black Coat shown at the Crossroads](docs/images/build-plan.png)

After you defeat a Guardian, the overlay suggests your next keepsake. The advice stays until you close the keepsake screen or enter the next room.

![Three keepsake suggestions shown beside the keepsake rack](docs/images/next-keepsake.png)

## Local data

The app reads the game window, installed game data, and save files without modifying them. Screen captures stay in memory. Settings, cached artwork, and logs stay on this PC. To troubleshoot a missing estimate, open the tray log and search for `[timing]`. The `seconds` field is the repeat time for that move. A question mark marks an unavailable value.

## Build from source

1. Install the .NET SDK with .NET Framework 4.8 targeting support on Windows.
2. On GitHub, choose **Code → Download ZIP** and extract the archive, or clone the repository.
3. Open PowerShell in the folder containing `build.py` and run the following command.

```powershell
dotnet build .\app\BoonOverlay.csproj -c Release
```

Run `app\bin\Release\net48\BoonOverlay.exe`. This build does not require Python.

### Optional build with checks

If you have Python 3, you can build and run the checks in one step from the same folder.

```powershell
python build.py
```

The script writes the results to `dist\check.txt` and updates `dist\BoonOverlay.exe` only if the checks pass. It skips game-specific checks if Hades II is unavailable.

## Credits

Unofficial fan project. Hades II belongs to Supergiant Games. Game text and artwork are read from the local installation. The BC7 decoder is adapted from [bcdec](https://github.com/iOrange/bcdec) under its MIT or public domain terms.
