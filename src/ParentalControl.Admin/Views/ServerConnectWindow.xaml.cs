using System.ComponentModel;
using System.Windows;
using ParentalControl.Core.ServerSync;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Admin.Views;

/// <summary>
/// The dialog "Mit Server verbinden" (central-policy-server, design D7). The steps are in <see cref="ServerPairing"/>;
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
            StatusText.Text = "Der Pairing-Code ist nicht gültig. Er hat 10 Zeichen, zum Beispiel ABCDE-FGHJK.";
            return;
        }

        SetBusy(true, "Die Verbindung zum Server wird geprüft ...");
        try
        {
            // Step 1: the certificate, before the Pairing Code leaves the PC.
            var certificate = await ServerPairing.ProbeCertificateAsync(url, CancellationToken.None);
            byte[]? pin = null;
            if (!certificate.TrustedByOs)
            {
                var trust = MessageBox.Show(this,
                    "Windows vertraut dem Zertifikat dieses Servers nicht. Das ist normal für das selbst signierte Zertifikat des Servers.\n\n" +
                    $"Fingerabdruck des Zertifikats:\n{certificate.Fingerprint}\n\n" +
                    $"Inhaber: {certificate.Subject}\nGültig bis: {certificate.NotAfterUtc.ToLocalTime():dd.MM.yyyy}\n\n" +
                    "Vergleichen Sie den Fingerabdruck mit dem Fingerabdruck des Zertifikats in der Web-Verwaltung des Servers. " +
                    "Wählen Sie „Ja“ nur, wenn beide gleich sind. Der PC vertraut danach nur diesem Zertifikat.",
                    "Zertifikat bestätigen", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                if (trust != MessageBoxResult.Yes)
                {
                    StatusText.Text = "Abgebrochen. Der Pairing-Code wurde nicht gesendet, und es wurde nichts gespeichert.";
                    return;
                }
                pin = certificate.SpkiPin;
            }

            // Step 2: the Device Key and POST /api/pair.
            StatusText.Text = "Der Geräteschlüssel wird erstellt, und der PC meldet sich beim Server an ...";
            using var pending = await _pairing.StartAsync(url, code, pin, CancellationToken.None);

            // Step 3: the fingerprint of the Server Signing Key. Only a confirmation saves the Pairing.
            var confirm = MessageBox.Show(this,
                $"Der Server hat den PC als Gerät „{pending.DeviceId}“ angenommen.\n\n" +
                $"Fingerabdruck des Server-Signaturschlüssels:\n{pending.ServerKeyFingerprint}\n\n" +
                "Vergleichen Sie ihn mit dem Fingerabdruck in der Web-Verwaltung des Servers. Wählen Sie „Ja“ nur, wenn beide gleich sind. " +
                "Bei „Nein“ bleibt der PC im lokalen Modus, und es wird nichts gespeichert.",
                "Fingerabdruck bestätigen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes)
            {
                StatusText.Text = "Der Abbruch wird an den Server gesendet ...";
                var confirmed = await _pairing.CancelAsync(pending, CancellationToken.None);
                StatusText.Text = confirmed
                    ? "Abgebrochen. Der PC bleibt im lokalen Modus. Der Server hat das Gerät entfernt."
                    : "Abgebrochen. Der PC bleibt im lokalen Modus. Der Server hat den Abbruch nicht bestätigt: Entfernen Sie das Gerät in der Web-Verwaltung des Servers.";
                return;
            }

            StatusText.Text = "Die erste Revision wird angewendet ...";
            AppliedRevision = await _pairing.ConfirmAsync(pending, CancellationToken.None);
            MessageBox.Show(this,
                $"Dieser PC ist jetzt mit dem Server {url} verbunden (Revision {AppliedRevision}).\n\n" +
                "Der Dienst startet die Verbindung innerhalb von 30 Sekunden. Limits, Zeitpläne und Ausnahmen ändern Sie ab jetzt in der Web-Verwaltung des Servers.",
                "Verbunden", MessageBoxButton.OK, MessageBoxImage.Information);
            _busy = false;
            DialogResult = true;
        }
        catch (PairingException ex)
        {
            StatusText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Fehler: " + ex.Message;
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
