# Building Kippix from source

This page is for people who want to change Kippix or build it themselves. If you just want to use Kippix, get it from the
[Releases page](../../../releases) instead (see the [install guide](GUIDE.md#1-install)).

## What's in the repository

| Folder | What it is |
|---|---|
| `Source/Kippix/` | The fullscreen theme (XAML views, styles, images, sounds, the English texts in `Localization/en_US.xaml`). |
| `Source/KippixHelper/` | Kippix Helper, the add-on that powers the theme: `src/` (C#), `build.ps1`, `extension.yaml`, `icon.png`. The in-game overlay is part of it (`src/Overlay.*.cs`). |
| `community/` | The Community gallery the theme reads (layouts, game pages, look packs, widgets). |
| `.github/` | The issue forms and the two workflows that check and publish Community uploads. |
| `docs/` | These guides. |

The theme and the helper always go together: the theme's screens are driven by the helper, so a theme without its helper
(or with a helper from another release) won't work properly. Give both the same version number.

## Requirements

- Windows 10 or 11
- [Playnite](https://playnite.link) 10 or newer, installed or portable
- Nothing else: the helper is compiled with the C# compiler that comes with Windows (.NET Framework 4, `csc.exe`). No
  Visual Studio needed.

## Build and install the helper

1. Close Playnite (an add-on can't be replaced while Playnite is running).
2. In PowerShell, from the `Source\KippixHelper` folder:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
   ```

   `build.ps1` finds Playnite (in `%LOCALAPPDATA%\Playnite`, `Program Files\Playnite` or `Program Files (x86)\Playnite`),
   compiles every file in `src\` into `build\KippixHelper.dll`, makes a shareable `KippixHelper.pext`, and installs the
   add-on into Playnite's `Extensions\KippixHelper_3f6c2d1e-8a47-4b9e-b1d5-7e2a9c4f0b18` folder (the same folder a release
   installs to, so there's only ever one copy).

   - Playnite somewhere else? Add `-PlaynitePath "D:\Apps\Playnite"`.
   - Only want to check it compiles? Add `-CompileOnly`.
   - Errors are shown in the window and saved in `Source\KippixHelper\build.log`.

## Install the theme while developing

Playnite loads fullscreen themes from `%APPDATA%\Playnite\Themes\Fullscreen\<theme id>` (for a portable Playnite:
`<Playnite folder>\Themes\Fullscreen\<theme id>`). The theme's id is `Kippix_Kipping0`.

Copy the `Source\Kippix` folder there (replace the files each time you change something):

```bat
robocopy "C:\path\to\repo\Source\Kippix" "%APPDATA%\Playnite\Themes\Fullscreen\Kippix_Kipping0" /MIR
```

Don't use a link (`mklink /J`) to your working folder: when a `.pthm` is installed, or Kippix updates itself, Playnite
empties the theme's folder first, and through a link that empties your working copy.

Then pick **Kippix** as the fullscreen theme: in fullscreen mode open Playnite's menu, then Settings › Visuals › Theme, and
restart when asked.

## Making a release

1. Set the same version in `Source/Kippix/theme.yaml` and `Source/KippixHelper/extension.yaml` (`Version: 1.0.0`).
2. Build the helper (above). `Source\KippixHelper\KippixHelper.pext` is the add-on package.
3. Pack the theme with Playnite's Toolbox (it comes with Playnite):

   ```bat
   "%LOCALAPPDATA%\Playnite\Toolbox.exe" pack "C:\path\to\repo\Source\Kippix" "C:\path\to\output"
   ```

   That makes the `.pthm` theme package.
4. Make a GitHub release whose tag is the version (`v1.0.0`) and attach both files (`.pthm` and `.pext`).
   Kippix's **Check for updates** (Settings › Help) compares this tag with the installed version, so keep the tag and the
   two `Version:` lines the same.

## If the GitHub account is renamed

Nothing in the code has to change. Kippix looks for its repository under both `Kipping0` and `kipping1`, and checks with GitHub
that it belongs to the same account by the account's number, which a rename doesn't change (`src/KippixHome.cs`). The workflows
use the repository's own owner name. The theme's id stays `Kippix_Kipping0`: a different id would install as a second theme next to
the old one. The links in `README.md` keep working, because GitHub sends the old name on to the new one for as long as nobody
else takes it, so change them when convenient.

## The Community gallery

The theme reads the gallery from `community/index.json` on the `main` branch. People upload from fullscreen
(Community › Yours › Upload, after signing in to GitHub once): Kippix puts their files in their own copy of this repository
and opens a pull request. The **community-check** workflow checks it (only files under `community/`, named after the
uploader, valid JSON and JPEGs). To accept one, add the **approved** label to the pull request (don't press Merge, which
would add the uploader to the repository's contributors list): the **community-approve** workflow checks it again, copies its
files onto `main` as your commit, rebuilds `community/index.json`, puts each item's file on the `community` pre-release, where
downloads are counted, and closes the pull request. The uploader keeps their credit in the gallery. To turn one down, close it.
When you change `community/` by hand, **community-index** rebuilds the list in the same way.
