using System.ComponentModel;
using System.Windows;
using ParentalControl.Core.ServerSync;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Admin.Views;

/// <summary>
/// The dialog "Connect to server" (central-policy-server, design D7). The steps are in <see cref="ServerPairing"/>;
/// this window holds only the UI state and the two confirmations of the parent: the certificate of a server that
/// Windows does not trust (trust on first use), and the fingerprint of the Server Signing Key.
/// </summary>
public partial class ServerConnectWindow : Window
{
    private readonly ServerPairing _pairing = new();
    private bool _busy;

    public ServerConnectWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => AddressBox.Focus();
    }

    /// <summary>The applied revision after a successful Pairing.</summary>
    public long? AppliedRevision { get; private set; }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
            return;
        if (!ServerPairing.TryNormalizeServerUrl(AddressBox.Text, out var url, out var urlError))
        {
            StatusText.Text = urlError;
            return;
        }
        if (!PairingCode.TryNormalize(CodeBox.Text, out var code))
        {
            StatusText.Text = ServerPairing.PairingCodeNotValid;
            return;
        }

        SetBusy(true, "Checking the connection to the server ...");
        try
        {
            // Step 1: the certificate, before the Pairing Code leaves the PC.
            var certificate = await ServerPairing.ProbeCertificateAsync(url, CancellationToken.None);
            byte[]? pin = null;
            if (!certificate.TrustedByOs)
            {
                var trust = MessageBox.Show(this,
                    "Windows does not trust the certificate of this server. This is normal for the self-signed certificate of the Policy Server.\n\n" +
                    $"Fingerprint of the certificate:\n{certificate.Fingerprint}\n\n" +
                    $"Subject: {certificate.Subject}\nValid until: {certificate.NotAfterUtc.ToLocalTime():yyyy-MM-dd}\n\n" +
                    "Compare the fingerprint with the fingerprint of the certificate in the web admin of the Policy Server. " +
                    "Select \"Yes\" only if the two are equal. After that, the PC trusts only this certificate.",
                    "Confirm the certificate", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (trust != MessageBoxResult.Yes)
                {
                    StatusText.Text = "Cancelled. The Pairing Code was not sent, and nothing was saved.";
                    return;
                }
                pin = certificate.SpkiPin;
            }

            // Step 2: the Device Key and POST /api/pair.
            StatusText.Text = "Creating the Device Key and registering the PC with the server ...";
            using var pending = await _pairing.StartAsync(url, code, pin, CancellationToken.None);

            // Step 3: the fingerprint of the Server Signing Key. Only a confirmation saves the Pairing.
            var confirm = MessageBox.Show(this,
                $"The server accepted the PC as the device \"{pending.DeviceId}\".\n\n" +
                $"Fingerprint of the Server Signing Key:\n{pending.ServerKeyFingerprint}\n\n" +
                "Compare it with the fingerprint in the web admin of the Policy Server. Select \"Yes\" only if the two are equal. " +
                "If you select \"No\", the PC stays in Local Mode, and nothing is saved.",
                "Confirm the fingerprint", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes)
            {
                StatusText.Text = "Sending the cancel to the server ...";
                var confirmed = await _pairing.CancelAsync(pending, CancellationToken.None);
                StatusText.Text = confirmed
                    ? "Cancelled. The PC stays in Local Mode. The server removed the device."
                    : "Cancelled. The PC stays in Local Mode. The server did not confirm the cancel: remove the device in the web admin of the Policy Server.";
                return;
            }

            StatusText.Text = "Applying the first revision ...";
            AppliedRevision = await _pairing.ConfirmAsync(pending, CancellationToken.None);
            MessageBox.Show(this,
                $"This PC is now connected to the server {url} (revision {AppliedRevision}).\n\n" +
                "The service starts the connection within 30 seconds. From now on, change the limits, the schedules and the exceptions in the web admin of the Policy Server.",
                "Connected", MessageBoxButton.OK, MessageBoxImage.Information);
            _busy = false;
            DialogResult = true;
        }
        catch (PairingException ex)
        {
            StatusText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Error: " + ex.Message;
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (!_busy)
            Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // A running step holds the new Device Key; it ends with a confirmation, a cancel or an error.
        if (_busy)
            e.Cancel = true;
        base.OnClosing(e);
    }

    private void SetBusy(bool busy, string? status)
    {
        _busy = busy;
        ConnectButton.IsEnabled = !busy;
        CloseButton.IsEnabled = !busy;
        AddressBox.IsEnabled = !busy;
        CodeBox.IsEnabled = !busy;
        Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (status is not null)
            StatusText.Text = status;
    }
}
