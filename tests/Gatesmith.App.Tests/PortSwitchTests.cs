namespace Gatesmith.App.Tests;

using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Gatesmith.App.ViewModels;
using Gatesmith.App.Views;
using Gatesmith.Device;

/// <summary>
/// Switching between converters: with two or more plugged in, the sidebar's status (the phone's port chip) opens a
/// menu of them, each with the reader read there this run, and picking one connects to it, ending the session open.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class PortSwitchTests(UiSession ui) : UiTest(ui)
{
    [Fact]
    public Task One_converter_offers_no_menu() => Run(temp =>
    {
        var (window, _, _) = Connect(temp);

        Named<Button>(window, "PortSwitch").IsEnabled.ShouldBeFalse();
        Named<Button>(window, "PortChip").IsVisible.ShouldBeFalse();
    });

    /// <summary>The converter left behind saying it was lost closes nothing: the connection is another one.</summary>
    [Fact]
    public Task A_loss_told_by_the_converter_left_behind_closes_nothing() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397, FakeReaderPorts.Other)
        {
            Readers = { ["COM7"] = new SimReader(SimReader.Z2) },
        };
        var (window, _) = Open(temp, ports: ports);
        Click(window, Named<Button>(window, "Connect"));
        var first = ports.Reader;
        var menu = OpenMenu(window, "PortSwitch");
        Click(TopLevel.GetTopLevel(menu)!, Item(menu, "USB serial converter on COM7"));

        first.Unplug();
        Dispatch();

        var vm = (MainViewModel)window.DataContext!;
        vm.Reader.Port.ShouldBe(FakeReaderPorts.Other);
        vm.Reader.Problem.ShouldBeNull();
    });

    [Fact]
    public Task Picking_another_converter_connects_to_it_and_ends_the_session_open() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397, FakeReaderPorts.Other)
        {
            Readers = { ["COM7"] = new SimReader(SimReader.Z2) },
        };
        var (window, vm) = Open(temp, ports: ports);
        Click(window, Named<Button>(window, "Connect"));
        var first = ports.Reader;

        var menu = OpenMenu(window, "PortSwitch");
        Named<TextBlock>(menu, "PortsHeading").Text.ShouldBe("2 converters plugged in");
        Items(menu).ShouldBe([
            ("Z-397 Guard on COM11", "Matrix-II MF-I, connected now"),
            ("USB serial converter on COM7", "Not read this run"),
        ]);
        foreach (var theme in EachTheme(window, vm))
        {
            Snapshot(TopLevel.GetTopLevel(menu)!, $"{theme}-English-port-menu");
        }

        Click(TopLevel.GetTopLevel(menu)!, Item(menu, "USB serial converter on COM7"));

        ports.Opened.ShouldBe(["COM11", "COM7"]);
        first.Closed.ShouldBeTrue();
        vm.Reader.Port.ShouldBe(FakeReaderPorts.Other);
        new SessionStore(temp.Path).List().Select(s => s.ExitCode).Order().ShouldBe([null, 0]);
        Named<Button>(window, "PortSwitch").Flyout.ShouldNotBeNull().IsOpen.ShouldBeFalse();

        menu = OpenMenu(window, "PortSwitch");
        var listed = Items(menu);
        listed[0].Detail.ShouldStartWith("Matrix-II MF-I, read at ");
        listed[1].ShouldBe(("USB serial converter on COM7", "Z-2 USB MF, connected now"));

        // The one connected: nothing happens.
        Click(TopLevel.GetTopLevel(menu)!, Item(menu, "USB serial converter on COM7"));
        ports.Opened.ShouldBe(["COM11", "COM7"]);
    });

    [Fact]
    public Task A_phone_shows_the_connected_port_as_a_chip_that_opens_the_menu() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397, FakeReaderPorts.Other);
        var (window, vm) = Open(temp, ports: ports);
        Resize(window, 400);
        var chip = Named<Button>(window, "PortChip");
        chip.IsVisible.ShouldBeFalse();

        Click(window, Named<Button>(window, "Connect"));

        chip.IsEffectivelyVisible.ShouldBeTrue();
        Texts(chip).ShouldContain("COM11");
        var menu = OpenMenu(window, "PortChip");
        Items(menu).Count.ShouldBe(2);
        Snapshot(window, "Light-English-phone-port-chip");
    });

    private static PortMenuView OpenMenu(Window window, string button)
    {
        var opener = Named<Button>(window, button);
        Click(window, opener);
        var menu = opener.Flyout.ShouldBeOfType<Flyout>().Content.ShouldBeOfType<PortMenuView>();
        menu.IsEffectivelyVisible.ShouldBeTrue();
        return menu;
    }

    private static List<(string Label, string Detail)> Items(PortMenuView menu) =>
    [
        .. menu.GetVisualDescendants().OfType<Button>()
            .Select(b => (AutomationProperties.GetName(b) ?? string.Empty, AutomationProperties.GetHelpText(b) ?? string.Empty)),
    ];

    private static Button Item(PortMenuView menu, string label) => Spoken<Button>(menu, label);
}
