using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Power;
using Meerkat.Plugins.WakeOnLan.Programs;
using Meerkat.Plugins.WakeOnLan.Settings;
using Meerkat.Plugins.WakeOnLan.Waking;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class WakeAllTests
{
    [Fact]
    public async Task WakeAll_SendsToTheMachinesInTheOrderGiven()
    {
        var setup = Lab.Setup().Start();

        var result = await setup.Power.WakeAllAsync(Lab.Id);

        Assert.Equal((true, "Wake-on-LAN packets sent for pi, tower."), (result.Succeeded, result.Message));
        Assert.Equal(["102233445566", "AABBCCDDEEFF"], setup.Woken());
        Assert.Empty(setup.Programs.Started);
        Assert.Equal("Wake-on-LAN packets sent for pi, tower.", setup.Group().ReportText);
        Assert.False(setup.Group().HasProblems);
    }

    [Fact]
    public async Task WakeAll_GoesOnPastAMachineThatCannotBeWoken_AndSaysSo()
    {
        var setup = Lab.Setup(group => group.MachineIds = ["gone", "relay", "tower"], arrange: settings => settings.Machines[1].MacAddress = null).Start();

        var result = await setup.Power.WakeAllAsync(Lab.Id);

        Assert.False(result.Succeeded);
        Assert.Equal("Lab was not woken completely", result.Message);
        Assert.Equal(
            "Wake-on-LAN packets sent for tower.\nA machine of the group is no longer on the Machines page.\npi: No MAC address is entered.",
            result.Detail);
        Assert.Equal(["AABBCCDDEEFF"], setup.Woken());
        Assert.Equal("A machine of the group is no longer on the Machines page.\npi: No MAC address is entered.", setup.Group().ProblemsText);
    }

    [Fact]
    public async Task WakeAll_RunsTheWakeProgramAfterThePackets_AndWaitsForIt()
    {
        var setup = Lab.Setup(group => group.WakeProgram = Lab.Up).Start();
        var sentBefore = -1;
        setup.Programs.OnStart = _ => sentBefore = setup.Sender.Sent.Count;

        var waking = setup.Power.WakeAllAsync(Lab.Id);

        Assert.Equal(6, sentBefore);
        Assert.False(waking.IsCompleted);
        Assert.Equal("lab-up is running … 0:00", setup.Group().WakeRun.Text);
        Assert.Equal("Lab is being woken already.", setup.Power.WakeRefusal(Lab.Id));

        Assert.Single(setup.Programs.Started).Finish();
        var result = await waking;

        Assert.Equal(
            (true, "Wake-on-LAN packets sent for pi, tower. lab-up finished after 0:00 without reporting an error."),
            (result.Succeeded, result.Message));
        Assert.Null(setup.Power.WakeRefusal(Lab.Id));
    }

    [Fact]
    public async Task WakeAll_ReportsAWakeProgramThatFails()
    {
        var setup = Lab.Setup(group =>
        {
            group.MachineIds = [];
            group.WakeProgram = Lab.Up;
        }).Start();
        setup.Programs.OnStart = run => run.Finish(2, "no route");

        var result = await setup.Power.WakeAllAsync(Lab.Id);

        Assert.Equal((false, "lab-up failed with exit code 2 after 0:00."), (result.Succeeded, result.Detail));
        Assert.Empty(setup.Sender.Sent);
        Assert.False(setup.Group().HasReport);
        Assert.Equal(("lab-up failed with exit code 2 after 0:00.", "no route", true), (setup.Group().WakeRun.Text, setup.Group().WakeRun.Output, setup.Group().WakeRun.IsFailure));
        Assert.Equal("Waking Lab failed", Assert.Single(setup.Widget.Alerts).Title);
    }

    [Fact]
    public async Task WakeAll_ShowsHowManyAnswered()
    {
        var setup = Lab.Setup(waitSeconds: 20).Start();
        setup.Ssh.Respond = (target, _) => target.Address.StartsWith("pi", StringComparison.Ordinal) ? FakeSsh.Answer(0) : FakeSsh.NoAnswer;

        await setup.Power.WakeAllAsync(Lab.Id);

        Assert.Equal("0 of 2 answered, waiting for 2.", setup.Group().ProgressText);
        setup.Clock.Advance(TimeSpan.FromSeconds(7));
        Assert.Equal("1 of 2 answered, waiting for 1.", setup.Group().ProgressText);
        setup.Clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal("1 of 2 answered, no answer from tower.", setup.Group().ProgressText);

        // The card about the machine expires; what the group says stays true.
        setup.Clock.Advance(WakeService.AlertLifetime);
        setup.Group().ShowState();
        Assert.Equal("1 of 2 answered, no answer from tower.", setup.Group().ProgressText);
    }

    [Fact]
    public async Task WakeAll_DoesNotCountAsAnsweredWhatIsNoLongerWaitedFor()
    {
        var setup = Lab.Setup(waitSeconds: 20).Start();
        await setup.Power.WakeAllAsync(Lab.Id);

        setup.Service.StopWaiting("tower");
        setup.Service.StopAll();
        setup.Group().ShowState();

        Assert.Equal("0 of 2 answered, no longer waiting for 2.", setup.Group().ProgressText);
    }

    [Fact]
    public async Task WakeAll_WithNothingToWake_IsRefused()
    {
        var setup = Lab.Setup(group => group.MachineIds = []).Start();

        var result = await setup.Power.WakeAllAsync(Lab.Id);

        Assert.Equal((false, "Nothing is chosen to be woken for Lab."), (result.Succeeded, result.Message));
        Assert.False(setup.Group().CanWake);
    }
}

