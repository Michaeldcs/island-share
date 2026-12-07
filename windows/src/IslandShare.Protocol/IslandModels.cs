namespace IslandShare.Protocol;

/// <summary>
/// Modelos da ilha (v2.0.2) — o usuário escolhe o modelo e troca quando quiser.
/// Cada modelo tem visual E comportamento próprios; as funções são as mesmas
/// (música, notas, tarefas, Pomodoro, clima, prateleira, clipboard, arquivos,
/// agentes, controles). Código próprio, sem copiar nada da Apple nem de app pago:
/// o comportamento da Dynamic Island aqui é descrito a partir do que é público
/// (pílula que expande, Live Activities, animações suaves) e reimplementado.
/// </summary>
public sealed record IslandModel(
    string Id,
    string Name,
    string Description,
    double PillWidth,
    double PillHeight,
    double CornerRadius,
    int ExpandMs,
    string Easing,          // "back" | "spring" | "smooth"
    string CompactLayout,   // "classic" | "di-split"
    bool PulseOnActivity);

public static class IslandModels
{
    public static readonly IReadOnlyList<IslandModel> All = new[]
    {
        new IslandModel(
            "notchnook", "NotchNook",
            "Pílula 440×64 com título e subtítulo; aponta e abre o cartão (320 ms, mola).",
            440, 64, 24, 320, "back", "classic", false),
        new IslandModel(
            "dynamic-island", "Dynamic Island",
            "Pílula preta compacta 360×48: Live Activity dos dois lados (música, timer, transferência); cresce sozinha quando a atividade começa e volta sozinha quando termina.",
            360, 48, 24, 450, "spring", "di-split", true),
        new IslandModel(
            "ios", "iOS (Liquid Glass)",
            "Vidro, cantos bem redondos, expansão suave com fade; mesmo cartão, mesmo comportamento.",
            460, 68, 34, 320, "smooth", "classic", false),
    };

    public static IslandModel Get(string? id) =>
        All.FirstOrDefault(m => m.Id == id) ?? All[0];
}

/// <summary>
/// Texto da pílula para cada Live Activity — o que aparece na ilha compacta.
/// Puro e testável: nunca inventa dado; sem atividade, mostra o padrão.
/// </summary>
public static class LiveActivityPill
{
    public enum Kind { None, Music, Timer, Transfer, Call, AgentDone }

    /// <returns>(Leading, Trailing) — esquerda e direita da pílula.</returns>
    public static (string Leading, string Trailing) For(
        Kind kind, string title, string detail, double progress = double.NaN)
    {
        return kind switch
        {
            Kind.Music => ($"▶ {title}", detail),
            Kind.Timer => ($"⏱ {title}", detail),
            Kind.Transfer => ($"⬇ {title}",
                double.IsNaN(progress) ? detail : $"{detail} {progress:P0}"),
            Kind.Call => ($"📞 {title}", detail),
            Kind.AgentDone => ("✓ Agente terminou", title),
            _ => ("Island Share", "Acer Nitro · pronto para receber"),
        };
    }

    public static string TimerText(TimeSpan remaining) =>
        remaining.TotalHours >= 1
            ? $"{(int)remaining.TotalHours}:{(int)remaining.Minutes:00}:{(int)remaining.Seconds:00}"
            : $"{(int)remaining.Minutes:00}:{(int)remaining.Seconds:00}";
}
