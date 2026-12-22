# Contributing to DeskControl

Start with a small, reproducible issue or a focused pull request. Discuss new hardware protocols or changes to shell integration before investing in a large implementation. Use [private reporting](SECURITY.md) for vulnerabilities.

## Local development

Use Windows 11 x64, PowerShell and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Fork the repository, clone your fork and create a branch from `main`.

```powershell
dotnet restore DeskControl.slnx
dotnet build DeskControl.slnx -c Release --no-restore
dotnet test DeskControl.slnx -c Release --no-build --filter "Category!=Hardware"
dotnet run --project DeskControl -c Release --no-build -- --open
```

Exit any installed copy from its tray menu before launching the development build. Both use the same single-instance lock, settings directory and startup registration. Use a separate Windows account for isolated testing. If sign-in launch was enabled, exit the development build and run the installed copy once afterward to restore its startup path.

For local taskbar effects, run this after the Release build and before launching the app.

```powershell
.\tools\PrepareDeskStyle.ps1 -OutputFolder .\DeskControl\bin\Release\net10.0-windows10.0.22621.0
```

## Verification

Windows CI builds the solution, runs tests outside the Hardware category and publishes a self-contained executable. The WPF tests create windows and use mock media. CI does not verify physical devices or taskbar effects.

Run optional hardware checks in a fresh PowerShell session. The first command group enumerates devices without changing audio routes.

```powershell
$env:DESKCONTROL_SCAN_TEST = "1"
try { dotnet test -c Release --filter "FullyQualifiedName~ReadOnlyHardwareScan|FullyQualifiedName~ResolveLocalModesWithoutChangingWindows" }
finally { Remove-Item Env:DESKCONTROL_SCAN_TEST }
```

The following test changes live Windows defaults and attempts to restore them. Run it outside calls with at least two active outputs and two microphones. Verify defaults afterward.

```powershell
$env:DESKCONTROL_SWITCH_TEST = "1"
try { dotnet test -c Release --filter FullyQualifiedName~EnumerateAndRoundTrip }
finally { Remove-Item Env:DESKCONTROL_SWITCH_TEST }
```

Run `.\package.ps1` to build the portable distribution. It runs tests, downloads and verifies the pinned helper archives and writes the ZIP and SHA-256 file under `artifacts`. Keep the script and project versions aligned. Check [third-party notices](THIRD-PARTY-NOTICES.txt) when changing dependencies.

## Pull requests

- Keep device access behind the existing [service boundaries](ARCHITECTURE.md). Preserve explicit media activation and release resources on dismissal.
- Include a regression test where practical. Explain how you verified any hardware-specific behavior and what remains untested.
- Use concise commits such as `fix(audio): restore defaults after a failed switch`.
- Exclude local settings, device IDs, logs and personal screenshots. Use mock providers for examples.
- Submit changes under the repository's [MIT license](LICENSE). Keep third-party licenses intact.