public class ShutdownTests
{
    [Fact]
    public void ShutDownAll_AsksFirst_AndRunsNothingUntilAgreedTo()
    {
        var setup = Lab.Setup().Start();
        var shutdown = setup.Group().Shutdown;
        Assert.True(shutdown.IsAvailable);

        shutdown.Ask();

        Assert.True(shutdown.IsAsking);
        Assert.Equal(("Shut down all of Lab?", "Runs on this computer: /opt/fake/lab-down", "Shut down"), (shutdown.Question, shutdown.Detail, shutdown.ConfirmText));
        Assert.Empty(setup.Programs.Started);

        shutdown.Cancel();
        shutdown.ConfirmCommand.Execute(null);

        Assert.False(shutdown.IsAsking);
        Assert.Empty(setup.Programs.Started);
    }

    [Fact]
    public void ShutDownAll_ShowsTheRunAndHowItEnded()
    {
        var setup = Lab.Setup().Start();
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        shutdown.ConfirmCommand.Execute(null);

        var run = Assert.Single(setup.Programs.Started);
        Assert.Equal(Lab.Down, run.Command);
        Assert.False(shutdown.IsAsking);
        Assert.False(shutdown.CanAsk);
        Assert.True(shutdown.Run.IsRunning);
        setup.Clock.Advance(TimeSpan.FromSeconds(65));
        Assert.Equal("lab-down is running … 1:05", shutdown.Run.Text);
        Assert.Equal(("Shut down", "Lab 1:05"), (setup.Widget.Status!.Label, setup.Widget.Status.Summary));

        run.Finish(0, "pi is off\ntower is off");

        Assert.Equal("lab-down finished after 1:05 without reporting an error.", shutdown.Run.Text);
        Assert.Equal("pi is off\ntower is off", shutdown.Run.Output);
        Assert.False(shutdown.Run.IsFailure);
        Assert.True(shutdown.CanAsk);
        Assert.Null(setup.Widget.Status);
        Assert.Empty(setup.Widget.Alerts);

        // The log names the program; what it wrote stays out of it.
        Assert.Equal("Shutting down: lab-down finished after 1:05 without reporting an error.", setup.Log[0].Text);
        Assert.Equal("Shutting down: started lab-down.", setup.Log[1].Text);

        shutdown.Run.DismissCommand.Execute(null);
        Assert.False(shutdown.Run.IsShown);
    }

    [Fact]
    public void AFailedShutdown_StaysAsFailedUntilDismissed()
    {
        var setup = Lab.Setup().Start();
        setup.Programs.OnStart = run => run.Finish(1, "tower still answers");
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        shutdown.ConfirmCommand.Execute(null);

        Assert.Equal(("lab-down failed with exit code 1 after 0:00.", true, "tower still answers"), (shutdown.Run.Text, shutdown.Run.IsFailure, shutdown.Run.Output));
        var alert = Assert.Single(setup.Widget.Alerts);
        Assert.Equal(("Shutting down Lab failed", true), (alert.Title, alert.Prominent));
        Assert.True(setup.Log[0].IsFailure);

        shutdown.Run.DismissCommand.Execute(null);
        Assert.Empty(setup.Widget.Alerts);
    }

