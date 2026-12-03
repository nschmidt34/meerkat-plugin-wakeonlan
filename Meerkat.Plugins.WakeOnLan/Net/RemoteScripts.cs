namespace Meerkat.Plugins.WakeOnLan.Net;

/// <summary>
/// What is run on a machine to learn about its network card. Fixed texts without anything filled in from
/// outside, run by sh whatever the login shell is, and without privileges: they only read.
/// </summary>
internal static class RemoteScripts
{
    public const string NoDevice = "meerkat-no-device";

    private const string SysClassNet = "/sys/class/net";

    // The card that carries the address the SSH connection came in on; where that is no card of its own, as a
    // VPN, the one of the default route. Behind a bridge or a bond the first card below it counts.
    // None of these texts may hold a single quote.
    private const string FindDevice = """
        export LC_ALL=C PATH="$PATH:/usr/sbin:/sbin"
        phys() {
            if [ -e "$net/$1/device" ]; then echo "$1"; return; fi
            for lower in "$net/$1"/lower_*; do
                name=${lower##*/lower_}
                if [ -e "$net/$name/device" ]; then echo "$name"; return; fi
            done
        }
        own=${SSH_CONNECTION% *}; own=${own##* }; own=${own%%\%*}
        dev=$(ip -o addr show 2>/dev/null | while read -r _ name _ address _; do
            if [ "${address%/*}" = "$own" ]; then echo "${name%@*}"; break; fi
        done)
        if [ -n "$dev" ]; then dev=$(phys "$dev"); fi
        if [ -z "$dev" ]; then
            dev=$(ip -4 route show default 2>/dev/null | { read -r line; set -- $line
                while [ $# -gt 1 ]; do
                    if [ "$1" = dev ]; then echo "$2"; break; fi
                    shift
                done; })
            if [ -n "$dev" ]; then dev=$(phys "$dev"); fi
        fi
        if [ -z "$dev" ]; then echo meerkat-no-device; exit 0; fi
        echo "dev=$dev"
        if [ -d "$net/$dev/wireless" ]; then echo wireless=1; fi
        """;

    private const string PrintMac = """
        echo "mac=$(cat "$net/$dev/address")"
        """;

    // ethtool only tells root how Wake-on-LAN is set; the rest are hints.
    private const string PrintWake = """
        ethtool "$dev" 2>/dev/null | while read -r line; do
            case "$line" in "Supports Wake-on:"*|"Wake-on:"*) echo "$line";; esac
        done
        if [ -r "$net/$dev/device/power/wakeup" ]; then echo "wakeup=$(cat "$net/$dev/device/power/wakeup")"; fi
        if command -v nmcli >/dev/null 2>&1; then
            connection=$(nmcli -g GENERAL.CONNECTION device show "$dev" 2>/dev/null)
            if [ -n "$connection" ]; then echo "nm=$(nmcli -g 802-3-ethernet.wake-on-lan connection show "$connection" 2>/dev/null)"; fi
        fi
        true
        """;

    public static string ReadMac(string sysClassNet = SysClassNet) => Wrap(sysClassNet, PrintMac);

    public static string CheckWake(string sysClassNet = SysClassNet) => Wrap(sysClassNet, PrintWake);

    private static string Wrap(string sysClassNet, string print) =>
        $"sh -c 'net={sysClassNet}\n{FindDevice}\n{print}'".Replace("\r", string.Empty, StringComparison.Ordinal);
}
