using System.Windows;

namespace IslandShare.Views;

public partial class GameStripWindow : Window
{
    public GameStripWindow()
    {
        InitializeComponent();
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
    }

    /// <summary>Atualiza a tira. FPS null = mostra "--" (nunca inventa número).</summary>
    public void Update(double? fps, float cpu, float gpu, float ram, string? fpsNote)
    {
        StatsText.Text = $"FPS {(fps is null ? "--" : $"{fps:F0}")} · CPU {cpu:F0}% · GPU {gpu:F0}% · RAM {ram:F0}%" +
                         (fpsNote is not null ? $" ({fpsNote})" : "");
    }
}
