using System.Net.Sockets;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Net;
using Meerkat.Plugins.WakeOnLan.Waking;
using Meerkat.Ssh;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class WakingTests
{
    [Fact]
    public async Task Wake_SendsThePacketsAndSaysSo()
    {
        var setup = new Setup(configure: entry => entry.WaitSeconds = 0).Start();

        var result = await setup.Service.WakeAsync("tower", CancellationToken.None);

        Assert.Equal((true, "Wake-on-LAN packet sent to 255.255.255.255."), (result.Succeeded, result.Message));
        Assert.Equal(3, setup.Sender.Sent.Count);
        Assert.All(setup.Sender.Sent, sent =>
        {
            Assert.Equal("255.255.255.255:9", sent.Destination.ToString());
            Assert.Equal(102, sent.Packet.Length);
        });
        Assert.Equal([TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100)], setup.Clock.Pauses);
        Assert.Equal("Sent 3 magic packets for aa:bb:cc:dd:ee:ff to 255.255.255.255, port 9.", Assert.Single(setup.Log).Text);
        Assert.Null(setup.Service.JobFor("tower"));
        Assert.Empty(setup.Ssh.Calls);
    }

    [Fact]
    public async Task Wake_UsesWhatIsSetUpForTheMachine()
    {
        var setup = new Setup(configure: entry =>
        {
            entry.BroadcastAddress = "192.168.1.255";
            entry.Port = 7;
            entry.Packets = 1;
            entry.HasPassword = true;
            entry.WaitSeconds = 0;
        }).Start();
        setup.Store.Secrets["wol/secureon/tower"] = "01:23:45:67:89:ab";

        await setup.Service.WakeAsync("tower", CancellationToken.None);

        var sent = Assert.Single(setup.Sender.Sent);
        Assert.Equal("192.168.1.255:7", sent.Destination.ToString());
        Assert.Equal("0123456789AB", Convert.ToHexString(sent.Packet[102..]));
        var line = Assert.Single(setup.Log).Text;
        Assert.Equal("Sent 1 magic packet for aa:bb:cc:dd:ee:ff with the SecureOn password to 192.168.1.255, port 7.", line);
        Assert.DoesNotContain("89:ab", line, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null, false, "No MAC address is entered.")]
    [InlineData("aa:bb", null, false, "'aa:bb' is not a MAC address.")]
    [InlineData(Setup.Mac, "192.168.1", false, "'192.168.1' is not a broadcast address.")]
    [InlineData(Setup.Mac, null, true, "The SecureOn password is not in the secret store; enter it again.")]
    public async Task Wake_SaysWhyNothingWasSent(string? mac, string? broadcast, bool hasPassword, string problem)
    {
        var setup = new Setup(mac, entry =>
        {
            entry.BroadcastAddress = broadcast;
            entry.HasPassword = hasPassword;
        }).Start();

        var result = await setup.Service.WakeAsync("tower", CancellationToken.None);

        Assert.Equal((false, "tower could not be woken", problem), (result.Succeeded, result.Message, result.Detail));
        Assert.Empty(setup.Sender.Sent);
        Assert.Null(setup.Service.JobFor("tower"));
        Assert.True(Assert.Single(setup.Log).IsFailure);
    }

    [Fact]
    public async Task Wake_ReportsANetworkThatDoesNotTakeThePacket()
    {
        var setup = new Setup().Start();
        setup.Sender.Failure = new SocketException((int)SocketError.NetworkUnreachable);

        var result = await setup.Service.WakeAsync("tower", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(setup.Sender.Failure.Message, result.Detail);
        Assert.Null(setup.Service.JobFor("tower"));
    }

    [Fact]
    public async Task Waiting_ShowsItsProgressUntilTheMachineAnswers()
    {
        var setup = new Setup().Start();
        var changes = 0;
        setup.Widget.StatusChanged += (_, _) => changes++;
        await setup.Service.WakeAsync("tower", CancellationToken.None);
        var job = setup.Service.JobFor("tower")!;
        Assert.Equal(new WidgetStatus("Wake", "tower 0:00", WidgetSeverity.Ok), setup.Widget.Status);

        setup.Clock.Advance(TimeSpan.FromSeconds(12));

        Assert.Equal((WakeJobState.Waiting, TimeSpan.FromSeconds(12)), (job.State, job.Elapsed));
        Assert.Equal("tower 0:12", setup.Widget.Status!.Summary);
        Assert.Equal("Waiting for tower to answer … 0:12 of 2:00", setup.Tower.ProgressText);
        Assert.Equal(10, setup.Tower.Progress);
        Assert.True(changes >= 12);
        Assert.Equal(2, setup.Ssh.Calls.Count);
        Assert.All(setup.Ssh.Calls, call =>
        {
            Assert.Equal(("tower.example.internal", "exit", HostKeyPolicy.Strict), (call.Target.Address, call.Command, call.Policy));
        });

        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(0);
        setup.Clock.Advance(TimeSpan.FromSeconds(10));
        await job.Completion;

        Assert.Equal(WakeJobState.Up, job.State);
        Assert.Null(setup.Widget.Status);
        Assert.Empty(setup.Widget.Alerts);
        Assert.False(setup.Tower.IsWaiting);
        Assert.Equal("tower answered 0:16 after the packet.", setup.Tower.Outcome);
        Assert.Equal("Answered 0:16 after the packet.", setup.Log[0].Text);

        setup.Tower.DismissOutcomeCommand.Execute(null);
        Assert.Null(setup.Tower.Outcome);
    }

    [Theory]
    [InlineData(255, "meerkat@tower: Permission denied (publickey).")]
    [InlineData(255, "Host key verification failed.")]
    [InlineData(1, "'exit' is not recognized")]
    public async Task Waiting_CountsAnyAnswerAsUp(int exitCode, string error)
    {
        var setup = new Setup().Start();
        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(exitCode, error: error);
        await setup.Service.WakeAsync("tower", CancellationToken.None);

        setup.Clock.Advance(TimeSpan.FromSeconds(7));

        Assert.Equal(WakeJobState.Up, setup.Service.JobFor("tower")!.State);
    }

    [Fact]
    public async Task Waiting_GivesUpAfterTheTimeSetAndRaisesACardThatGoesAgain()
    {
        var setup = new Setup(configure: entry => entry.WaitSeconds = 30).Start();
        await setup.Service.WakeAsync("tower", CancellationToken.None);

        setup.Clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Empty(setup.Widget.Alerts);
        setup.Clock.Advance(TimeSpan.FromSeconds(1));

        var alert = Assert.Single(setup.Widget.Alerts);
        Assert.Equal(
            (WidgetSeverity.Warning, "tower did not come up", "No answer over SSH within 0:30 of the Wake-on-LAN packet.", true),
            (alert.Severity, alert.Title, alert.Detail, alert.Prominent));
        Assert.Null(setup.Widget.Status);
        Assert.True(setup.Tower.IsOutcomeFailure);
        var checks = setup.Ssh.Calls.Count;

        // Nothing more is asked once given up, and the card does not stay for ever.
        setup.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(checks, setup.Ssh.Calls.Count);
        Assert.Single(setup.Widget.Alerts);
        setup.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Empty(setup.Widget.Alerts);
    }

    [Fact]
    public async Task Waiting_CanBeStopped_AndANewAttemptReplacesTheOld()
    {
        var setup = new Setup().Start();
        await setup.Service.WakeAsync("tower", CancellationToken.None);
        var first = setup.Service.JobFor("tower")!;
        setup.Clock.Advance(TimeSpan.FromSeconds(3));

        await setup.Service.WakeAsync("tower", CancellationToken.None);
        var second = setup.Service.JobFor("tower")!;
        Assert.NotSame(first, second);
        await first.Completion;

        setup.Tower.StopWaitingCommand.Execute(null);
        await second.Completion;

        Assert.Equal(WakeJobState.Stopped, second.State);
        Assert.Equal("Stopped waiting.", setup.Tower.Outcome);
        setup.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Empty(setup.Ssh.Calls);
        Assert.Empty(setup.Widget.Alerts);
    }

    [Fact]
    public async Task SwitchingTheWidgetOff_EndsTheWaitingAndTheOffer()
    {
        var setup = new Setup().Start();
        await setup.Service.WakeAsync("tower", CancellationToken.None);
        var job = setup.Service.JobFor("tower")!;

        await setup.Widget.StopAsync(CancellationToken.None);
        await job.Completion;

        Assert.Empty(setup.Service.Jobs);
        Assert.Null(setup.Widget.Status);
        Assert.Empty(((IOverlayWidget)setup.Widget).GetMachineActions(new WidgetMachine("tower", "tower", false)));
    }

    [Fact]
    public async Task TestPacket_IsSentWithoutWaiting()
    {
        var setup = new Setup().Start();

        var result = await setup.Service.SendTestAsync("tower", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("Sent 3 magic packets for aa:bb:cc:dd:ee:ff to 255.255.255.255, port 9. Whether the machine got it cannot be told from here.", result.Message);
        Assert.Equal(3, setup.Sender.Sent.Count);
        Assert.Null(setup.Service.JobFor("tower"));
        Assert.StartsWith("Test: Sent 3", Assert.Single(setup.Log).Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Relay_IsToldToSendOverSsh()
    {
        var setup = new Setup(configure: entry =>
        {
            entry.RelayMachineId = "relay";
            entry.BroadcastAddress = "192.168.1.255";
            entry.WaitSeconds = 0;
        }).Start();
        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(0, RelayCommand.SentMarker + "\n");

        var result = await setup.Service.WakeAsync("tower", CancellationToken.None);

        Assert.Equal("Wake-on-LAN packet sent to 192.168.1.255 through pi.", result.Message);
        var call = Assert.Single(setup.Ssh.Calls);
        Assert.Equal(("pi.example.internal", HostKeyPolicy.Strict), (call.Target.Address, call.Policy));
        Assert.StartsWith("python3 -c '", call.Command, StringComparison.Ordinal);
        Assert.EndsWith(" 192.168.1.255 9 3 100", call.Command, StringComparison.Ordinal);
        Assert.Empty(setup.Sender.Sent);
    }

    [Theory]
    [InlineData(255, "ssh: connect to host pi port 22: Connection timed out", "The relay pi could not be reached: SSH timeout")]
    [InlineData(127, "sh: python3: not found", "python3 was not found on the relay pi.")]
    [InlineData(1, "Traceback\nOSError: [Errno 101] Network is unreachable", "The relay pi could not send the packet: OSError: [Errno 101] Network is unreachable")]
    public async Task Relay_ThatFails_SaysWhy(int exitCode, string error, string problem)
    {
        var setup = new Setup(configure: entry => entry.RelayMachineId = "relay").Start();
        setup.Ssh.Respond = (_, _) => FakeSsh.Answer(exitCode, error: error);

        var result = await setup.Service.WakeAsync("tower", CancellationToken.None);

        Assert.Equal((false, problem), (result.Succeeded, result.Detail));
        Assert.Null(setup.Service.JobFor("tower"));
    }

    [Theory]
    [InlineData("tower", false, "A machine cannot be its own relay.")]
    [InlineData("gone", false, "The relay is no longer on the Machines page.")]
    [InlineData("relay", true, "A SecureOn password cannot be sent through a relay: it would show there in the process list.")]
    public async Task Relay_IsNotUsedWhereItMustNotBe(string relay, bool hasPassword, string problem)
    {
        var setup = new Setup(configure: entry =>
        {
            entry.RelayMachineId = relay;
            entry.HasPassword = hasPassword;
        }).Start();
        setup.Store.Secrets["wol/secureon/tower"] = "01:23:45:67:89:ab";

        var result = await setup.Service.WakeAsync("tower", CancellationToken.None);

        Assert.Equal(problem, result.Detail);
        Assert.Empty(setup.Ssh.Calls);
        Assert.Empty(setup.Sender.Sent);
    }

    [Fact]
    public async Task MachineAction_IsOfferedForAKnownAddressAndWakes()
    {
        var setup = new Setup();
        IOverlayWidget widget = setup.Widget;
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("tower", "tower", false)));
        var changes = 0;
        widget.StatusChanged += (_, _) => changes++;

        setup.Start();

        // Widgets that show machines asked before; they are told to ask again.
        Assert.True(changes > 0);
        Assert.Empty(widget.GetMachineActions(new WidgetMachine("relay", "pi", false)));
        Assert.Single(widget.GetMachineActions(new WidgetMachine("tower", "tower", true)));
        var action = Assert.Single(widget.GetMachineActions(new WidgetMachine("tower", "tower", false)));
        Assert.Equal(
            ("wake", "Wake", "Wake server", true, null, null),
            (action.Id, action.Title, action.SearchTitle, action.ShowOnOfflineCard, action.Confirm, action.Chooser));

        var result = await action.Run(null, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(3, setup.Sender.Sent.Count);
    }

    [Fact]
    public void Log_IsKeptInAFileOfBoundedSize()
    {
        var folder = Directory.CreateTempSubdirectory("wol-log-").FullName;
        var path = Path.Combine(folder, "state", "wakeonlan.log");
        var clock = new ManualClock();
        var log = new WakeLog(path, clock);
        for (var index = 0; index < 2000; index++)
        {
            log.Add("tower", $"entry {index}\twith\nbreaks", isFailure: index == 1999);
        }

        var read = new WakeLog(path, clock);

        Assert.True(new FileInfo(path).Length <= 66 * 1024);
        Assert.Equal(("tower", "entry 1999 with breaks", true), (read.Entries[0].Machine, read.Entries[0].Text, read.Entries[0].IsFailure));
        Assert.InRange(read.Entries.Count, 100, 200);
        Directory.Delete(folder, recursive: true);
    }
}