    [Fact]
    public void AProgramThatCannotBeStarted_IsSaidSo()
    {
        var setup = Lab.Setup().Start();
        setup.Programs.Failure = new FileNotFoundException("There is no program at /opt/fake/lab-down.");
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        shutdown.ConfirmCommand.Execute(null);

        Assert.Equal(("lab-down could not be started.", true), (shutdown.Run.Text, shutdown.Run.IsFailure));
        Assert.Equal("There is no program at /opt/fake/lab-down.", shutdown.Run.Output);
        Assert.Single(setup.Log);
    }

    [Fact]
    public void TheCheck_IsShownWithTheQuestion_WhichCanBeAnsweredOnceItIsThere()
    {
        var setup = Lab.Setup(group => group.CheckProgram = Lab.Check).Start();
        var shutdown = setup.Group().Shutdown;

        shutdown.Ask();

        var check = Assert.Single(setup.Programs.Started);
        Assert.Equal(Lab.Check, check.Command);
        Assert.True(shutdown.IsChecking);
        Assert.False(shutdown.ConfirmCommand.CanExecute(null));
        shutdown.ConfirmCommand.Execute(null);
        Assert.Single(setup.Programs.Started);

        check.Finish(0, "tower: 1 job running");

        Assert.False(shutdown.IsChecking);
        Assert.Equal(("tower: 1 job running", null, "Shut down"), (shutdown.CheckOutput, shutdown.CheckProblem, shutdown.ConfirmText));

        shutdown.ConfirmCommand.Execute(null);

        Assert.Equal(Lab.Down, setup.Programs.Started[1].Command);
    }

    [Fact]
    public void ACheckThatFails_DoesNotPassForOne()
    {
        var setup = Lab.Setup(group => group.CheckProgram = Lab.Check).Start();
        setup.Programs.OnStart = run => run.Finish(3, "pi not reachable");
        var shutdown = setup.Group().Shutdown;

        shutdown.Ask();

        Assert.Equal(("The check failed with exit code 3.", "pi not reachable", "Shut down anyway"), (shutdown.CheckProblem, shutdown.CheckOutput, shutdown.ConfirmText));
        Assert.True(shutdown.ConfirmCommand.CanExecute(null));
    }

    [Fact]
    public void ACheckThatHangs_IsEndedAfterAWhile()
    {
        var setup = Lab.Setup(group => group.CheckProgram = Lab.Check).Start();
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        setup.Clock.Advance(ProgramService.CheckTimeout);

        Assert.True(Assert.Single(setup.Programs.Started).WasEnded);
        Assert.Equal(("The check did not finish within 0:30 and was ended.", "Shut down anyway"), (shutdown.CheckProblem, shutdown.ConfirmText));
        Assert.False(shutdown.IsChecking);
    }

    [Fact]
    public void WithdrawingTheQuestion_EndsItsCheck()
    {
        var setup = Lab.Setup(group => group.CheckProgram = Lab.Check).Start();
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        shutdown.Cancel();

        var check = Assert.Single(setup.Programs.Started);
        Assert.True(check.WasEnded);
        check.Finish(0, "late");
        Assert.Null(shutdown.CheckOutput);
        Assert.False(shutdown.IsAsking);
    }

    [Fact]
    public void ClosingThePanel_WithdrawsTheQuestion()
    {
        var setup = Lab.Setup().Start();
        setup.Overlay.Set(isVisible: true, isPanelOpen: true);
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        setup.Overlay.Set(isVisible: true, isPanelOpen: false);

        Assert.False(shutdown.IsAsking);
    }

