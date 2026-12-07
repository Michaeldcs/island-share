using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using IslandShare.Protocol;
using Microsoft.Win32;

namespace IslandShare.Services;

/// <summary>
/// Temas v2 (app): lê o wallpaper atual do Windows, extrai a cor dominante e
/// aplica a skin + destaque em tempo real, trocando os brushes
/// IslandBackground/IslandAccent/etc. no Resources da aplicação.
/// A lógica pura (skins, cor dominante, paleta) vive em ThemeCore (Protocol).
/// </summary>
public static class ThemeService
{
    public static readonly string[] FixedPalette =
    {
        "#FF0A84FF", // azul
        "#FF30D158", // verde
        "#FFFF9F0A", // laranja
        "#FFFF375F", // rosa
        "#FFBF5AF2", // roxo
        "#FF64D2FF", // ciano
        "#FFFFD60A", // amarelo
        "#FFFF453A", // vermelho
    };

    /// <summary>Caminho do wallpaper atual (registro) ou null.</summary>
    public static string? GetWallpaperPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            var path = key?.GetValue("Wallpaper") as string;
            return string.IsNullOrWhiteSpace(path) || !File.Exists(path) ? null : path;
        }
        catch { return null; }
    }

    /// <summary>Cor dominante do wallpaper atual (amostragem de pixels), ou null
    /// quando não há wallpaper legível. Nunca inventa cor: sem imagem, sem cor.</summary>
    public static Rgb? GetWallpaperAccent()
    {
        var path = GetWallpaperPath();
        if (path is null) return null;
        try
        {
            using var bmp = new Bitmap(path);
            var pixels = new List<Rgb>();
            var stepX = Math.Max(1, bmp.Width / 40);
            var stepY = Math.Max(1, bmp.Height / 40);
            for (var y = 0; y < bmp.Height; y += stepY)
                for (var x = 0; x < bmp.Width; x += stepX)
                {
                    var px = bmp.GetPixel(x, y);
                    pixels.Add(new Rgb(px.R, px.G, px.B));
                }
            return ThemeCore.DominantColor(pixels);
        }
        catch { return null; }
    }

    /// <summary>Destaque efetivo: automático (wallpaper, com fallback para a cor
    /// fixa) ou a cor fixa escolhida.</summary>
    public static Rgb ResolveAccent(AppSettings settings)
    {
        if (settings.AutoWallpaperColor && GetWallpaperAccent() is { } wallpaper)
            return wallpaper;
        try { return ThemeCore.ParseHex(settings.FixedAccentColor); }
        catch { return new Rgb(0x0A, 0x84, 0xFF); }
    }

    /// <summary>Aplica skin + destaque agora: atualiza os brushes no Resources da
    /// aplicação (o XAML usa DynamicResource, então a ilha muda na hora).</summary>
    public static void Apply(AppSettings settings)
    {
        try
        {
            var skin = ThemeCore.GetSkin(settings.ThemeSkin);
            var accent = ResolveAccent(settings);
            var (accentHex, bgHex, borderHex, cardHex) = ThemeCore.PaletteFromAccent(accent);
            var resources = System.Windows.Application.Current.Resources;

            // Fundo com a opacidade da skin (ex.: Liquid Glass mais transparente).
            var bgAlpha = (byte)Math.Round(skin.Opacity * 255);
            resources["IslandBackground"] = new SolidColorBrush(ParseArgb(WithAlpha(bgHex, bgAlpha)));
            resources["IslandBackgroundSolid"] = new SolidColorBrush(ParseArgb("#FF" + bgHex[3..]));
            resources["IslandForeground"] = new SolidColorBrush(ParseArgb(skin.Foreground));
            resources["IslandMuted"] = new SolidColorBrush(ParseArgb(skin.Muted));
            resources["IslandAccent"] = new SolidColorBrush(ParseArgb(accentHex));
            resources["IslandCard"] = new SolidColorBrush(ParseArgb(cardHex));
            resources["IslandBorder"] = new SolidColorBrush(ParseArgb(borderHex));
            resources["IslandCornerRadius"] = new CornerRadius(skin.CornerRadius);
        }
        catch { /* tema nunca pode derrubar a ilha */ }
    }

    private static string WithAlpha(string argbHex, byte alpha) =>
        "#" + alpha.ToString("X2") + argbHex[3..];

    private static System.Windows.Media.Color ParseArgb(string argbHex)
    {
        argbHex = argbHex.Trim().TrimStart('#');
        return System.Windows.Media.Color.FromArgb(
            byte.Parse(argbHex[..2], NumberStyles.HexNumber),
            byte.Parse(argbHex[2..4], NumberStyles.HexNumber),
            byte.Parse(argbHex[4..6], NumberStyles.HexNumber),
            byte.Parse(argbHex[6..8], NumberStyles.HexNumber));
    }
}

/// <summary>Iniciar com o Windows: chave Run no registro (HKCU). Erro não trava.</summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "IslandShare";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) is string;
        }
        catch { return false; }
    }

    public static bool SetEnabled(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath
                    ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
                if (exe.Length == 0) return false;
                key.SetValue(ValueName, $"\"{exe}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch { return false; }
    }
}
