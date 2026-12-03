# Notes for coding assistants

This project is a plugin for [Meerkat](https://github.com/dominique-boerner/meerkat) on Linux, built
against the branch
[pr/10-machine-menu-entries-v2](https://github.com/nschmidt34/meerkat/tree/pr/10-machine-menu-entries-v2)
of a fork (draft pull requests, not merged). Meerkat
loads the assembly from its plugins folder; every public class in it that implements `IOverlayWidget`
becomes a widget. The contracts come from the source tree of Meerkat named by `MeerkatSource`; read
its types instead of guessing them, and `docs/building-widgets.md` there for how they are meant to be
used. See [README.md](README.md) for building and installing.

## Commands

- `dotnet test Meerkat.Plugins.WakeOnLan.slnx -c Release` runs the tests. They need no display but `sh` and
  `python3`, send packets over loopback only and reach no machine.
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
- Do not change the id of the widget (`wol`) or of its machine action (`wake`).
- Meerkat creates the widget with the services of its shell: keep one public constructor that asks for
  those only.
- Meerkat brings the contracts, Avalonia and the toolkit; they are built against, not copied. Keep the
  output to what the plugin alone needs, and keep it the same for the same sources: where Meerkat asks to
  approve plugins, users approve exactly these files, whatever folder they are built in (so no `[GeneratedRegex]`, whose generated names depend on
  it). Never write into the folder of the plugin.
