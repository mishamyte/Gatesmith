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

        Texts(window).ShouldContain("No converter found");
        Named<Button>(window, "Connect").IsEffectivelyVisible.ShouldBeFalse();

        ports.Ports.Add(FakeReaderPorts.Z397);
        Click(window, Named<Button>(window, "LookAgain"));

        Texts(window).ShouldNotContain("No converter found");
        Named<TextBlock>(window, "PortName").Text.ShouldBe("Z-397 Guard converter");
        Named<TextBlock>(window, "PortWhere").Text.ShouldBe("Port COM11");
        CheckedRadios(window, "port").ShouldBeEmpty();
        ports.Opened.ShouldBeEmpty();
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

        connecting.ShouldBe("Reading the reader…");
        shown.ShouldBe((true, false, false));
        status.ShouldBe("Connecting…");
        Named<Border>(window, "ConnectCard").IsEffectivelyVisible.ShouldBeFalse();
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11");
        Named<TextBlock>(window, "Model").Text.ShouldBe("Matrix-II MF-I");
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

        kept.ShouldBe(["USB serial converter on COM7"]);
        CheckedRadios(window, "port").ShouldBe(["Z-397 Guard on COM11"]);
        ports.Opened.ShouldBeEmpty();
    });

    [Fact]
    public Task A_Z397_plugged_in_is_listed_and_connected_by_the_watch_unless_turned_off() => Run(temp =>
    {
        var ports = new FakeReaderPorts();
        var (window, vm) = Open(temp, ports: ports);
        ShowPreferences(window);
        Click(window, Named<ToggleSwitch>(window, "AutoConnect"));
        Store(temp).Load().Preferences.AutoConnect.ShouldBeFalse();
        ShowReader(window);

        ports.Ports.Add(FakeReaderPorts.Z397);
        Watch(vm);

        Named<TextBlock>(window, "PortName").Text.ShouldBe("Z-397 Guard converter");
        Named<TextBlock>(window, "WaitReason").Text.ShouldBe(
            "Connecting automatically is off, so Gatesmith waits for you.");
        ports.Opened.ShouldBeEmpty();

        // Turned on again from the reader page, where it says why it waits.
        Click(window, Named<Button>(window, "ConnectByItself"));
        Dispatch();
        Store(temp).Load().Preferences.AutoConnect.ShouldBeTrue();
        Watch(vm);

        ports.Opened.ShouldBe(["COM11"]);
        vm.Reader.Last.ShouldNotBeNull();
    });

    /// <summary>A Z-2 USB reader is its own converter: named so, and connected by the watch as a Z-397 is.</summary>
    [Fact]
    public Task A_Z2_USB_reader_plugged_in_is_named_and_connected_by_the_watch() => Run(temp =>
    {
        var ports = new FakeReaderPorts { Reader = new SimReader(SimReader.Z2) };
        var (window, vm) = Open(temp, ports: ports);

        ports.Ports.Add(FakeReaderPorts.Z2Usb);
        Watch(vm);

        ports.Opened.ShouldBe(["COM14"]);
        Named<TextBlock>(window, "Model").Text.ShouldBe("Z-2 USB MF");
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-2 USB reader on COM14");
        Click(window, Named<Button>(window, "Disconnect"));
        Named<TextBlock>(window, "PortName").Text.ShouldBe("Z-2 USB desktop reader");
        Named<TextBlock>(window, "WaitReason").Text.ShouldBe(
            "Gatesmith connects automatically once each time the converter is plugged in, so now it waits for you.");
    });

    [Fact]
    public Task Connecting_reads_the_reader_and_sends_nothing_else() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397);
        var (window, vm) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Named<TextBlock>(window, "Model").Text.ShouldBe("Matrix-II MF-I");
        Named<TextBlock>(window, "Firmware").Text.ShouldBe("Firmware 0.0.15");
        Named<HoldRow>(window, "ModeRow").Value.ShouldBe("Protected mode");
        Named<HoldRow>(window, "ModeRow").Detail.ShouldStartWith(
            "Only cards prepared with the reader's key work");
        Named<TextBlock>(window, "Port").Text.ShouldBe("Z-397 Guard on COM11");
        Named<TextBlock>(window, "ReadAt").Text.ShouldStartWith("Read at ");
        Named<Faceplate>(window, "Faceplate").Status.ShouldBe("Connected");
        Named<HoldRow>(window, "OutputRow").Value.ShouldBe("Factory settings");
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11");
        Named<Avalonia.Controls.Shapes.Ellipse>(window, "StatusDot").Classes.ShouldContain("connected");
        foreach (var c in ports.Reader.Commands)
        {
            ReadOnly.ShouldContain(c);
        }

        vm.IsConnected.ShouldBeTrue();
    });

    [Fact]
    public Task A_Z397_is_picked_first_and_the_port_picked_is_the_one_opened() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Other, FakeReaderPorts.Z397);
        var (window, _) = Open(temp, ports: ports);

        CheckedRadios(window, "port").ShouldBe(["Z-397 Guard on COM11"]);
        Click(window, Radio(window, "USB serial converter on COM7"));
        Click(window, Named<Button>(window, "Connect"));

        ports.Opened.ShouldBe(["COM7"]);
    });

    [Fact]
    public Task Technical_details_show_the_raw_identity() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);

        Named<SelectableTextBlock>(window, "Technical").IsVisible.ShouldBeFalse();
        vm.Preferences.SetTechnical(true);
        Dispatch();

        var technical = Named<SelectableTextBlock>(window, "Technical").Text;
        technical.ShouldNotBeNull().ShouldContain("28 0F 00 00 01");
        technical.ShouldNotBeNull().ShouldContain("2A status 55 01 00 00 00 A6");
        technical.ShouldNotBeNull().ShouldContain("USB 0403:1237");
    });

    /// <summary>
    /// The keyboard focus ring shows on an accent button, whose fill is the colour of Fluent's outer ring, and on
    /// the faceplate, which is that colour too in the light theme.
    /// </summary>
    [Fact]
    public Task Keyboard_focus_shows_on_an_accent_button_and_on_the_faceplate() => Run(temp =>
    {
        var (window, vm) = Open(temp, ports: new FakeReaderPorts(FakeReaderPorts.Z397));
        var connect = Named<Button>(window, "Connect");
        ShowsRing(connect);
        Click(window, connect);
        ShowsRing(Named<Button>(window, "Disconnect"));

        void ShowsRing(Button button)
        {
            TabFocus(button);
            foreach (var variant in EachTheme(window, vm))
            {
                AssertFocusRing(button, variant);
                Snapshot(window, $"{variant}-English-focus-{button.Name}");
            }
        }
    });

    /// <summary>
    /// The faceplate is dark in either theme, and in the light one the accent, which marks a selection, is the plate's
    /// own colour. So on the plate, in both themes, a selection is the plate's text colour, with its text in the
    /// plate's colour.
    /// </summary>
    [Fact]
    public Task A_selection_on_the_faceplate_stands_out_from_the_plate() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        vm.Preferences.SetTechnical(true);
        var text = Named<SelectableTextBlock>(window, "Technical");
        foreach (var variant in EachTheme(window, vm))
        {
            ColorOf(text.SelectionBrush).ShouldBe(Token(window, "Gs.PlateText", variant));
            ColorOf(text.SelectionForegroundBrush).ShouldBe(Token(window, "Gs.Plate", variant));
        }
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

        vm.Preferences.Current.AutoConnect.ShouldBeFalse();
        Named<NoticeCard>(window, "ConnectProblem").Text.ShouldStartWith(
            "Another program is using this port, such as Iron Logic's configurator or a terminal.");
        Named<TextBlock>(window, "Problem").Text.ShouldBeNull();
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11: port in use");
        vm.IsConnected.ShouldBeFalse();
        Named<Button>(window, "Connect").IsEffectivelyVisible.ShouldBeTrue();
        Named<BusyLabel>(window, "ConnectText").Shown.ShouldBe("Try now");

        ports.OpenFailure = null;
        Watch(vm);

        vm.IsConnected.ShouldBeTrue();
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard on COM11");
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

        Named<TextBlock>(window, "Status").Text.ShouldBe("No reader connected");
        Named<TextBlock>(window, "Problem").Text.ShouldBeNull();
        Named<Border>(window, "NoPorts").IsEffectivelyVisible.ShouldBeTrue();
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

        Named<TextBlock>(window, "Problem").Text.ShouldBe("The list of ports could not be read.");
        Named<Border>(window, "ConnectCard").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Fact]
    public Task An_unplugged_converter_disconnects_and_says_so() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);

        ports.Reader.Unplugged = true;
        Click(window, Named<Button>(window, "ReadAgain"));

        // The port is still listed, so the problem shows beside it, where Connect tries again.
        Named<NoticeCard>(window, "ConnectProblem").Text.ShouldBe("The converter was unplugged or the port closed.");
        vm.IsConnected.ShouldBeFalse();
        ports.Reader.Closed.ShouldBeTrue();
        Named<TextBlock>(window, "Status").Text.ShouldBe("No reader connected");
    });

    /// <summary>
    /// A converter unplugged while nothing runs closes the connection as its link says so, before any port watch, and
    /// the page says nothing was cut off.
    /// </summary>
    [Fact]
    public Task A_converter_unplugged_while_idle_disconnects_at_once() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);

        ports.Reader.Unplug();
        Dispatch();

        var notice = Named<NoticeCard>(window, "ConnectProblem");
        notice.Text.ShouldBe(
            "The converter was unplugged or its port closed while nothing was being changed, "
            + "so no change was cut off.");
        notice.Classes.ShouldContain("warn");
        vm.IsConnected.ShouldBeFalse();
        ports.Reader.Closed.ShouldBeTrue();
        new SessionStore(temp.Path).List().ShouldHaveSingleItem().ExitCode.ShouldBe(1);
    });

    [Fact]
    public Task Disconnecting_closes_the_port_and_ends_the_session() => Run(temp =>
    {
        var (window, vm, ports) = Connect(temp);

        Click(window, Named<Button>(window, "Disconnect"));

        vm.IsConnected.ShouldBeFalse();
        ports.Reader.Closed.ShouldBeTrue();
        new SessionStore(temp.Path).List().ShouldHaveSingleItem().ExitCode.ShouldBe(0);
    });

    [Fact]
    public Task A_reader_that_does_not_answer_shows_no_light_or_holdings_until_a_read_works() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397);
        ports.Reader.GarbleReads = true;
        var (window, _) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        var plate = Named<Faceplate>(window, "Faceplate");
        plate.Status.ShouldBe("Not read");
        plate.IsWaiting.ShouldBeTrue();
        Named<Border>(window, "Holds").IsEffectivelyVisible.ShouldBeFalse();
        Named<TextBlock>(window, "Problem").Text.ShouldStartWith("The reader's answer came garbled.");

        ports.Reader.GarbleReads = false;
        Click(window, Named<Button>(window, "ReadAgain"));

        plate.Status.ShouldBe("Connected");
        plate.IsWaiting.ShouldBeFalse();
        Named<Border>(window, "Holds").IsEffectivelyVisible.ShouldBeTrue();
    });

    /// <summary>
    /// The filters row names them as the Filters page's presets do, and leads there; Gatesmith does not update a
    /// Matrix-III NFC, so its firmware row says so and offers no update.
    /// </summary>
    [Fact]
    public Task The_filters_row_sums_them_up_and_the_firmware_row_says_what_gatesmith_cannot_update() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp, SimReader.NfcWithFilters());
        var filters = Named<HoldRow>(window, "FiltersRow");

        filters.Value.ShouldBe("Factory settings");
        filters.Detail.ShouldBeNull();
        Named<HoldRow>(window, "FirmwareRow").Detail.ShouldBe("Gatesmith can't update this reader yet.");
        Named<Button>(window, "UpdateFirmware").IsVisible.ShouldBeFalse();
        Click(window, Named<Button>(window, "SeeFilters"));
        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);
    });

    [Theory]
    [InlineData("00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00", "All off")]
    [InlineData(
        "00 00 10 00 00 00 02 00 00 00 00 00 00 00 30 34 00 00 00 00 00 00 00 00 00 00 00 00 00 00",
        "Custom: 6 of 15 on")]
    public Task The_filters_row_says_all_off_or_how_many_are_on(string body, string summary) => Run(temp =>
    {
        var nfc = new SimReader(SimReader.Nfc, SimReader.NfcParams) { Filters = "AA 55 " + body };
        var (window, _, _) = Connect(temp, nfc);

        Named<HoldRow>(window, "FiltersRow").Value.ShouldBe(summary);
    });

    [Fact]
    public Task The_firmware_row_of_a_reader_gatesmith_updates_leads_to_its_page() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);

        Named<HoldRow>(window, "FirmwareRow").Detail.ShouldBe("Updates come as .rom files from Iron Logic.");
        Click(window, Named<Button>(window, "UpdateFirmware"));

        vm.Current.ShouldBeSameAs(vm.FirmwareNav.Page);
    });

    /// <summary>
    /// With no converter found where one needs a driver, the page says where to get it; when the browser does not
    /// open, it gives the page to copy. Where none is needed, it says nothing of drivers.
    /// </summary>
    [Fact]
    public Task Where_a_converter_needs_a_driver_the_page_says_where_it_is() => Run(temp =>
    {
        var platform = new FakePlatform();
        var (window, _) = Open(temp, platform: platform);
        var driver = Named<StackPanel>(window, "Driver");

        driver.IsEffectivelyVisible.ShouldBeTrue();
        Click(window, Named<Button>(window, "GetDriver"));
        platform.Pages.ShouldBe([new Uri("https://www.ironlogic.ru/il_new.nsf/htm/ru_z397guard")]);
        Named<SelectableTextBlock>(window, "DriverProblem").IsEffectivelyVisible.ShouldBeFalse();

        platform.PagesFail = true;
        Click(window, Named<Button>(window, "GetDriver"));
        Named<SelectableTextBlock>(window, "DriverProblem").Text.ShouldBe(
            "The browser did not open. The driver is on this page: "
            + "https://www.ironlogic.ru/il_new.nsf/htm/ru_z397guard");
        Misfits(window).ShouldBeEmpty();
    });

    [Fact]
    public Task Where_no_driver_is_needed_the_page_says_nothing_of_drivers() => Run(temp =>
    {
        var (window, _) = Open(temp, platform: new FakePlatform { NeedsDriver = false });

        Named<Border>(window, "NoPorts").IsEffectivelyVisible.ShouldBeTrue();
        Named<StackPanel>(window, "Driver").IsEffectivelyVisible.ShouldBeFalse();
    });

    [Theory]
    [InlineData(false, "Not shown", "The Filters page says why.", "0.0.15")]
    [InlineData(
        true, "Custom: 5 of 15 on", "The reader sets them itself, by automatic setup in master mode.", "1.7.28")]
    public Task The_filters_row_says_when_they_are_not_shown_or_set_by_the_reader(
        bool cpz2, string value, string detail, string firmware) => Run(temp =>
    {
        var (window, _, _) = Connect(temp, cpz2 ? SimReader.Cpz2AutoSetting(SimReader.DefaultFilters) : null);
        var filters = Named<HoldRow>(window, "FiltersRow");

        filters.Value.ShouldBe(value);
        filters.Detail.ShouldBe(detail);
        Named<HoldRow>(window, "FirmwareRow").Value.ShouldBe(firmware);
    });

    [Fact]
    public Task Change_beside_what_the_reader_holds_opens_its_page() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);

        Click(window, Named<Button>(window, "ChangeSettings"));

        vm.Current.ShouldBeSameAs(vm.SettingsNav.Page);
        Checked(window).ShouldBe(["SettingsButton"]);
    });

    [Fact]
    public Task A_desktop_reader_is_read_and_leads_to_parameters_cards_only() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader(SimReader.Z2) };
        var (window, vm) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Named<TextBlock>(window, "Model").Text.ShouldBe("Z-2 USB MF");
        Named<NoticeCard>(window, "Note").Text.ShouldBe(
            "A desktop reader: Gatesmith reads it and makes parameters cards with it, but does not change its "
            + "settings.");
        ports.Reader.Commands.ShouldNotContain(Command.ReadParams);
        var filters = Named<HoldRow>(window, "FiltersRow");
        filters.Value.ShouldBe("Makes parameters cards");
        Named<Button>(window, "SeeFilters").IsVisible.ShouldBeFalse();
        Named<Button>(window, "UpdateFirmware").IsVisible.ShouldBeFalse();
        Snapshot(window, "Light-English-reader-z2");

        Click(window, Named<Button>(window, "MakeCard"));

        vm.Current.ShouldBeSameAs(vm.FiltersNav.Page);
        Named<StackPanel>(window, "CardEdit").IsEffectivelyVisible.ShouldBeTrue();
    });

    [Fact]
    public Task A_refused_parameter_read_is_told_apart_from_a_short_one() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader { ReadStatus = 0x02 } };
        var (window, _) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Named<NoticeCard>(window, "Note").Text.ShouldStartWith(
            "The reader refused to give its settings.");
        Named<TextBlock>(window, "Model").Text.ShouldBe("Matrix-II MF-I");
    });

    [Fact]
    public Task A_short_parameter_read_says_only_part_came() => Run(temp =>
    {
        var ports = new FakeReaderPorts(FakeReaderPorts.Z397) { Reader = new SimReader(parameters: "01") };
        var (window, _) = Open(temp, ports: ports);

        Click(window, Named<Button>(window, "Connect"));

        Named<NoticeCard>(window, "Note").Text.ShouldStartWith(
            "The reader sent only part of its settings.");
    });

    [Fact]
    public Task The_connected_page_is_all_Ukrainian() => Run(temp =>
    {
        Store(temp).Save(new AppPreferences(LanguageChoice.Ukrainian, ThemeChoice.Light, false));
        var (window, vm) = Open(temp, keepSaved: true, ports: new FakeReaderPorts(FakeReaderPorts.Z397));

        Click(window, Named<Button>(window, "Connect"));

        Named<TextBlock>(window, "Firmware").Text.ShouldBe("Прошивка 0.0.15");
        Named<HoldRow>(window, "ModeRow").Value.ShouldBe("Захищений режим");
        Named<TextBlock>(window, "Status").Text.ShouldBe("Z-397 Guard на COM11");
        Localizer.Instance["Reader_NoPorts"].ShouldBe("Конвертер не знайдено");
        vm.IsConnected.ShouldBeTrue();
    });

    [Fact]
    public Task Recent_changes_list_this_sessions_writes_and_lead_to_history() => Run(temp =>
    {
        var (window, vm, _) = Connect(temp);
        Named<Border>(window, "Recent").IsEffectivelyVisible.ShouldBeFalse();

        ChangeProtocol(window);
        ShowReader(window);

        Snapshot(window, "Light-English-reader-recent");
        var recent = Texts(Named<ItemsControl>(window, "RecentChanges"));
        recent.ShouldContain("Settings changed");
        recent.ShouldContain("Verified");
        Click(window, Named<Button>(window, "SeeAll"));
        vm.Current.ShouldBeSameAs(vm.HistoryNav.Page);
    });
}
