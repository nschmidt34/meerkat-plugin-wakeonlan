# Meerkat.Plugins.WakeOnLan

The widget "Wake-on-LAN" (id `wol`) for [Meerkat](https://github.com/dominique-boerner/meerkat) on Linux,
loaded as a plugin. It wakes the machines of the shared *Machines* page, alone or in groups, and shuts them
down with a program of your own.

It is a separate plugin: not part of Meerkat and not endorsed by the Meerkat project.

## What it does

- While it is switched on, the Server widget has a "Wake" button on the card of a machine that is off or
  not reachable, "Wake" in the menu of the card and "Wake server" in the action search.
- Its tab lists the machines with their MAC address, wakes one, shows how long it has been waited for it
  to answer over SSH, and keeps a log of what was sent and what happened. A machine that does not come up
  in time raises a card.
- Groups of machines, such as a lab: "Wake all" and "Shut down all" on the tab, in the action search and, if
  set up, on a global hotkey. See [Groups and shutting down](#groups-and-shutting-down).
- Per machine: MAC address, broadcast address, UDP port, SecureOn password, number of packets and the
  pause between them, how long to wait, and the machine that sends the packet. Only the MAC address has to
  be known.

## What it can change

Read this before you set it up.

- **It switches machines on.** It sends Wake-on-LAN packets from this computer by UDP, or has another
  machine send them by running `python3` there over SSH. "Wake" and "Wake all" act **at once, without a
  question**, also from the action search and from a hotkey.
- **It runs programs of yours on this computer**, with all your rights: a shutdown program, a wake program
  and a check program. What they do is up to them: they can switch machines off, stop jobs or delete data.
  A shutdown is asked first. The check program runs as soon as that question is put, also when a hotkey puts
  it, before you have agreed to anything.
- **It connects to your machines over SSH** with the settings of the *Machines* page. To read a missing MAC
  address it does so **by itself**, once, when its tab is shown. While it waits for a woken machine it runs
  `exit` there every 5 seconds. "Read from machine" and "Check Wake-on-LAN" run fixed read-only scripts. It
  uses no root rights there, changes nothing there, and accepts only host keys that are known already.
- **It writes** its settings, its log and, if you enter one, a SecureOn password to the secret store (see
  [What is stored](#what-is-stored)).

Risks to keep in mind: a wrong group, address or program wakes or shuts down the wrong machine; a shutdown
interrupts whatever runs on a machine; a shutdown or wake program that was started is not ended by the
plugin; and an exit code of 0 does not prove that a machine is off. A SecureOn password travels unencrypted
in the packet, as Wake-on-LAN works that way.

## Requirements

- **Linux only.** There is no Windows view; the plugin does not load in the Windows app of Meerkat.
- A build of Meerkat that contains the draft pull requests
  [dominique-boerner/meerkat#50](https://github.com/dominique-boerner/meerkat/pull/50) (the Linux app) and
  [#60](https://github.com/dominique-boerner/meerkat/pull/60) (actions for a machine, contracts 1.6).
  **Neither is merged or part of any release.** The contracts are not on nuget.org in that version, so the
  plugin is built against a source tree.
- The .NET 10 SDK.
- On this computer:
  - `ssh` (the OpenSSH client);
  - glibc, version 2.29 or newer (programs are started with `posix_spawn`);
  - for a SecureOn password only: `secret-tool` (package `libsecret-tools` on Ubuntu) and a keyring that
    offers the Secret Service;
  - the programs you name for waking, checking and shutting down.
- On the machines to wake: Wake-on-LAN switched on in the firmware (BIOS or UEFI) and for the network card.
- For waiting until a machine is up: an SSH server on it. Without one, set the wait to 0.
- For reading the MAC address and checking Wake-on-LAN over SSH: a Linux with `sh`, `cat` and `ip`;
  `ethtool` and `nmcli` are asked too where they are there.
- On a machine that sends the packet for another one: an SSH server and `python3`.
- The tests need `sh` and `python3` on this computer.

## Build

From an empty folder, with the source of Meerkat and this repository side by side:

```sh
git clone --branch pr/10-machine-menu-entries-v2 https://github.com/nschmidt34/meerkat.git
git clone https://github.com/nschmidt34/meerkat-plugin-wakeonlan.git meerkat-plugin-wakeonlan
cd meerkat-plugin-wakeonlan
dotnet test Meerkat.Plugins.WakeOnLan.slnx -c Release
```

It was built against commit `c55bc43` of that branch. The branch may be rebased, or disappear once the pull
requests are merged or closed.

A folder `meerkat` next to this repository is used by default. For a tree elsewhere, give
`-p:MeerkatSource=/path/to/meerkat`, or put a file `Local.props` next to this README (kept out of git):

```xml
<Project>
  <PropertyGroup>
    <MeerkatSource>/path/to/meerkat</MeerkatSource>
  </PropertyGroup>
</Project>
```

## Install

First get Meerkat itself from the same tree, if you do not run it yet:

```sh
cd ../meerkat
linux/publish.sh
linux/artifacts/publish/linux-x64/install.sh
cd ../meerkat-plugin-wakeonlan
```

Then quit Meerkat, install the plugin and start Meerkat again:

```sh
dotnet build Meerkat.Plugins.WakeOnLan/Meerkat.Plugins.WakeOnLan.csproj -c Release -t:InstallPlugin
```

This replaces the folder `~/.local/share/Meerkat/plugins/Meerkat.Plugins.WakeOnLan` (below `$XDG_DATA_HOME`
where that is set; another place with `-p:PluginsDirectory=…`). To remove the plugin, quit Meerkat and delete
that folder.

**Approval.** The branch named above loads whatever is in the plugins folder **without asking**. Builds of
Meerkat that also contain [#38](https://github.com/dominique-boerner/meerkat/pull/38) and
[#51](https://github.com/dominique-boerner/meerkat/pull/51) load a plugin only after you approved it: in the
settings, on the *General* page, *Approve*, then *Restart Meerkat*; again after any of its files changed.

A plugin runs inside Meerkat with all your rights. Approval is not a sandbox, and the secret store does not
separate plugins from each other. Until this plugin is loaded, nothing of it is offered.

## Groups and shutting down

A group is added by its name in the settings of the widget. For each group:

| Setting | What it does |
|---|---|
| Machines | Chosen from the shared list and ordered with *Up* and *Down*. "Wake all" sends the packets one machine after the other in this order, without waiting for one to answer before the next. |
| Wake program | Optional. Run after the packets, for what a packet from this computer does not wake. A group may have only this. |
| Shutdown program | Needed for "Shut down all". |
| Check before shutting down | Optional. Run when the question is put; what it wrote is shown with it, such as the jobs still running on a machine. |
| Hotkeys | Optional, one for each of the two, such as `Ctrl+Alt+Shift+Q`. |

A machine can have a shutdown program of its own (*Configure* on its card). It then has "Shut down …" on the
tab and, while the Server widget finds it on, in the menu of its card and as "Shut down server" in the action
search.

**The plugin cannot shut a machine down by itself**, and asks for no rights on any machine for it. It runs the
program you name on *this* computer:

- A program is given as a full path (`/usr/local/bin/…`, or `~/…` for your home folder) and its arguments,
  one per line. It is started **without a shell**: each line arrives as one argument; only a leading `~/` (or
  an argument that is just `~`) is replaced by the home folder.
- It runs as you, in your home folder, with the environment of Meerkat and `~/.local/bin` on its `PATH`,
  **without a terminal and without input**. It must not ask anything: a password prompt or "are you sure?"
  fails or ends unanswered.
- Shutting down is always asked first, with the command that is about to run. If the command is changed while
  the question is open, nothing is run. Closing the panel withdraws the question. The hotkey only puts the
  question; it never shuts down by itself.
- The check has 30 seconds and is ended after that. If it fails, is ended or cannot be started, that is said and
  the button reads "Shut down anyway". Until the check is over, the question cannot be agreed to.
- While a program runs, its time is shown on the tab and in the status bar. Afterwards the exit code and the
  last 20 lines it wrote (both outputs) stay until dismissed; a failure also raises a card. **Exit code 0 only
  means that the program reported no error**: whether the machines are off is not checked. So let your program
  end with another code when something did not work.
- A shutdown or wake program is never ended by the plugin, also not when the widget is switched off or Meerkat
  quits (logging out ends it like everything else). After quitting Meerkat, how it ended is not known to it.
- With a check set up, the action search opens the tab for the question; without one it asks itself.
- Meerkat reads the hotkeys of a widget once, when it starts: restart it after entering one. From then on the
  combination is changed on the *General* page, and the desktop has the last word on which keys it gives out.
  Only Ctrl, Alt, Shift or Win with a letter, digit or F key are taken.

## The MAC address

Where none is entered, it is read once the tab is shown: over SSH from a machine that is on (the card the
connection came in on, or else the one of its default route), or from the neighbour table of this computer
(`/proc/net/arp`) if the machine does not say. "Read from machine" does the same on request. An address
typed in is never replaced without asking.

## Check Wake-on-LAN

Asks the machine over SSH, without root and without changing anything. `ethtool` usually tells only root
whether the card wakes on magic packets; then the plugin says that it cannot be known and shows what hints
there are (NetworkManager's setting, the system's wake-up flag). The firmware setting cannot be checked at
all: only waking the machine proves it. The check needs a Linux with `sh` on the machine.

## Sending through another machine

For a machine in a network this computer cannot broadcast into, another machine of the list can send the
packet. It needs `python3` and no privileges; it is reached over SSH like any machine. Only hexadecimal
bytes, an IPv4 address and numbers within bounds are put into the command. A SecureOn password is not sent
this way, as it would show in the process list there. Whether the woken machine answers is still asked
from this computer.

## What is stored

- In the settings file of Meerkat under `WidgetSettings.wol`: per machine what is listed above, never the
  password itself, and the groups. Programs and their arguments are stored there as typed, so do not put a
  password or token into an argument.
- The SecureOn password in the secret store, under `wol/secureon/<machine id>`.
- The log in `~/.local/state/Meerkat/wakeonlan.log` (below `$XDG_STATE_HOME` where that is set). It names the
  machines, the MAC and broadcast addresses and ports packets went to, the programs that ran (not their
  arguments or what they wrote), how all of that ended, and error messages.
- While a program runs, its output is in a file only you can read below `$XDG_RUNTIME_DIR` (the folder for
  temporary files where that is not set), removed when the program ends. If Meerkat quit first, the file stays.

When the plugin first reads its settings, it also looks into the section of the Server widget for
`MacAddress` and `BroadcastAddress` per machine, and copies what it finds, once. The Meerkat tree named above
does not write these, so there is normally nothing to copy. The settings of the Server widget are not changed.

## Pictures

With `MEERKAT_SCREENSHOTS=/some/folder` set, `dotnet test` also draws the tab, the groups, the settings and the
Server cards on made-up machines into that folder.

## What is tested and what is not

**Automated tests** run without a display and reach no machine. SSH, the sending of packets, the programs and
the clock are stand-ins, and the settings and the secret store are kept in memory. A few tests are more real:
harmless scripts in a temporary folder are started by the real program runner, the scripts meant for other
machines run in the local `sh` with made-up `ip`, `ethtool` and `nmcli`, and packets are sent over loopback only
(also by the `python3` relay command).

**In real use**, on one computer with KDE Plasma on Wayland, with a private build of Meerkat that contains more
than the branch named above (not with the public branch itself), this worked on real machines:

- "Wake all" for a group;
- waking a single Linux machine;
- shutting that machine down through a shutdown program.

**Never tried for real:**

- sending the packet through another machine (relay);
- SecureOn passwords;
- shutting down a whole group (the question was only shown and cancelled).

Nothing else has been verified on real hardware either.

## No warranty

This is provided as it is, without warranty of any kind; you use it at your own risk. See [LICENSE](LICENSE).

## License

MIT, see [LICENSE](LICENSE). Parts are derived from Meerkat, among them the way programs are started
(`Programs/LinuxSpawn.cs`); see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
