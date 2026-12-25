# DevServer — distribution pipeline

This folder builds the shippable DevServer installer (CR-8, answered 2026-08-02:
an installer; unsigned for now; structured so that code signing is a later build
step, not a redesign).

## What it produces

A single per-user installer, `artifacts\DevServer-<version>-win-x64-setup.exe`:

- Installs to `%LOCALAPPDATA%\Programs\DevServer` — **no UAC at install time**,
  matching CR-13's standard-user posture. Elevation stays on-demand at runtime
  (machine `PATH`, `.test` names), exactly as the app already does it.
- Bundles the whole self-contained `win-x64` publish, so the machine needs no
  pre-installed .NET runtime. The payload carries all four programs in the
  layout the app resolves by path:
  - `DevServer.exe` — the WPF app.
  - `DevServer.Elevation.exe` — the elevated helper, **beside** `DevServer.exe`.
  - `ServiceHost\DevServer.ServiceHost.exe` — the generic service host, in its own
    subdirectory, **self-contained** (it carries its own runtime, because it runs as
    a process of its own and nothing sets `DOTNET_ROOT` for it).
  - `Mcp\DevServer.Mcp.exe` — what AI tools start, in its own subdirectory and self-contained too.
    `--shutdown` ends the ones that run, because an AI tool keeps one open for hours.
  - `Content\` — shipped declarations, templates and the integrity index.
- Adds a Start Menu shortcut (and an optional, unchecked desktop shortcut).
- Runs `DevServer.exe --shutdown` before replacing or removing files. That closes the window
  and stops every service properly, so no database is killed to free a file. If something will
  not stop, setup says so and changes nothing.
- Uninstalls cleanly: it removes the program directory and **leaves the user's data**
  at `%LOCALAPPDATA%\DevServer` (installed tools, databases, configuration) untouched
  — that data is the user's, and the app treats it that way.

## The one prerequisite

**Inno Setup 6** (`ISCC.exe`). Nothing else beyond the .NET SDK the repo already uses.

- Download: <https://jrsoftware.org/isdl.php>
- Version 6.4.1 or later: the Arabic messages come with the compiler since then.
- Or: `winget install --id JRSoftware.InnoSetup`
- `ISCC.exe` normally lands at `%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe`.

The build script finds `ISCC.exe` on `PATH` or in the default install folder. If it
is absent, the script still runs the **publish** half to completion and verifies the
layout, then stops with this pointer instead of failing obscurely.

## How to run it

```powershell
pwsh installer\build-installer.ps1
```

What it does, in order:

1. Reads `<Version>` from `Directory.Build.props` — the single source of the version.
2. Runs every test in `tests\DevServer.Tests`, and stops when one fails. Nothing is published then.
3. Publishes `src\DevServer.App` self-contained for `win-x64` via the committed
   profile `src\DevServer.App\Properties\PublishProfiles\win-x64.pubxml`, into
   `artifacts\publish\`.
4. Verifies the published folder actually contains the four programs, with `ServiceHost\`
   and `Mcp\` self-contained, and `Content\` — a missing piece fails here, not on a user's
   machine.
5. Compiles `DevServer.iss` with `ISCC.exe`, writing the installer to `artifacts\`.
6. Signs it for updates, when there is a key. See the last section.

Two switches:

- `-SkipPublish` reuses an existing `artifacts\publish\` and goes straight to the ISCC compile, for
  iterating on the `.iss`. No test runs, because nothing new is built.
- `-SkipTests` publishes without the tests. Use it to try the installer out, never for a release.

Both `artifacts\` and `publish\` are git-ignored; nothing generated enters the repo.

## Where signing slots in (when a certificate is bought)

Signing is deliberately staged, not stubbed out. Two things must be signed for a clean
first run: the four programs in the payload, and the installer itself. Each uses a SHA-256
digest and an RFC-3161 timestamp so the signature outlives the certificate. Turning it
on is uncommenting and supplying a thumbprint — no restructuring:

1. **The four programs**, signed *before* they are bundled — see the commented
   `Sign-Payload` block in `build-installer.ps1`. The bytes signed there are the bytes
   ISCC compresses and the user runs, so they must be signed before the compile step.

2. **The installer output**, signed by ISCC via a named sign tool — see the commented
   `SignTool` / `SignedUninstaller` directives in `DevServer.iss`. Uncomment them and
   register the command on the ISCC command line:

   ```
   ISCC.exe installer\DevServer.iss ^
     "/Sdevserver=signtool.exe sign /sha1 <THUMBPRINT> /fd sha256 ^
       /tr http://timestamp.digicert.com /td sha256 $f"
   ```

Until then the deliverable is unsigned and will draw a SmartScreen "unknown publisher"
prompt on first run — expected, and the reason signing is the next step once a
certificate (OV, EV, or Azure Trusted Signing) is in hand.

## Publishing a release that installed copies update to

**Once, before the first release**, create the key that signs updates:

```powershell
dotnet run installer/update-key.cs -- new "$env:USERPROFILE\.devserver\update-key.pem" "src\DevServer.App\Content\Update\publisher.pem"
```

- Back up `update-key.pem` somewhere safe and show it to nobody. Installed copies trust only this
  key: without it they can never update themselves again, and whoever has it can update them.
- The private file may live anywhere outside this repository. If it is not at the path above, set
  `DEVSERVER_UPDATE_KEY` to its full path before running `build-installer.ps1`, which otherwise
  stops without signing.
- Commit `publisher.pem`. It is the public half, and every copy needs it.

**For each release:**

1. Raise `<Version>` in `Directory.Build.props`.
2. Run `build-installer.ps1`. It writes the installer and its `.sig` to `artifacts\`.
3. On GitHub, create a release tagged `v` and the version, for example `v0.2.0`, and attach
   **both files without renaming them**.

Installed copies look when they start and every six hours, then show "Update to 0.2.0". Drafts
and pre-releases are not offered. Without the `.sig`, the button only opens the release page.

Copies older than the first release with `publisher.pem` in it have no button and are updated by
running the new installer once.