    [Fact]
    public void AProgramChangedAfterTheQuestion_IsNotRun()
    {
        var setup = Lab.Setup().Start();
        var shutdown = setup.Group().Shutdown;
        shutdown.Ask();

        setup.Group().ShutdownArgumentsText = "everything";

        Assert.False(shutdown.IsAsking);
        var (refusal, run) = setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down);
        Assert.Equal("The shutdown program of Lab was changed after the question. Nothing was run; ask again.", refusal);
        Assert.Null(run);
        Assert.Empty(setup.Programs.Started);
    }

    [Fact]
    public async Task ShutDown_IsNotStartedTwice_NorWhileTheGroupIsWoken()
    {
        var setup = Lab.Setup(group => group.WakeProgram = Lab.Up).Start();
        var target = PowerTarget.Group(Lab.Id);
        var waking = setup.Power.WakeAllAsync(Lab.Id);

        Assert.Equal("Lab is still being woken. Shut it down when that is over.", setup.Power.StartShutdown(target, Lab.Down).Refusal);

        setup.Programs.Started[0].Finish();
        await waking;
        Assert.Null(setup.Power.StartShutdown(target, Lab.Down).Refusal);
        Assert.Equal("Lab is being shut down already.", setup.Power.StartShutdown(target, Lab.Down).Refusal);
        Assert.Equal("Lab is being shut down. Wake it when that is over.", setup.Power.WakeRefusal(Lab.Id));
        Assert.Equal(2, setup.Programs.Started.Count);
    }

    [Fact]
    public async Task ShuttingDown_EndsTheWaitingForItsMachines()
    {
        var setup = Lab.Setup(waitSeconds: 60).Start();
        await setup.Power.WakeAllAsync(Lab.Id);

        setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down);

        Assert.Empty(setup.Service.Jobs);
        Assert.False(setup.Group().HasReport);
    }

    [Fact]
    public void SwitchingTheWidgetOff_LeavesAShutdownRunning_AndStartsNoOther()
    {
        var setup = Lab.Setup().Start();
        setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down);

        setup.Widget.StopAsync(CancellationToken.None);

        var run = Assert.Single(setup.Programs.Started);
        Assert.False(run.WasEnded);
        Assert.Equal("The Wake-on-LAN widget is switched off.", setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down).Refusal);
        Assert.Empty(setup.Widget.Actions);
        run.Finish();
        Assert.Equal("Shutting down: lab-down finished after 0:00 without reporting an error.", setup.Log[0].Text);
    }
}

public class LeftOverTests
{
    [Fact]
    public void AFailureOfAGroupThatWasRemoved_RaisesNoCardThatCannotBeDismissed()
    {
        var setup = Lab.Setup().Start();
        setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down);
        setup.Group().RemoveCommand.Execute(null);

        Assert.Single(setup.Programs.Started).Finish(1);

        Assert.Empty(setup.Widget.Alerts);
        Assert.True(setup.Log[0].IsFailure);
    }

    [Fact]
    public void WhyTheGroupCouldNotBeWoken_GoesOnceItCan()
    {
        var setup = Lab.Setup().Start();
        setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down);

        setup.Group().WakeAllCommand.Execute(null);

        Assert.Equal("Lab is being shut down. Wake it when that is over.", setup.Group().Refusal);
        Assert.Empty(setup.Sender.Sent);
        Assert.Single(setup.Programs.Started).Finish();
        Assert.Null(setup.Group().Refusal);
    }

    [Fact]
    public void ActionSearch_LeavesOutWhatRunsAlready()
    {
        var setup = Lab.Setup().Start();

        setup.Power.StartShutdown(PowerTarget.Group(Lab.Id), Lab.Down);

        Assert.Empty(setup.Widget.Actions);
        Assert.Single(setup.Programs.Started).Finish();
        Assert.Equal(2, setup.Widget.Actions.Count);
    }
}

public class MachineShutdownTests
{
    private static readonly ProgramCommand TowerDown = new() { Program = "/opt/fake/lab-down", Arguments = ["tower"] };

    private static Setup Setup() => new Setup(configure: entry => entry.ShutdownProgram = TowerDown).Start();

