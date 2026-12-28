<div align="center">

<img src="Resources/lolicon.png" width="96" alt="League Helper icon">

# League Helper

A Windows companion app for the League of Legends client.<br>
It accepts matches, picks and bans from your own lists, and sets runes, summoner spells and a skin for you.

[![Build](https://github.com/Exoriem/League_Helper/actions/workflows/build.yml/badge.svg?branch=master)](https://github.com/Exoriem/League_Helper/actions/workflows/build.yml)

</div>

## Features

### Auto draft

Four independent switches:

| Switch | What it does |
| --- | --- |
| **Auto accept** | Accepts the match as soon as it is found. |
| **Auto pick / ban** | Picks and bans from your lists for the role you were assigned. |
| **Auto runes** | Sets your saved runes and summoner spells after you lock in. |
| **Auto skin** | Selects one of your owned skins: most expensive, newest or random. |

Auto accept and Auto pick / ban can also minimize the League client when they are done.

Each role has its own list of picks and bans. The top of the list has the highest priority:

- Press **+** to add a champion, or drag the selected champion onto a list.
- Drag champions to reorder them or to move them between roles, picks and bans. Hold **Alt** to copy instead.
- A red dot marks a pick that has no saved runes.

Champions that are already picked or banned are skipped, and so are bans on champions your teammates want to play. If the client rejects a champion, for example because you don't own it, the next one on the list is tried.

### Runes editor

- Edit runes, stat shards and summoner spells for every champion, in a layout based on the League client.
- **Recommended runes** loads the League client's own suggestions into the editor. Nothing is saved until you press **Save runes**.
- Quick links open the selected champion on [shyv.net](https://shyv.net) and [onetricks.gg](https://www.onetricks.gg).

### Your skins

- Browse and search the skins you own, sorted by name, rarity or price.
- See the estimated value of your collection in RP. The estimate is based on the usual price of each rarity, not on what you paid.
- Click a skin to preview its splash art.

### Backup

Export picks, bans, runes and settings to a file, all together or only the parts you choose, and import them later or on another PC. Your current data is backed up before every import.

## Getting started

### Requirements

- 64-bit Windows 10 or 11
- League of Legends installed

You don't need to install .NET, it is included in the app.

### Download

Download `League.Helper.exe` from the [latest release](https://github.com/Exoriem/League_Helper/releases/latest) and run it. There is no installer. To see if a newer version is out, use **Check for updates** in the **About** tab.

The app is not code-signed, so Windows SmartScreen may show a warning the first time you run it.

### First use

1. Start the League client and log in. League Helper connects on its own, and your name appears in the bottom-left corner.
2. In **Auto draft**, add champions to the picks and bans of the roles you play.
3. In **Runes editor**, choose a champion, set the runes and press **Save runes**.
4. Turn on the switches you want and queue up.

The switches are off every time the app starts. Keep the app running while you play; the arrow button in the top-right corner hides it to the system tray.

## How it works

League Helper talks to the League client through the client's local API (LCU), the same one the client's own interface uses. It finds the running client, reads the address and password from its `lockfile`, and connects to it at `127.0.0.1`. While connected, it checks the client's state about twice a second and performs the actions you turned on.

It works only with the client. It does not read or change the game's memory or files, and it never asks for your Riot account password.

Your data stays on your computer. The app has no server of its own; it downloads images or skin data from [CommunityDragon](https://www.communitydragon.org) when the client doesn't provide them, and asks GitHub for the latest version when you check for updates.

### Where your data is stored

Everything is in `%AppData%\LeagueHelper`. You can open this folder from the **Backup** tab.

| File | Contents |
| --- | --- |
| `draft_config.json` | Pick and ban lists |
| `runes_config.json` | Saved runes and summoner spells |
| `settings.json` | App settings |
| `champions_cache.json` | Champion names, so you can edit your lists without the client |
| `before_import.json` | Your data from before the last import |
| `error.log` | Details of unexpected errors |

## Troubleshooting

- **"League client not running"**: make sure you are logged in to the client. If the client runs as administrator, run League Helper as administrator too.
- **Wrong list in modes without roles**: when the client doesn't assign you a role, the **MID** lists are used.
- **Runes were not set**: check that the champion has saved runes and that you have at least one rune page of your own or a free slot. The app overwrites your current page if it can be edited.
- **The window doesn't open**: the app may already be running in the system tray. Starting it again shows the existing window.

If something else goes wrong, please [open an issue](https://github.com/Exoriem/League_Helper/issues) and include `error.log` if there is one.

## Building from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/Exoriem/League_Helper.git
cd League_Helper
dotnet run --project "League Helper.csproj"
```

To create the same single-file executable as the automatic build:

```bash
dotnet publish "League Helper.csproj" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o out
```

To publish a new release, change `<Version>` in `League Helper.csproj`, add a section for that version to `CHANGELOG.md` and push to `master`. GitHub Actions builds the app and creates the release.

The app is written in C# with WPF and uses [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) for the tray icon.

| Path | Contents |
| --- | --- |
| `MainWindow.*.cs` | One file per area: automation, runes, recommended runes, backup |
| `Controls/` | Champion picker, drag and drop, rune button |
| `Services/` | League client connection, champion select state, storage |
| `Theme.xaml` | Colors, icons and control styles |

## Disclaimer

League Helper is an independent project. It isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games and all associated properties are trademarks or registered trademarks of Riot Games, Inc.

The app automates actions in the League client through an API that Riot does not officially support for third-party apps. Use it at your own risk.
