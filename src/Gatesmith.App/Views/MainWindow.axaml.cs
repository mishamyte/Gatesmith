namespace Gatesmith.App.Views;

using Avalonia.Controls;
using Gatesmith.App.ViewModels;

/// <summary>
/// The desktop window. Closing it during an update asks first (<see cref="MainViewModel.MayClose"/>); it closes once
/// the shell says it may (<see cref="MainViewModel.ReadyToClose"/>).
/// </summary>
public partial class MainWindow : Window
{
    private MainViewModel? shell;
    private bool mayClose;

    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>Closes without asking the shell, as once it said the app may close.</summary>
    internal void CloseWithoutAsking()
    {
        mayClose = true;
        Close();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (shell is not null)
        {
            shell.ReadyToClose -= CloseNow;
        }

        shell = DataContext as MainViewModel;
        if (shell is not null)
        {
            shell.ReadyToClose += CloseNow;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (!mayClose && shell is not null && !shell.MayClose())
        {
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    private void CloseNow(object? sender, EventArgs e) => CloseWithoutAsking();
}