    [Fact]
    public async Task Machine_WithAProgram_OffersToShutDownWhileItIsOn_AfterAsking()
    {
        var setup = Setup();
        Assert.Equal(["wake"], setup.Widget.GetMachineActions(new WidgetMachine("tower", "tower", IsOnline: false)).Select(action => action.Id));
        Assert.Empty(setup.Widget.GetMachineActions(new WidgetMachine("relay", "pi", IsOnline: true)));

        var actions = setup.Widget.GetMachineActions(new WidgetMachine("tower", "tower", IsOnline: true));

        Assert.Equal(["wake", "shutdown"], actions.Select(action => action.Id));
        var shutdown = actions[1];
        Assert.Equal(("Shut down …", "Shut down server", false), (shutdown.Title, shutdown.SearchTitle, shutdown.ShowOnOfflineCard));
        var confirmation = shutdown.Confirm!(null)!;
        Assert.Equal(("Shut down tower?", "Runs on this computer: /opt/fake/lab-down tower"), (confirmation.Question, confirmation.Detail));
        Assert.Empty(setup.Programs.Started);

        var running = shutdown.Run(null, CancellationToken.None);
        Assert.False(running.IsCompleted);
        Assert.Equal(["wake"], setup.Widget.GetMachineActions(new WidgetMachine("tower", "tower", IsOnline: true)).Select(action => action.Id));
        Assert.Single(setup.Programs.Started).Finish(4, "denied");
        var result = await running;

        Assert.Equal((false, "lab-down failed with exit code 4 after 0:00.", "denied"), (result.Succeeded, result.Message, result.Detail));
        Assert.Equal(TowerDown, setup.Programs.Started[0].Command);
        Assert.True(setup.Tower.Shutdown.Run.IsFailure);
    }

    [Fact]
    public async Task NoLongerWaitingForTheResult_LeavesTheProgramRunning()
    {
        var setup = Setup();
        using var cancellation = new CancellationTokenSource();
        var running = setup.Power.ShutDownAsync(PowerTarget.Machine("tower"), TowerDown, cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        Assert.False(Assert.Single(setup.Programs.Started).WasEnded);
        Assert.True(setup.Programs.Started.Count == 1 && setup.Widget.Programs.IsRunning("shutdown:machine:tower"));
    }

    [Fact]
    public void TheProgram_IsEnteredWithTheMachine_AndAFullPathOnly()
    {
        var setup = new Setup().Start();
        var tower = setup.Tower;

        tower.ShutdownProgramText = "lab-down";

        Assert.Equal("'lab-down' is not a full path such as /usr/local/bin/name or ~/.local/bin/name.", tower.Error);
        Assert.Null(setup.Stored().ShutdownProgram);
        Assert.False(tower.Shutdown.IsAvailable);

        setup.Programs.Missing.Add("~/bin/lab-down");
        tower.ShutdownProgramText = " ~/bin/lab-down ";
        tower.ShutdownArgumentsText = "tower\n\n two words \n";

        Assert.Equal(new ProgramCommand { Program = "~/bin/lab-down", Arguments = ["tower", "two words"] }, setup.Stored().ShutdownProgram);
        Assert.True(tower.Shutdown.IsAvailable);
        Assert.Equal("There is no program that can be run at ~/bin/lab-down.", tower.Shutdown.ProgramWarning);

        tower.ShutdownProgramText = "";
        Assert.Null(setup.Stored().ShutdownProgram);
        Assert.False(tower.Shutdown.IsAvailable);
    }
}

public class OfferTests
{
    [Fact]
    public async Task ActionSearch_OffersBothForAGroup_AndAsksBeforeShuttingDown()
    {
        var setup = Lab.Setup().Start();

        var actions = setup.Widget.Actions;

        Assert.Equal(["Wake all of Lab", "Shut down all of Lab"], actions.Select(action => action.Title));
        Assert.Equal(("wake-lab", "shutdown-lab", "2 machines"), (actions[0].Id, actions[1].Id, actions[0].Hint));
        Assert.Null(actions[0].Confirm);
        Assert.Equal("Shut down all of Lab?", actions[1].Confirm!(null)!.Question);
        Assert.Empty(setup.Programs.Started);

        var running = actions[1].Run(null, CancellationToken.None);
        Assert.False(running.IsCompleted);
        Assert.Single(setup.Programs.Started).Finish(0, "done");
        var result = await running;

        Assert.Equal((true, "lab-down finished after 0:00 without reporting an error."), (result.Succeeded, result.Message));
    }

    [Fact]
    public async Task ActionSearch_LeavesTheQuestionToTheTab_WhereThereIsACheck()
    {
        var setup = Lab.Setup(group => group.CheckProgram = Lab.Check).Start();
        var action = setup.Widget.Actions.Single(action => action.Id == "shutdown-lab");
        Assert.Null(action.Confirm);

        var result = await action.Run(null, CancellationToken.None);

        Assert.Equal(WidgetActionResult.Done, result);
        Assert.Equal(["wol"], setup.Overlay.Shown);
        Assert.True(setup.Group().Shutdown.IsAsking);
        Assert.Equal(Lab.Check, Assert.Single(setup.Programs.Started).Command);
    }

