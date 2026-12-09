# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) 2.x on Linux and Windows,
from one set of files: no `#if`, and where the systems differ, `OperatingSystem.IsWindows()` at run time, with
what differs kept in small functions that take the system as an argument so that tests try both on either.
Elsewhere the widget has to say that it needs Linux or Windows and do nothing. Meerkat loads the assembly from
its plugins folder; every public class in it that implements `IOverlayWidget` becomes a widget. The contracts
come as the packages `DominiqueBoerner.Meerkat.*` from nuget.org, or from the source tree named by
`MeerkatSource`; read their types instead of guessing them, and `docs/building-widgets.md` of Meerkat for how
they are meant to be used. See [README.md](README.md) for building and installing.
`Meerkat.Plugins.WakeOnLan/Meerkat.Plugins.WakeOnLan.xml` is what the plugin says about itself and its entry
in the registry of Meerkat: keep it true. `Version` in the project is what a release tag `v…` has to name,
see `.github/workflows/release.yml`.

## Commands

- `dotnet test Meerkat.Plugins.WakeOnLan.slnx -c Release` runs the tests, on Linux and on Windows. They need no
  display, send packets over loopback only and reach no machine. The tests of the programs start
  `tests/Meerkat.Plugins.WakeOnLan.TestTool`, the same on both systems; the few that run the scripts meant for
  other machines need `sh` and `python3` and do nothing without `/bin/sh`.
- `dotnet build Meerkat.Plugins.WakeOnLan/Meerkat.Plugins.WakeOnLan.csproj -c Release -t:InstallPlugin`
  installs the plugin for the user. Do not run it, and do not end Meerkat, without being asked.

## Rules

- Never send a magic packet to a real broadcast address while developing; use the fake sender and fake
  SSH client.
- Nothing typed in or told by a machine becomes part of a command. The scripts are fixed texts; the relay
  command takes bytes, an `IPAddress` and bounded numbers only. Host keys are checked strictly.
- Nothing is run with root and nothing is changed on a machine.
- A SecureOn password lives in the secret store only: not in settings, logs, messages or command lines.
- Never write the settings of the Server widget; its section is read once, for address fields to copy.
- Do not change the id of the widget (`wol`) or of its machine action (`wake`). The actions for machines are added
  through `IMeerkatApp.Machines.Actions` while the widget runs and taken back when it stops.
- A program is never started through a shell, also not on Windows: only `.exe` and `.com`, never `.cmd` or
  `.bat`. The neighbour table is read by a program of the system by its full name, never by name.
- Meerkat creates the widget with the services of its shell: keep one public constructor that asks for
  those only.
- Meerkat brings the contracts, Avalonia and the toolkit; they are built against, not copied. Keep the
  output to what the plugin alone needs, and keep it the same for the same sources (so no `[GeneratedRegex]`, whose generated names depend on
  the folder of the build). Never write into the folder of the plugin.
