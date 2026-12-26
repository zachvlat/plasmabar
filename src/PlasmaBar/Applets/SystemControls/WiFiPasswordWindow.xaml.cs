using System.Windows;
using PlasmaBar.Interop;

namespace PlasmaBar.Applets.SystemControls;

/// <summary>Asks for a Wi-Fi password and stays open until it works or is cancelled.</summary>
public partial class WiFiPasswordWindow : Window
{
    private readonly Func<string, Task<string?>> _connect;

    /// <param name="network">Name shown to the user.</param>
    /// <param name="connect">Tries a password; returns null on success, else an explanation.</param>
    public WiFiPasswordWindow(string network, Func<string, Task<string?>> connect)
    {
        _connect = connect;
        InitializeComponent();
        Prompt.Text = $"Password for \u201C{network}\u201D";
        SourceInitialized += (_, _) => DwmApi.MatchTitleBarToTheme(this);
        Loaded += (_, _) =>
        {
            Activate();
            Password.Focus();
        };
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private async void OnConnect(object sender, RoutedEventArgs e)
    {
        if (Password.Password.Length < 8)
        {
            Message.Text = "Wi-Fi passwords have at least 8 characters.";
            return;
        }

        ConnectButton.IsEnabled = false;
        Message.Text = "Connecting…";
        string? error = await _connect(Password.Password);
        ConnectButton.IsEnabled = true;

        if (error is null)
        {
            Close();
            return;
        }

        Message.Text = error;
        Password.SelectAll();
        Password.Focus();
    }
}
