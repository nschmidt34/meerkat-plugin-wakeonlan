using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Meerkat.Abstractions;
using Meerkat.Plugins.WakeOnLan.Views;

namespace Meerkat.Plugins.WakeOnLan.Tests;

public class ViewTests
{
    [Fact]
    public Task Tab_ShowsTheMachinesAndWakesOnAClick() => Headless.Run(async () =>
    {
        var setup = new Setup();
        await setup.Widget.StartAsync(CancellationToken.None);
        var window = Headless.Show(new StackPanel { Children = { setup.Widget.HeaderView, setup.Widget.View } });

        var cards = window.All<MachineCardView>().ToList();
        Assert.Equal(2, cards.Count);
        Assert.False(cards[0].Classed<StackPanel>("configuration").IsVisible);
        Assert.True(cards[0].Classed<Button>("wake").IsEffectivelyEnabled);
        Assert.False(cards[1].Classed<Button>("wake").IsEffectivelyEnabled);
        Assert.False(window.Classed<StackPanel>("empty").IsVisible);

        window.Click(cards[0].Classed<Button>("wake"));

        Assert.Equal(3, setup.Sender.Sent.Count);
        Assert.True(cards[0].Classed<StackPanel>("progress").IsVisible);
        setup.Clock.Advance(TimeSpan.FromSeconds(2), Headless.Settle);
        Headless.Settle();
        Assert.Equal("Waiting for tower to answer … 0:02 of 2:00", cards[0].Classed<TextBlock>("progressText").Text);
        Assert.True(window.Classed<StackPanel>("log").IsVisible);

        window.Click(cards[0].Classed<Button>("stop"));

        Assert.False(cards[0].Classed<StackPanel>("progress").IsVisible);
        Assert.Equal("Stopped waiting.", cards[0].Classed<TextBlock>("outcome").Text);
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Configure_OpensTheFields_WhichStoreWhatIsTypedWhenLeft() => Headless.Run(async () =>
    {
        var setup = new Setup(mac: null);
        await setup.Widget.StartAsync(CancellationToken.None);
        var window = Headless.Show(setup.Widget.View);
        var card = window.All<MachineCardView>().First();

        window.Click(card.Classed<ToggleButton>("configure"));

        Assert.True(card.Classed<StackPanel>("configuration").IsVisible);
        var mac = card.Classed<TextBox>("macAddress");
        mac.Focus();
        mac.Text = "aa:bb:cc:dd:ee:ff";
        Assert.Null(setup.Stored().MacAddress);
        card.Classed<TextBox>("port").Focus();
        Headless.Settle();

        Assert.Equal("aa:bb:cc:dd:ee:ff", setup.Stored().MacAddress);
        Assert.True(card.Classed<Button>("wake").IsEffectivelyEnabled);
        Assert.True(card.Classed<Button>("test").IsEffectivelyEnabled);

        window.Click(card.Classed<Button>("test"));

        Assert.True(card.Classed<Border>("noteBox").IsVisible);
        Assert.StartsWith("Sent 3 magic packets", card.Classed<TextBlock>("note").Text, StringComparison.Ordinal);
        window.Click(card.Classed<Button>("dismissNote"));
        Assert.False(card.Classed<Border>("noteBox").IsVisible);
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Settings_ShowTheSameMachinesWithoutAWakeButton() => Headless.Run(async () =>
    {
        var setup = new Setup();
        await setup.Widget.StartAsync(CancellationToken.None);
        var window = Headless.Show(setup.Widget.SettingsPage.CreateView());

        var card = window.All<MachineCardView>().First();

        Assert.False(card.Classed<Button>("wake").IsVisible);
        window.Click(card.Classed<ToggleButton>("configure"));
        Assert.Equal(Setup.Mac, card.Classed<TextBox>("macAddress").Text);
        Assert.Equal("This computer", ((ViewModels.RelayChoice)card.Classed<ComboBox>("relay").SelectedItem!).Title);
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task WithoutMachines_TheTabPointsToWhereTheyAreEntered() => Headless.Run(async () =>
    {
        var setup = new Setup();
        setup.Machines.Remove("tower");
        setup.Machines.Remove("relay");
        await setup.Widget.StartAsync(CancellationToken.None);

        var window = Headless.Show(setup.Widget.View);

        Assert.True(window.Classed<StackPanel>("empty").IsVisible);
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Icon_IsInTheThemeFont() => Headless.Run(() => Assert.Equal("", ((IOverlayWidget)new Setup().Widget).Icon));

    [Fact]
    public Task GroupCard_WakesAll_AndShutsDownOnlyAfterTheSecondClick() => Headless.Run(async () =>
    {
        var setup = Lab.Setup(group => group.CheckProgram = Lab.Check);
        await setup.Widget.StartAsync(CancellationToken.None);
        var window = Headless.Show(setup.Widget.View);
        var card = window.All<GroupCardView>().Single();
        Assert.Equal("pi → tower", card.Classed<TextBlock>("members").Text);
        Assert.False(card.Classed<Border>("confirmation").IsVisible);

        window.Click(card.Classed<Button>("wakeAll"));

        Assert.Equal(6, setup.Sender.Sent.Count);
        Assert.Equal("Wake-on-LAN packets sent for pi, tower.", card.Classed<TextBlock>("reportText").Text);

        window.Click(card.Classed<Button>("shutdownAll"));

        Assert.True(card.Classed<Border>("confirmation").IsVisible);
        Assert.True(card.Classed<TextBlock>("checking").IsVisible);
        Assert.False(card.Classed<Button>("confirm").IsEffectivelyEnabled);
        window.Click(card.Classed<Button>("confirm"));
        Assert.Single(setup.Programs.Started);

        setup.Programs.Started[0].Finish(0, "tower: 1 job running");
        Headless.Settle();
        Assert.Equal("tower: 1 job running", card.Classed<SelectableTextBlock>("checkOutput").Text);

        window.Click(card.Classed<Button>("confirm"));

        Assert.Equal(Lab.Down, setup.Programs.Started[1].Command);
        Assert.False(card.Classed<Border>("confirmation").IsVisible);
        Assert.False(card.Classed<Button>("shutdownAll").IsEffectivelyEnabled);

        setup.Programs.Started[1].Finish(1, "tower still answers");
        Headless.Settle();

        var run = card.All<ProgramRunView>().Single(view => view.Classed<StackPanel>("programRun").IsVisible);
        Assert.Equal("lab-down failed with exit code 1 after 0:00.", run.Classed<TextBlock>("runText").Text);
        Assert.Equal("tower still answers", run.Classed<SelectableTextBlock>("runOutput").Text);
        Assert.True(card.Classed<Button>("shutdownAll").IsEffectivelyEnabled);
        window.Click(run.Classed<Button>("dismissRun"));
        Assert.False(run.Classed<StackPanel>("programRun").IsVisible);
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task MachineCard_ShutsDownAfterAsking() => Headless.Run(async () =>
    {
        var setup = new Setup(configure: entry => entry.ShutdownProgram = Lab.Down);
        await setup.Widget.StartAsync(CancellationToken.None);
        var window = Headless.Show(setup.Widget.View);
        var cards = window.All<MachineCardView>().ToList();
        Assert.True(cards[0].Classed<Button>("shutdown").IsVisible);
        Assert.False(cards[1].Classed<Button>("shutdown").IsVisible);
        Assert.Empty(window.All<GroupCardView>());

        window.Click(cards[0].Classed<Button>("shutdown"));

        Assert.Equal("Shut down tower?", cards[0].Classed<TextBlock>("question").Text);
        Assert.Empty(setup.Programs.Started);
        window.Click(cards[0].Classed<Button>("cancel"));
        Assert.False(cards[0].Classed<Border>("confirmation").IsVisible);
        window.Click(cards[0].Classed<Button>("shutdown"));
        window.Click(cards[0].Classed<Button>("confirm"));

        Assert.Single(setup.Programs.Started);
        await setup.Widget.StopAsync(CancellationToken.None);
    });

    [Fact]
    public Task Settings_EditGroups_AndNothingIsWokenOrShutDownThere() => Headless.Run(async () =>
    {
        var setup = Lab.Setup(arrange: settings => settings.Machines[0].ShutdownProgram = Lab.Down);
        await setup.Widget.StartAsync(CancellationToken.None);
        var window = Headless.Show(setup.Widget.SettingsPage.CreateView(), 640, 1800);
        var group = window.All<GroupSettingsView>().Single();

        Assert.All(window.All<Button>().Where(button => button.Classes.Contains("shutdown") || button.Classes.Contains("wake")),
            button => Assert.False(button.IsEffectivelyVisible));
        Assert.All(window.All<ShutdownView>(), view => Assert.False(view.IsEffectivelyVisible));
        Assert.Equal(Fake.Program("lab-down"), group.Classed<TextBox>("shutdownProgram").Text);

        var boxes = group.All<CheckBox>().ToList();
        Assert.Equal(["1. pi", "2. tower"], boxes.Select(box => box.Content));
        window.Click(group.All<Button>().First(button => button.Classes.Contains("down") && button.IsEffectivelyEnabled));
        Assert.Equal(["tower", "relay"], setup.StoredGroup().MachineIds);

        window.Click(group.All<CheckBox>().Single(box => box.Content as string == "2. pi"));
        Headless.Settle();
        Assert.Equal(["tower"], setup.StoredGroup().MachineIds);
        Assert.Equal([("1. tower", true), ("pi", false)], group.All<CheckBox>().Select(box => ((string)box.Content!, box.IsChecked == true)));

        var path = group.Classed<TextBox>("checkProgram");
        path.Focus();
        path.Text = Fake.Program("lab-check");
        group.Classed<TextBox>("groupName").Focus();
        Headless.Settle();
        Assert.Equal(Fake.Program("lab-check"), setup.StoredGroup().CheckProgram?.Program);

        window.Classed<TextBox>("newGroupName").Text = "Desk";
        Headless.Settle();
        window.Click(window.Classed<Button>("addGroup"));
        Assert.Equal(2, window.All<GroupSettingsView>().Count());
        Assert.Empty(setup.Programs.Started);
        Assert.Empty(setup.Sender.Sent);
        await setup.Widget.StopAsync(CancellationToken.None);
    });
}