    [Fact]
    public void ActionSearch_OffersOnlyWhatCanBeDone()
    {
        var setup = Lab.Setup(group =>
        {
            group.MachineIds = [];
            group.ShutdownProgram = null;
        }).Start();

        Assert.Empty(setup.Widget.Actions);
        Assert.False(setup.Group().Shutdown.IsAvailable);
    }

    [Fact]
    public void Hotkeys_AreOfferedOnlyWhereSetUp()
    {
        Assert.Empty(Lab.Setup().Widget.Hotkeys);
    }

    [Fact]
    public void Hotkeys_WakeAtOnce_ButOnlyAskToShutDown()
    {
        var setup = Lab.Setup(group =>
        {
            group.WakeHotkey = "ctrl + alt + shift + w";
            group.ShutdownHotkey = "Alt+Ctrl+Shift+F9";
        }).Start();

        var hotkeys = setup.Widget.Hotkeys;

        Assert.Equal(["wake-lab", "shutdown-lab"], hotkeys.Select(hotkey => hotkey.Id));
        Assert.Equal(["Ctrl+Alt+Shift+W", "Ctrl+Alt+Shift+F9"], hotkeys.Select(hotkey => hotkey.DefaultGesture));

        hotkeys[1].Handler();

        Assert.Equal(["wol"], setup.Overlay.Shown);
        Assert.True(setup.Group().Shutdown.IsAsking);
        Assert.Empty(setup.Programs.Started);

        hotkeys[1].Handler();
        Assert.Empty(setup.Programs.Started);

        hotkeys[0].Handler();

        Assert.Equal(2, setup.Woken().Count);
        Assert.False(setup.Group().Shutdown.IsAsking);
    }
}

public class GroupSettingsTests
{
    [Fact]
    public void AGroup_IsAddedByName_AndMachinesAreChosenAndOrdered()
    {
        var setup = new Setup().Start();
        Assert.False(setup.ViewModel.HasGroups);
        Assert.False(setup.ViewModel.AddGroupCommand.CanExecute(null));

        setup.ViewModel.NewGroupName = " Lab ";
        setup.ViewModel.AddGroupCommand.Execute(null);

        var group = Assert.Single(setup.ViewModel.Groups);
        Assert.Equal(("Lab", "No machines chosen yet", string.Empty), (group.Name, group.MembersText, setup.ViewModel.NewGroupName));
        Assert.Equal(["tower", "pi"], group.Members.Select(member => member.Title));

        group.Members.Single(member => member.Id == "relay").IsMember = true;
        group.Members.Single(member => member.Id == "tower").IsMember = true;

        Assert.Equal("pi → tower", group.MembersText);
        Assert.Equal(["1. pi", "2. tower"], group.Members.Select(member => member.Title));
        Assert.Equal((false, true), (group.Members[0].CanMoveUp, group.Members[0].CanMoveDown));

        group.Members[1].MoveUpCommand.Execute(null);

        Assert.Equal("tower → pi", group.MembersText);
        Assert.Equal(["tower", "relay"], setup.Store.Load<WakeSettings>("wol").Groups.Single().MachineIds);

        group.Members[0].IsMember = false;
        Assert.Equal("pi", group.MembersText);
        Assert.Equal(["1. pi", "tower"], group.Members.Select(member => member.Title));
    }

    [Fact]
    public void WhatIsNotGood_IsNotStored()
    {
        var setup = Lab.Setup().Start();
        var group = setup.Group();

        group.ShutdownProgramText = "lab down";
        Assert.Equal("'lab down' is not a full path such as /usr/local/bin/name or ~/.local/bin/name.", group.Error);
        Assert.Equal(Lab.Down, setup.StoredGroup().ShutdownProgram);

        group.ShutdownProgramText = Lab.Down.Program;
        group.NameText = "  ";
        Assert.Equal("A group needs a name.", group.Error);

        group.NameText = "Cellar";
        group.ShutdownHotkeyText = "F9";
        Assert.StartsWith("A hotkey is", group.Error, StringComparison.Ordinal);
        group.ShutdownHotkeyText = "Ctrl+Alt+M";
        Assert.Equal("Ctrl+Alt+M is a hotkey of Meerkat itself.", group.Error);
        group.ShutdownHotkeyText = "Ctrl+Alt+Shift+Q";
        group.WakeHotkeyText = "alt+ctrl+shift+q";
        Assert.Equal("Every hotkey needs a combination of its own.", group.Error);
        group.WakeHotkeyText = "";

        Assert.Null(group.Error);
        Assert.Equal(("Cellar", "Ctrl+Alt+Shift+Q", null), (setup.StoredGroup().Name, setup.StoredGroup().ShutdownHotkey, setup.StoredGroup().WakeHotkey));
    }

