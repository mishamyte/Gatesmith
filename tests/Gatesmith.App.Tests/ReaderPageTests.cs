namespace Gatesmith.App.Tests;

using Avalonia.Controls;
using Gatesmith.App.Controls;
using Gatesmith.App.Localization;
using Gatesmith.App.Preferences;
using Gatesmith.Device;
using Gatesmith.Protocol;

/// <summary>
/// The reader page in a headless window with a simulated reader: finding the converter, connecting (which only
/// reads), what the reader is, the problems a port or a reader can have, and the tasks that lead on.
/// </summary>
[Collection(UiCollection.Name)]
public sealed class ReaderPageTests(UiSession ui) : UiTest(ui)
{
    /// <summary>The requests that only read: identity, parameters, filters.</summary>
    private static readonly byte[] ReadOnly = [Command.Version, Command.ReadParams, Command.ReadFilters];

    [Fact]
    public Task Without_a_converter_it_says_so_and_looks_again_when_asked() => Run(temp =>
    {
        var ports = new FakeReaderPorts();
        var (window, _) = Open(temp, ports: ports);

        Assert.Contains("No converter found", Texts(window));
        Assert.False(Named<Button>(window, "Connect").IsEffectivelyVisible);

        ports.Ports.Add(FakeReaderPorts.Z397);
        Click(window, Named<Button>(window, "LookAgain"));

        Assert.DoesNotContain("No converter found", Texts(window));
        Assert.Equal("Z-397 Guard converter", Named<TextBlock>(window, "PortName").Text);
        Assert.Equal("Port COM11", Named<TextBlock>(window, "PortWhere").Text);
        Assert.Empty(CheckedRadios(window, "port"));
        Assert.Empty(ports.Opened);
    });

    [Fact]
    public Task Connecting_says_it_reads_on_the_converter_card_until_the_first_read_ends() => Run(temp =>
    {
        var gate = new TaskCompletionSource();
        var (window, _, _) = Connect(temp, new SimReader { Gate = gate.Task });
        Dispatch();
        var connecting = Named<BusyLabel>(window, "ConnectText").Shown;
        var shown = (Named<Border>(window, "ConnectCard").IsEffectivelyVisible,
            Named<Button>(window, "Connect").IsEffectivelyEnabled,
            Named<Faceplate>(window, "Faceplate").IsEffectivelyVisible);
        var status = Named<TextBlock>(window, "Status").Text;
        Snapshot(window, "Light-English-reader-connecting");
        gate.SetResult();
        Dispatch();

        Assert.Equal("Reading the reader…", connecting);
        Assert.Equal((true, false, false), shown);
        Assert.Equal("Connecting…", status);
        Assert.False(Named<Border>(window, "ConnectCard").IsEffectivelyVisible);
        Assert.Equal("Z-397 Guard on COM11", Named<TextBlock>(window, "Status").Text);
        Assert.Equal("Matrix-II MF-I", Named<TextBlock>(window, "Model").Text);
    });

