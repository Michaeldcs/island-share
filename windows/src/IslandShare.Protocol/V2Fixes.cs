namespace IslandShare.Protocol;

/// <summary>
/// Lógica pura das correções da v2.0.1 (testável em CI, sem Windows real).
///
/// Contexto: no vídeo do Michael (7/dez, 16:50) a ilha não aparece no topo
/// embora ele tenha aberto o app ("já abri e nada"). Três falhas silenciosas
/// explicam isso e são corrigidas aqui + em App.xaml.cs / SystemServices.cs:
///  1. o detector de tela cheia tratava a área de trabalho nua como "jogo em
///     tela cheia" e encolhia a ilha para 8 px com 35% de opacidade;
///  2. abrir o app com outra instância já rodando fechava tudo sem avisar nada;
///  3. um erro na inicialização matava o app sem deixar rastro.
/// </summary>
public static class FullscreenMath
{
    /// <summary>Janela cobre o monitor inteiro (retângulo >= monitor)?</summary>
    public static bool IsCovering(int left, int top, int right, int bottom,
        int monLeft, int monTop, int monRight, int monBottom) =>
        left <= monLeft && top <= monTop && right >= monRight && bottom >= monBottom;

    /// <summary>
    /// Classes de janela do próprio shell/área de trabalho do Windows — nunca
    /// são um jogo/vídeo em tela cheia, mesmo cobrindo o monitor inteiro.
    /// Sem essa exclusão, a área de trabalho nua (sem janela aberta) era
    /// detectada como tela cheia e a ilha sumia.
    /// </summary>
    public static bool IsShellWindowClass(string? className) =>
        className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
}

/// <summary>Posição da ilha no topo-centro do monitor (mesma conta do CenterTop).</summary>
public static class IslandGeometry
{
    /// <returns>(Left, Top) em unidades independentes de DPI.</returns>
    public static (double Left, double Top) ComputeLeftTop(
        double screenLeft, double screenTop, double screenWidth,
        double windowWidth, bool notchDocked, double scale = 1.0)
    {
        // Escala inválida (Infinito/NaN, sessão sem monitor) não pode jogar
        // a ilha para fora da tela: usa 1.0.
        if (!double.IsFinite(scale) || scale <= 0) scale = 1.0;
        return (screenLeft * scale + (screenWidth * scale - windowWidth) / 2,
            notchDocked ? screenTop * scale : screenTop * scale + 6);
    }
}

/// <summary>Mensagens de diagnóstico que nunca podem ser silenciosas.</summary>
public static class StartupMessages
{
    public const string AlreadyRunning =
        "O Island Share já está aberto neste PC.\n\n" +
        "Feche a versão antiga primeiro: clique com o botão direito no ícone " +
        "do Island Share na bandeja do Windows e escolha \"Sair\". Depois abra " +
        "o IslandShare.exe de novo.\n\n" +
        "Nada foi aberto agora porque só pode rodar uma ilha por vez.";
}
