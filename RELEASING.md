# Public release checklist

1. Confirm the MIT `LICENSE` and `TRADEMARKS.md` branding notice are present and included in the release package.
2. Confirm `git status --ignored` shows local theme PNGs and third-party executables as ignored.
3. Confirm no `.hogg`, `.mset`, `.wtex`, `.htex`, `.dds`, `.tga`, or extracted asset directories are tracked.
4. Review `THIRD_PARTY_NOTICES.md` against the exact dependency versions in the release.
5. Build the public configuration:

   ```powershell
   dotnet restore
   dotnet build -c Release -p:PublicDistribution=true
   dotnet publish -c Release -r win-x64 --self-contained false -p:PublicDistribution=true
   ```

6. Inspect the publish folder and verify it contains no local `Assets\*.png`, `Tools\*.exe`, or `Tools\*.dll` files. The original `Assets\Public` emblems are compiled into the application.
7. Launch the public build on a clean Windows account and verify all three original public emblems, the code-native emergency fallback, missing-tool messages, asset-folder picker, and normal scanning workflow.
8. Create the release archive from the inspected publish folder only.
9. In the GitHub release notes, clearly identify the build as experimental and state that users must supply their own extracted assets and optional tools.

Do not upload a working directory that contains locally installed converters or game-derived files.
