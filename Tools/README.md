# Optional external tools

STO Asset Studio's public source and public release package do not include third-party converter executables. The application remains buildable without them and reports a useful setup message when a related feature is unavailable.

Install only tools you obtained from their official project or author, review their licenses, and scan downloaded executables before running them.

## Gibbed Cryptic Unpack

Used by the Texture Library extraction workflow.

- Local layout: `Tools\Gibbed\Gibbed.Cryptic.Unpack.exe`
- Override: set `STO_AZEROTH_GIBBED` to the full executable path.
- Source: <https://github.com/gibbed/Gibbed.Cryptic>

## MSET Decompiler

Used to create OBJ previews from MSET models.

- Local layout: `Tools\MsetDecompiler\mset2.exe`
- Override: set `STO_AZEROTH_MSET2` to the full executable path.
- Source: <https://github.com/PlumberTaskForce/MSET-Decompiler>

## Noesis

Used for optional WTEX, DDS, and TGA preview conversion.

- Local layout: `Tools\Noesis\Noesis.exe`
- Override: set `STO_AZEROTH_NOESIS` to the full executable path.
- Official site: <https://www.richwhitehouse.com/noesis/>

Noesis is not open source and is not redistributed by this project. Users must obtain it separately and follow its terms.
