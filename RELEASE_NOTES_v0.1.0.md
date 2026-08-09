# STO Asset Studio v0.1.0

The first public preview of **STO Asset Studio**, a Studio Roop project for browsing and studying assets users have extracted from their own Star Trek Online installations.

## Highlights

- Scan, search, filter, and classify an extracted STO asset tree.
- Inspect MSET metadata and references.
- Convert supported MSET models with a user-supplied converter and switch between discovered models and LODs.
- Configure, extract, resume, and index a separate STO texture library.
- Search WTEX, HTEX, DDS, TGA, PNG, JPG, and JPEG assets.
- Receive filename-based MSET texture-family suggestions with exact and unresolved states clearly identified.
- Preview standard images directly in the main viewport.
- Convert and cache WTEX, HTEX, DDS, and TGA previews when a user-supplied Noesis installation is available.
- Apply diffuse textures or matched texture families to model previews and restore saved local assignments.
- Choose Federation, KDF, or Romulan-inspired interfaces.
- Use original transparent public faction emblems and subtle Studio Roop branding in the GitHub-safe build.

## Important limitations

- This is experimental, pre-release Windows software.
- Users must provide their own extracted game assets. No Star Trek Online archives or extracted content are included.
- Optional third-party tools are not included. Related features explain what is missing when a tool is unavailable.
- Exact face-to-material assignments are not fabricated when the available MSET data or converter output does not expose a verified mapping.
- This project is unofficial and is not affiliated with or endorsed by Paramount, CBS Studios, Cryptic Studios, DECA Games, Arc Games, or any other Star Trek rights holder.

## Install

1. Install the .NET 8 Desktop Runtime for Windows if it is not already present.
2. Extract the complete release ZIP to a folder you control.
3. Run `STOAzerothStudio.exe`.
4. Select a folder containing assets you extracted locally.
5. Configure optional texture and conversion tools only for the features that need them.

Settings and preview caches are stored under `%LocalAppData%\STOAzerothStudio`.