    [Fact]
    public Task A_watch_keeps_the_port_the_user_picked_while_it_is_there() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false, AutoConnect: false));
        var ports = new FakeReaderPorts(FakeReaderPorts.Other, FakeReaderPorts.Z397);
        var (window, vm) = Open(temp, keepSaved: true, ports: ports);
        Click(window, Radio(window, "USB serial converter on COM7"));

        ports.Ports.Add(FakeReaderPorts.Other with { Name = "COM8" });
        Watch(vm);
        var kept = CheckedRadios(window, "port");
        ports.Ports.Remove(FakeReaderPorts.Other);
        Watch(vm);

        Assert.Equal(["USB serial converter on COM7"], kept);
        Assert.Equal(["Z-397 Guard on COM11"], CheckedRadios(window, "port"));
        Assert.Empty(ports.Opened);
    });

    [Fact]
    public Task A_Z397_plugged_in_is_listed_and_connected_by_the_watch_unless_turned_off() => Run(temp =>
    {
        var ports = new FakeReaderPorts();
        var (window, vm) = Open(temp, ports: ports);
        ShowPreferences(window);
        Click(window, Named<ToggleSwitch>(window, "AutoConnect"));
        Assert.False(Store(temp).Load().Preferences.AutoConnect);
        ShowReader(window);

        ports.Ports.Add(FakeReaderPorts.Z397);
        Watch(vm);

        Assert.Equal("Z-397 Guard converter", Named<TextBlock>(window, "PortName").Text);
        Assert.Equal(
            "Connecting automatically is off, so Gatesmith waits for you.",
            Named<TextBlock>(window, "WaitReason").Text);
        Assert.Empty(ports.Opened);

        // Turned on again from the reader page, where it says why it waits.
        Click(window, Named<Button>(window, "ConnectByItself"));
        Dispatch();
        Assert.True(Store(temp).Load().Preferences.AutoConnect);
        Watch(vm);

        Assert.Equal(["COM11"], ports.Opened);
        Assert.NotNull(vm.Reader.Last);
    });

    [Fact]
    public Task Connecting_reads_the_reader_and_sends_nothing_else() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397);
        var (window, vm) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Assert.Equal("Matrix-II MF-I", Named<TextBlock>(window, "Model").Text);
        Assert.Equal("Firmware 0.0.15", Named<TextBlock>(window, "Firmware").Text);
        Assert.Equal("Protected mode", Named<HoldRow>(window, "ModeRow").Value);
        Assert.StartsWith("Only cards prepared with the reader's key work", Named<HoldRow>(window, "ModeRow").Detail);
        Assert.Equal("Z-397 Guard on COM11", Named<TextBlock>(window, "Port").Text);
        Assert.StartsWith("Read at ", Named<TextBlock>(window, "ReadAt").Text);
        Assert.Equal("Connected", Named<Faceplate>(window, "Faceplate").Status);
        Assert.Equal("Factory settings", Named<HoldRow>(window, "OutputRow").Value);
        Assert.Equal("Z-397 Guard on COM11", Named<TextBlock>(window, "Status").Text);
        Assert.Contains("connected", Named<Avalonia.Controls.Shapes.Ellipse>(window, "StatusDot").Classes);
        Assert.All(ports.Reader.Commands, c => Assert.Contains(c, ReadOnly));
        Assert.True(vm.IsConnected);
    });

    [Fact]
    public Task A_Z397_is_picked_first_and_the_port_picked_is_the_one_opened() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Other, FakeReaderPorts.Z397);
        var (window, _) = Open(temp, ports: ports);

        Assert.Equal(["Z-397 Guard on COM11"], CheckedRadios(window, "port"));
        Click(window, Radio(window, "USB serial converter on COM7"));
        Click(window, Named<Button>(window, "Connect"));

        Assert.Equal(["COM7"], ports.Opened);
    });

    [Fact]
    public Task Technical_details_show_the_raw_identity() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);

        Assert.False(Named<SelectableTextBlock>(window, "Technical").IsVisible);
        vm.Preferences.SetTechnical(true);
        Dispatch();

        var technical = Named<SelectableTextBlock>(window, "Technical").Text;
        Assert.Contains("28 0F 00 00 01", technical);
        Assert.Contains("2A status 55 01 00 00 00 A6", technical);
        Assert.Contains("USB 0403:1237", technical);
    });

    /// <summary>
    /// A port another program holds is explained beside the ports and named in the status; once the program lets it
    /// go, the next watch connects without a click, automatic connection off or not: the user asked for it.
    /// </summary>
    [Fact]
    public Task A_busy_port_is_explained_beside_the_ports_and_connects_once_free() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397)
        {
            OpenFailure = new DeviceException(ErrorCode.PortBusy, "COM11 is in use by another program"),
        };
        Store(temp).Save(new AppPreferences(LanguageChoice.English, ThemeChoice.Light, false, AutoConnect: false));
        var (window, vm) = Open(temp, keepSaved: true, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Assert.False(vm.Preferences.Current.AutoConnect);
        Assert.StartsWith(
            "Another program is using this port, such as Iron Logic's configurator or a terminal.",
            Named<NoticeCard>(window, "ConnectProblem").Text);
        Assert.Null(Named<TextBlock>(window, "Problem").Text);
        Assert.Equal("Z-397 Guard on COM11: port in use", Named<TextBlock>(window, "Status").Text);
        Assert.False(vm.IsConnected);
        Assert.True(Named<Button>(window, "Connect").IsEffectivelyVisible);
        Assert.Equal("Try now", Named<BusyLabel>(window, "ConnectText").Shown);

        ports.OpenFailure = null;
        Watch(vm);

        Assert.True(vm.IsConnected);
        Assert.Equal("Z-397 Guard on COM11", Named<TextBlock>(window, "Status").Text);
    });

    /// <summary>A busy port unplugged is not waited for: its promise to connect goes, and its status too.</summary>
    [Fact]
    public Task A_busy_port_unplugged_drops_its_problem_and_status() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397);
        ports.Held.Add("COM11");
        var (window, vm) = Open(temp, ports: ports);
        Click(window, Named<Button>(window, "Connect"));

        ports.Ports.Clear();
        Watch(vm);

        Assert.Equal("No reader connected", Named<TextBlock>(window, "Status").Text);
        Assert.Null(Named<TextBlock>(window, "Problem").Text);
        Assert.True(Named<Border>(window, "NoPorts").IsEffectivelyVisible);
    });

    /// <summary>A problem with no ports to offer shows at the top of the page.</summary>
    [Fact]
    public Task A_problem_without_ports_to_offer_shows_at_the_top() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397)
        {
            ListFailure = new DeviceException(ErrorCode.PortError, "the registry is busy"),
        };
        var (window, _) = Open(temp, ports: ports);

        Assert.Equal("The list of ports could not be read.", Named<TextBlock>(window, "Problem").Text);
        Assert.False(Named<Border>(window, "ConnectCard").IsEffectivelyVisible);
    });

    [Fact]
    public Task An_unplugged_converter_disconnects_and_says_so() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);

        ports.Reader.Unplugged = true;
        Click(window, Named<Button>(window, "ReadAgain"));

        // The port is still listed, so the problem shows beside it, where Connect tries again.
        Assert.Equal(
            "The converter was unplugged or the port closed.", Named<NoticeCard>(window, "ConnectProblem").Text);
        Assert.False(vm.IsConnected);
        Assert.True(ports.Reader.Closed);
        Assert.Equal("No reader connected", Named<TextBlock>(window, "Status").Text);
    });

    [Fact]
    public Task Disconnecting_closes_the_port_and_ends_the_session() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);

        Click(window, Named<Button>(window, "Disconnect"));

        Assert.False(vm.IsConnected);
        Assert.True(ports.Reader.Closed);
        Assert.Equal(0, Assert.Single(new SessionStore(temp.Path).List()).ExitCode);
    });

    [Fact]
    public Task A_reader_that_does_not_answer_shows_no_light_or_holdings_until_a_read_works() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397);
        ports.Reader.GarbleReads = true;
        var (window, _) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        var plate = Named<Faceplate>(window, "Faceplate");
        Assert.Equal("Not read", plate.Status);
        Assert.True(plate.IsWaiting);
        Assert.False(Named<Border>(window, "Holds").IsEffectivelyVisible);
        Assert.StartsWith("The reader's answer came garbled.", Named<TextBlock>(window, "Problem").Text);

        ports.Reader.GarbleReads = false;
        Click(window, Named<Button>(window, "ReadAgain"));

        Assert.Equal("Connected", plate.Status);
        Assert.False(plate.IsWaiting);
        Assert.True(Named<Border>(window, "Holds").IsEffectivelyVisible);
    });

    [Fact]
    public Task The_filters_and_firmware_rows_sum_them_up_and_lead_to_their_pages() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, SimReader.NfcWithFilters());
        var filters = Named<HoldRow>(window, "FiltersRow");

        Assert.Equal("8 on, 9 off", filters.Value);
        Assert.Null(filters.Detail);
        Click(window, Named<Button>(window, "SeeFilters"));
        Assert.Same(vm.FiltersNav.Page, vm.Current);

        ShowReader(window);
        Click(window, Named<Button>(window, "UpdateFirmware"));
        Assert.Same(vm.FirmwareNav.Page, vm.Current);
    });

    [Theory]
    [InlineData(false, "Not shown", "The Filters page says why.", "0.0.15")]
    [InlineData(true, "6 on, 11 off", "The reader sets them itself, by automatic setup in master mode.", "1.7.28")]
    public Task The_filters_row_says_when_they_are_not_shown_or_set_by_the_reader(
        bool cpz2, string value, string detail, string firmware) => Run(temp =>
    {
        var (window, _, _) = Connect(temp, cpz2 ? SimReader.Cpz2AutoSetting(SimReader.DefaultFilters) : null);
        var filters = Named<HoldRow>(window, "FiltersRow");

        Assert.Equal(value, filters.Value);
        Assert.Equal(detail, filters.Detail);
        Assert.Equal(firmware, Named<HoldRow>(window, "FirmwareRow").Value);
    });

    [Fact]
    public Task Change_beside_what_the_reader_holds_opens_its_page() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);

        Click(window, Named<Button>(window, "ChangeSettings"));

        Assert.Same(vm.SettingsNav.Page, vm.Current);
        Assert.Equal(["SettingsButton"], Checked(window));
    });

    [Fact]
    public Task A_desktop_reader_is_read_and_leads_to_parameters_cards_only() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader(SimReader.Z2) };
        var (window, vm) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Assert.Equal("Z-2 USB MF", Named<TextBlock>(window, "Model").Text);
        Assert.Equal(
            "A desktop reader: Gatesmith reads it and makes parameters cards with it, but does not change its "
            + "settings.",
            Named<NoticeCard>(window, "Note").Text);
        Assert.DoesNotContain(Command.ReadParams, ports.Reader.Commands);
        var filters = Named<HoldRow>(window, "FiltersRow");
        Assert.Equal("Makes parameters cards", filters.Value);
        Assert.False(Named<Button>(window, "SeeFilters").IsVisible);
        Assert.False(Named<Button>(window, "UpdateFirmware").IsVisible);
        Snapshot(window, "Light-English-reader-z2");

        Click(window, Named<Button>(window, "MakeCard"));

        Assert.Same(vm.FiltersNav.Page, vm.Current);
        Assert.True(Named<StackPanel>(window, "CardEdit").IsEffectivelyVisible);
    });

    [Fact]
    public Task A_refused_parameter_read_is_told_apart_from_a_short_one() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader { ReadStatus = 0x02 } };
        var (window, _) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Assert.StartsWith("The reader refused to give its settings.", Named<NoticeCard>(window, "Note").Text);
        Assert.Equal("Matrix-II MF-I", Named<TextBlock>(window, "Model").Text);
    });

    [Fact]
    public Task A_short_parameter_read_says_only_part_came() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader(parameters: "01") };
        var (window, _) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Assert.StartsWith("The reader sent only part of its settings.", Named<NoticeCard>(window, "Note").Text);
    });

    [Fact]
    public Task The_connected_page_is_all_Ukrainian() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.Ukrainian, ThemeChoice.Light, false));
        var (window, vm) = Open(temp, keepSaved: true, ports: new FakeReaderPorts(FakeReaderPorts.Z397));

        Click(window, Named<Button>(window, "Connect"));

        Assert.Equal("Прошивка 0.0.15", Named<TextBlock>(window, "Firmware").Text);
        Assert.Equal("Захищений режим", Named<HoldRow>(window, "ModeRow").Value);
        Assert.Equal("Z-397 Guard на COM11", Named<TextBlock>(window, "Status").Text);
        Assert.Equal("Конвертер не знайдено", Localizer.Instance["Reader_NoPorts"]);
        Assert.True(vm.IsConnected);
    });

    [Fact]
    public Task Recent_changes_list_this_sessions_writes_and_lead_to_history() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        Assert.False(Named<Border>(window, "Recent").IsEffectivelyVisible);

        ChangeProtocol(window);
        ShowReader(window);

        Snapshot(window, "Light-English-reader-recent");
        var recent = Texts(Named<ItemsControl>(window, "RecentChanges"));
        Assert.Contains("Settings changed", recent);
        Assert.Contains("Verified", recent);
        Click(window, Named<Button>(window, "SeeAll"));
        Assert.Same(vm.HistoryNav.Page, vm.Current);
    });
}
