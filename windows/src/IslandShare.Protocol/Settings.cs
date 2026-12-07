using System.Text.Json;

namespace IslandShare.Protocol;

/// <summary>Configurações do app. Auto-aceitar é OFF por padrão (decisão do spec §4).</summary>
public sealed class AppSettings
{
    public string DeviceName { get; set; } = "Acer Nitro";
    public string DeviceModel { get; set; } = "Windows";
    public string ReceiveFolder { get; set; } = DefaultReceiveFolder();
    public bool AutoAcceptTrustedOnly { get; set; } = false; // OFF por padrão
    public bool AutoOpenReceiveFolder { get; set; } = true; // comportamento Huawei Share
    public int Port { get; set; } = ProtocolConstants.DefaultPort;
    public string Theme { get; set; } = "dark"; // dark | glass | acrylic
    public bool NotchDocked { get; set; } = false; // false = ilha flutuante
    public bool HideOnFullscreen { get; set; } = true; // true = some; false = tira fina
    public bool ShowGameStrip { get; set; } = true;
    public bool MirrorNotifications { get; set; } = true;
    public bool StartWithWindows { get; set; } = false; // v2: padrão DESLIGADO
    // v2 — temas: skin (dark|glass|acrylic|notch|neon), cor automática do
    // wallpaper (padrão LIGADO) ou cor fixa (#AARRGGBB). settings.json antigo
    // (sem esses campos) carrega os padrões acima.
    public string ThemeSkin { get; set; } = "dark";
    // v2.0.2 — modelo da ilha: notchnook | dynamic-island | ios.
    // O modelo muda visual e comportamento; as funções são as mesmas.
    public string IslandModel { get; set; } = "notchnook";
    public bool AutoWallpaperColor { get; set; } = true;
    public string FixedAccentColor { get; set; } = "#FF0A84FF";
    public bool ShowOnAllMonitors { get; set; } = true; // 1 pílula por monitor
    public double WeatherLatitude { get; set; } = 42.707; // Lawrence, MA
    public double WeatherLongitude { get; set; } = -71.163;
    public string WeatherCity { get; set; } = "Lawrence, MA";

    public static string DefaultReceiveFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Downloads", "Island Share");

    public static string DefaultPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "IslandShare", "settings.json");

    public static AppSettings Load(string? path = null)
    {
        path ??= DefaultPath();
        try
        {
            if (File.Exists(path))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path));
                if (s is not null) return s;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>Regras da pasta de recebimento: nome seguro, sem sobrescrever, dentro da pasta.</summary>
public static class ReceiveFolder
{
    public static string ResolveReceiveFolder(AppSettings settings)
    {
        var folder = string.IsNullOrWhiteSpace(settings.ReceiveFolder)
            ? AppSettings.DefaultReceiveFolder()
            : Environment.ExpandEnvironmentVariables(settings.ReceiveFolder);
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Remove caracteres inválidos e travessia de diretório ("../").</summary>
    public static string SanitizeFileName(string fileName)
    {
        var name = Path.GetFileName(fileName.Replace('/', Path.DirectorySeparatorChar)
                                            .Replace('\\', Path.DirectorySeparatorChar));
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(name)) name = "arquivo";
        if (name is "." or "..") name = "arquivo";
        return name;
    }

    /// <summary>Se o arquivo já existe, cria "nome (2).ext", "nome (3).ext"... — nunca sobrescreve.
    /// <paramref name="reserved"/> (opcional) são caminhos já entregues nesta sessão:
    /// dois arquivos com o mesmo nome no mesmo envio também não podem colidir,
    /// mesmo que nenhum dos dois exista ainda no disco.</summary>
    public static string UniquePath(string folder, string fileName, ISet<string>? reserved = null)
    {
        var safe = SanitizeFileName(fileName);
        var path = Path.Combine(folder, safe);
        if (!File.Exists(path) && !(reserved?.Contains(path) ?? false))
        {
            reserved?.Add(path);
            return path;
        }
        var stem = Path.GetFileNameWithoutExtension(safe);
        var ext = Path.GetExtension(safe);
        for (var i = 2; ; i++)
        {
            path = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!File.Exists(path) && !(reserved?.Contains(path) ?? false))
            {
                reserved?.Add(path);
                return path;
            }
        }
    }

    public static string BuildUrl(DeviceInfo device, string ipAddress) =>
        $"{device.Protocol}://{ipAddress}:{device.Port}";

    public static string BuildRegisterUrl(DeviceInfo device, string ipAddress) =>
        BuildUrl(device, ipAddress) + ProtocolConstants.RegisterPath;
}
