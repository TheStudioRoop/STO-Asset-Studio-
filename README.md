<p align="center">
  <img src="Assets/Public/Studio_Roop_Logo.png" alt="Studio Roop logo" width="180">
</p>

<h1 align="center">STO Asset Studio</h1>

<p align="center"><strong>A Studio Roop project</strong></p>

STO Asset Studio is an experimental Windows desktop browser for assets that a user has extracted from their own Star Trek Online installation. It can scan an extracted asset tree, inspect MSET metadata, convert supported models through an optional external converter, index texture libraries, and preview matched texture families.

## Studio Roop branding

STO Asset Studio is created and presented under the **Studio Roop** brand. The SR mascot logo identifies builds and documentation produced by this project. Please do not reuse the Studio Roop name or logo in a way that suggests an unofficial fork is an endorsed Studio Roop release.

The application is a community project. It is not official, endorsed, sponsored, or affiliated with Paramount, CBS Studios, Cryptic Studios, DECA Games, Arc Games, or any other Star Trek rights holder.

## Current status

This is pre-release software. The model and texture formats are reverse engineered and some information is not present in the available converter output. In particular, Studio does not invent face-to-material assignments when an MSET lacks a verified material-ID stream.

Implemented features include:

- Search and classification across an extracted STO asset folder.
- MSET conversion and selectable model/LOD previews.
- Texture-library extraction workflow with progress, cancellation, and resume state.
- Searchable WTEX, HTEX, DDS, TGA, PNG, and JPEG index.
- Direct main-viewport previews for standard images and supported converted texture formats.
- Cached WTEX, HTEX, DDS, and TGA previews with cancellation during rapid browsing.
- Heuristic texture-family suggestions with clear exact/unresolved status.
- Federation, KDF, and Romulan-inspired interface themes.
- Original transparent public faction emblems and subtle Studio Roop project branding.
- Local assignment profiles and dark-texture preview compensation.

## Repository asset policy

This repository must not contain STO archives, extracted models, extracted textures, screenshots copied from the game, or game-derived interface artwork. Optional local theme images are ignored by Git and are never included by a public-distribution build. The public build uses original, unofficial command emblems from `Assets/Public` that deliberately avoid the official faction insignia. This separation reduces copying risk but is not a substitute for legal or trademark clearance before a public release.

> **Artwork note:** To respect copyright and trademark rights, the public edition uses original faction-inspired emblems instead of the official game logos. These designs are intentionally the closest stylistic approximation I can responsibly include in a public release. My apologies if they differ from the in-game insignia.

Users are responsible for obtaining and using game content and external tools in accordance with the licenses and terms that apply to them. Do not upload extracted game content when reporting an issue.

## Requirements

- Windows 10 or Windows 11.
- .NET 8 Desktop Runtime to run a framework-dependent release.
- .NET 8 SDK or Visual Studio 2022 with the .NET desktop workload to build the source.
- A user-created extracted STO asset directory.

The program does not download or include STO files.

## Build

Clone the repository and run:

```powershell
dotnet restore
dotnet build -c Release -p:PublicDistribution=true
```

`PublicDistribution=true` deliberately excludes locally installed tools and optional local artwork, even if they exist on the build machine.

To publish a framework-dependent Windows build:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublicDistribution=true
```

## First run

1. Start Studio.
2. Select the folder containing assets you extracted locally.
3. Select **Texture Library** if you want to configure a separate texture index.
4. Install optional tools only if you need their related conversion features.

Paths and extraction state are stored under `%LocalAppData%\STOAzerothStudio`. Extracted content is not copied into the repository.

## Optional local tools

Third-party binaries are not part of the public source or public release package. See [Tools/README.md](Tools/README.md) for locations and environment-variable overrides.

| Feature | Optional tool | Environment variable |
| --- | --- | --- |
| HOGG extraction | Gibbed Cryptic Unpack | `STO_AZEROTH_GIBBED` |
| MSET-to-OBJ conversion | MSET Decompiler `mset2.exe` | `STO_AZEROTH_MSET2` |
| WTEX/DDS/TGA preview conversion | Noesis | `STO_AZEROTH_NOESIS` |

## Optional local theme images

Studio includes original public-build emblems plus a code-native emergency fallback, so a clean clone runs without game art. Private installations may place optional images in `Assets`, using the filenames listed in [Assets/README.md](Assets/README.md). Those local files are ignored by Git and excluded from public builds.

## Privacy and network behavior

Studio works on local files. The application itself does not require an account or upload assets. External tools run as separate local processes when the user invokes the related feature.

## License and branding

STO Asset Studio source code and the project's original public faction emblems are licensed under the [MIT License](LICENSE).

The **Studio Roop** name, SR mascot, and Studio Roop logo are not granted for reuse as branding under the MIT License. Unmodified distributions may retain them to identify the original project, but forks and modified versions must not imply Studio Roop endorsement. See [TRADEMARKS.md](TRADEMARKS.md).

Third-party components keep their own licenses. See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Star Trek, Star Trek Online, and related properties remain the property of their respective rights holders.
