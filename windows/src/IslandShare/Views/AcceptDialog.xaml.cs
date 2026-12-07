using System.Windows;
using IslandShare.Services;

namespace IslandShare.Views;

public partial class AcceptDialog : Window
{
    public bool TrustDevice => TrustBox.IsChecked == true;

    public AcceptDialog(IncomingTransferEventArgs args)
    {
        InitializeComponent();
        var total = args.Files.Sum(f => f.Size);
        TitleText.Text = $"Receber {args.Files.Count} arquivo(s)?";
        SenderText.Text = $"{args.Sender.Alias} ({args.Sender.DeviceModel ?? "aparelho"}) quer enviar " +
                          $"{FormatSize(total)} para este PC.";
        FingerprintText.Text = "Impressão digital do aparelho: " + args.Sender.Fingerprint +
                               "\nConfira com a impressão mostrada no celular na primeira vez.";
        KnownText.Text = args.IsKnownDevice
            ? "Aparelho já conhecido (visto antes nesta rede)."
            : "Primeira vez deste aparelho — confira a impressão digital antes de aceitar.";
        foreach (var f in args.Files)
            FilesList.Items.Add($"{f.FileName} — {FormatSize(f.Size)}");
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024.0:F1} MB",
        _ => $"{bytes / 1024.0 / 1024.0 / 1024.0:F2} GB",
    };

    private void Accept_Click(object sender, RoutedEventArgs e) { DialogResult = true; Close(); }
    private void Decline_Click(object sender, RoutedEventArgs e) { DialogResult = false; Close(); }
}
