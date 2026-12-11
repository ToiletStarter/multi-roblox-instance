using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MultiRobloxInstance.Services;

namespace MultiRobloxInstance;

public partial class MainWindow : Window
{
    private readonly string _robloxPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");
    private readonly MultiInstanceCoordinator _coordinator = new();
    private readonly ObservableCollection<RobloxClientSnapshot> _clients = [];
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private bool _cookieLockAcquired;
    private bool _clientCloseInProgress;

    public MainWindow()
    {
        InitializeComponent();
        ClientsList.ItemsSource = _clients;
        _refreshTimer.Tick += (_, _) => RefreshClients();
        _refreshTimer.Start();
        RefreshClients();
    }

    private void RefreshClients()
    {
        IReadOnlyList<RobloxClientSnapshot> activeClients = RobloxProcessService.GetActiveClients();

        foreach (RobloxClientSnapshot existing in _clients.ToArray())
        {
            if (!activeClients.Contains(existing))
            {
                _clients.Remove(existing);
            }
        }

        foreach (RobloxClientSnapshot active in activeClients)
        {
            if (!_clients.Contains(active))
            {
                _clients.Add(active);
            }
        }

        ActiveCount.Text = _clients.Count.ToString();
        EmptyState.Visibility = _clients.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        bool installed = Directory.Exists(_robloxPath);
        ModeButton.IsEnabled = _coordinator.IsEnabled || installed && _clients.Count == 0;
        ModeButton.Content = _coordinator.IsEnabled ? "Disable multi-instance" : "Enable multi-instance";

        if (_coordinator.IsEnabled)
        {
            StatusIndicator.Fill = (Brush)FindResource("SuccessBrush");
            StatusText.Text = _cookieLockAcquired ? "Multi-instance mode is on" : "Mode is on · teleport lock unavailable";
            InfoText.Text = _cookieLockAcquired
                ? "Keep this window open while you use Roblox. Close every client before turning the mode off."
                : "The instance lock is active, but the local teleport compatibility lock could not be applied.";
        }
        else if (!installed)
        {
            StatusIndicator.Fill = (Brush)FindResource("WarningBrush");
            StatusText.Text = "Roblox desktop client not found";
            InfoText.Text = "Install the Roblox desktop client first. The Microsoft Store client is not supported.";
        }
        else if (_clients.Count > 0)
        {
            StatusIndicator.Fill = (Brush)FindResource("WarningBrush");
            StatusText.Text = "Close Roblox before enabling";
            InfoText.Text = "Close all Roblox clients yourself, then enable the mode. Multi never closes them automatically.";
        }
        else
        {
            StatusIndicator.Fill = (Brush)FindResource("MutedBrush");
            StatusText.Text = "Ready to enable";
            InfoText.Text = "Enable the mode before opening clients. Use separate browser profiles or launchers for different accounts.";
        }
    }

    private void ModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_coordinator.IsEnabled)
        {
            if (RobloxProcessService.GetActiveClients().Count > 0)
            {
                MessageBox.Show(this, "Close all Roblox clients before turning off multi-instance mode.", "Clients are still open", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _coordinator.Disable();
            _cookieLockAcquired = false;
            RefreshClients();
            return;
        }

        if (RobloxProcessService.GetActiveClients().Count > 0)
        {
            MessageBox.Show(this, "Close all Roblox clients yourself before enabling. Multi will not close them for you.", "Roblox is open", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!_coordinator.TryEnable(out _cookieLockAcquired, out string message))
        {
            MessageBox.Show(this, message, "Could not enable multi-instance mode", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshClients();
            return;
        }

        RefreshClients();
        if (!_cookieLockAcquired)
        {
            MessageBox.Show(this, message, "Teleport compatibility is unavailable", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async void CloseClient_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not RobloxClientSnapshot client || !client.CanClose)
        {
            return;
        }

        MessageBoxResult confirmation = MessageBox.Show(
            this,
            $"Close Roblox client PID {client.ProcessId}? Unsaved work may be lost.",
            "Close Roblox client",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirmation != MessageBoxResult.Yes)
        {
            return;
        }

        _clientCloseInProgress = true;
        button.IsEnabled = false;

        try
        {
            (bool closed, string message) = await Task.Run(() =>
            {
                bool result = RobloxProcessService.TryClose(client, out string closeMessage);
                return (result, closeMessage);
            });

            if (!closed)
            {
                MessageBox.Show(this, message, "Client was not closed", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        finally
        {
            _clientCloseInProgress = false;
            button.IsEnabled = client.CanClose;
        }

        RefreshClients();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_clientCloseInProgress)
        {
            e.Cancel = true;
            MessageBox.Show(this, "Wait for the client close request to finish before exiting Multi.", "Close request in progress", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_coordinator.IsEnabled && RobloxProcessService.GetActiveClients().Count > 0)
        {
            MessageBoxResult confirmation = MessageBox.Show(
                this,
                "Roblox clients are still open. Exiting will release the instance lock and may end those sessions. Quit Multi anyway?",
                "Roblox clients are still running",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirmation != MessageBoxResult.Yes)
            {
                e.Cancel = true;
                return;
            }
        }

        _refreshTimer.Stop();
        _coordinator.Dispose();
    }
}