    [Fact]
    public void ProgramsAndArguments_AreStoredAsTyped()
    {
        var setup = Lab.Setup(group => group.ShutdownProgram = null).Start();
        var group = setup.Group();

        group.ShutdownProgramText = "~/bin/lab-down";
        group.ShutdownArgumentsText = "a b\n$(x); rm";
        group.CheckProgramText = "/opt/fake/lab-down";
        group.CheckArgumentsText = "--check";
        group.WakeProgramText = "/opt/fake/lab-up";

        var stored = setup.StoredGroup();
        Assert.Equal(["a b", "$(x); rm"], stored.ShutdownProgram!.Arguments);
        Assert.Equal((Lab.Check, Lab.Up), (stored.CheckProgram, stored.WakeProgram));
        Assert.Equal("~/bin/lab-down \"a b\" \"$(x); rm\"", stored.ShutdownProgram.Display());
        Assert.True(group.Shutdown.IsAvailable);

        // Read anew, as at the next start.
        setup.Store.Reload();
        Assert.Equal(("~/bin/lab-down", "a b\n$(x); rm"), (group.ShutdownProgramText, group.ShutdownArgumentsText));
    }

    [Fact]
    public void AGroup_IsRemovedAfterAsking_AndItsMachinesStay()
    {
        var setup = Lab.Setup().Start();
        var group = setup.Group();

        group.AskToRemoveCommand.Execute(null);
        group.KeepCommand.Execute(null);
        Assert.False(group.IsRemoving);

        group.AskToRemoveCommand.Execute(null);
        group.RemoveCommand.Execute(null);

        Assert.Empty(setup.ViewModel.Groups);
        Assert.Empty(setup.Store.Load<WakeSettings>("wol").Groups);
        Assert.Equal(2, setup.ViewModel.Machines.Count);
        Assert.Empty(setup.Widget.Actions);
    }

    [Fact]
    public void SettingsWrittenByHand_AreBroughtIntoShape()
    {
        var store = new FakeStore();
        store.Settings["wol"] = """
            {"ServerAddressesTaken":true,"Machines":[{"MachineId":"tower","ShutdownProgram":{"Program":"  ","Arguments":null}}],
             "Groups":[null,{},{"Name":"Lab","MachineIds":["a","a","",null],"ShutdownProgram":{"Program":"/x","Arguments":null},"ShutdownHotkey":"nonsense"},
                       {"Id":"Lab","Name":"Twice"},{"Id":"b","MachineIds":null,"CheckProgram":{}}]}
            """;
        var source = new WakeSettingsSource(store, store);

        var groups = source.Groups;

        Assert.Equal(["Lab", "b"], groups.Select(group => group.Id));
        Assert.Equal(["a"], groups[0].MachineIds);
        Assert.Empty(groups[0].ShutdownProgram!.Arguments);
        Assert.Null(groups[0].ShutdownHotkey);
        Assert.Equal(("b", 0, null), (groups[1].Name, groups[1].MachineIds.Count, groups[1].CheckProgram));
        Assert.Null(source.For("tower").ShutdownProgram);
    }

    [Theory]
    [InlineData("Ctrl+Alt+L", "Ctrl+Alt+L")]
    [InlineData("win + control + 7", "Ctrl+Win+7")]
    [InlineData("Shift+F24", "Shift+F24")]
    [InlineData("L", null)]
    [InlineData("Ctrl+", null)]
    [InlineData("Ctrl+F25", null)]
    [InlineData("Ctrl+F01", null)]
    [InlineData("Ctrl+Space", null)]
    [InlineData("Hyper+L", null)]
    [InlineData(null, null)]
    public void Hotkeys_AreTakenOnlyInAFormMeerkatReads(string? typed, string? stored) => Assert.Equal(stored, HotkeyText.Normalize(typed));
}
