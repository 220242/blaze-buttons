# Blaze Buttons

[Русский](README.md)

A performance overlay for games plus a set of modules for Windows 11: macros, FPS benchmarks, a quick menu, handheld buttons and power limits. The common part is not tied to a device. The app grew up on the Acer Nitro Blaze 7 and has only been tested on it so far.

> **Use at your own risk.** The app is provided as is, without warranty. The author is not responsible for anti-cheat bans, crashes, data loss or hardware damage. See [Caution](#caution) for what exactly is risky.

![Overlay](docs/screens/overlay.png)

## Features

**The app itself**
- **Overlay**: FPS, load, clocks, temperatures, memory, NPU, battery. Up to ten presets, each fully customisable.
- **Device**: processor, memory, drives, battery wear.
- **Settings**: start with Windows, overlay output, battery warning, language (English and Russian), updates, log.
- **Modules**: a table of installed and available modules, update check, third-party repositories.

**Modules that come with it**

| Module | For | What it adds |
|---|---|---|
| Macros | any device | chains of presses, recording from a keyboard, [scripts](docs/scripts.md) in the spirit of UOPilot |
| Benchmark | any | one-minute FPS, 1% lows, watts |
| Auto power | any, needs the Power module | keeps the chosen FPS with the fewest watts |
| Battery | any with a battery | charge curve with history, wear, drain per game and in sleep, time to a chosen percent, weak charger warning |
| AMD | any with Radeon graphics | FPS limit, AFMF frame generation, Chill, Anti-Lag, sharpening, Vari-Bright |
| Widgets | any | on the desktop: readings with graphs, power plans, Windows power mode, clock, free disk space, app buttons |
| Quick menu | any | power, brightness, volume, refresh rate and module switches over the game, by touch or gamepad |
| Modes | any, if the button module reports the mode | a label when the performance mode changes |
| Buttons | Acer Nitro Blaze 7 | your own actions on Game Space, Three dots, Keyboard and Mode, holds and a combination |
| Power | Acer Nitro Blaze 7 | watt presets, temperature limit, undervolt |
| ROG Strix | ASUS ROG Strix G531GT | Quiet, Balanced and Turbo modes, fan limits, charge limit, Turbo Boost, lighting, ROG keys. Replaces G-Helper |

On other devices Buttons, Power and ROG Strix are off. You can download and enable them at your own risk; the app warns you. Power only understands AMD Phoenix and Hawk Point processors and changes nothing on others.

Every module is installed and removed separately on the Modules page. It works like the package list in RouterOS: select modules, choose Download, Update, Turn on, Turn off or Delete, then press Apply. Third-party repositories are added there too, for example with buttons for another handheld. You can also [write your own module](docs/modules.md) (in Russian).

## Installation

1. Download the archive from [Releases](https://github.com/220242/blaze-buttons/releases/latest) and unpack it into an ordinary folder, for example Documents. The archive holds only the app, without modules.
2. Run `BlazeButtons.exe`. The language follows Windows; the button on the Settings page switches it. The Modules page opens first: select the ones you need, press Download, then Apply. Without internet, take the `.dll` files from the release page and put them in a `modules` folder next to the app.
3. Run the app as administrator for FPS in the overlay, Power and Auto power: use the “Run as admin” button at the bottom left.
4. The Power module needs the [PawnIO](https://pawnio.eu/) driver.

## Updates

Once a day the app asks GitHub whether there is a new version. In Settings you can choose to be notified only, to install the app at the next start, or not to check. The archive is verified against GitHub's checksum and the previous version stays in `data\previous`. Each module has its own version and history: check them on the Modules page and pick what to update. An app update never changes or installs modules.

## Caution

- Power limits and undervolting change how the processor works. A bad undervolt freezes the device. After a restart the processor returns to factory values; the app does not change them by itself.
- A module can do everything the app can. Only add repositories from authors you trust.
- **Anti-cheats.** The app has not been tested with any anti-cheat. Where a risk is known, the app warns you:
  - macros and scripts are often forbidden in online games and can get the account banned;
  - the Power module needs the PawnIO driver, and [FACEIT did not start games with it](https://github.com/Rem0o/FanControl.Releases/issues/4114);
  - Anti-Lag in the AMD module only turns on after your consent: an earlier AMD feature, Anti-Lag+, [led to bans](https://www.tomshardware.com/news/amds-anti-lag-triggers-anti-cheat-protection-in-multiple-games);
  - the ROG Strix module talks to the ASUS driver and controls the lighting, and [players have been banned because of some lighting apps](https://www.igorslab.de/en/battleye-and-easy-anti-cheat-rgb-control-software-causes-anew-bans-and-accounts-blocks-that-make-games-worthless/);
  - overlay output through RTSS is injected into the game, and the "DirectX / Vulkan" metric reads the list of its libraries.
- The app only contacts GitHub, for updates and modules, and sends nothing about you. The check can be turned off. The Buttons and ROG Strix modules watch keys, so they see presses, but do not write ordinary ones to the log. Without them the app does not listen to keys.

## Building

You need Mono (`mcs`) and the [.NET Framework 4.8 reference assemblies](https://www.nuget.org/packages/Microsoft.NETFramework.ReferenceAssemblies.net48):

```sh
sh build.sh out path/to/build/.NETFramework/v4.8
sh test.sh path/to/build/.NETFramework/v4.8
```

Code comments, the log and the developer docs are in Russian. English texts live in `en.txt` next to the code.

## License

[MIT](LICENSE). Third-party parts and their licenses are listed in [THIRD-PARTY.md](THIRD-PARTY.md). The project is not affiliated with Acer, AMD, ASUS, Valve or the authors of UOPilot.
