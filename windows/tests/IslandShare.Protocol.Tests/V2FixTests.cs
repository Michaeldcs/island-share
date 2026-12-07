using IslandShare.Protocol;
using Xunit;

namespace IslandShare.Protocol.Tests;

/// <summary>
/// Testes da v2.0.1 — as correções do vídeo do Michael (7/dez, ilha sumida).
/// Só lógica pura, sem rede, sem Windows real.
/// </summary>
public sealed class FullscreenMathTests
{
    [Fact]
    public void IsCovering_FullMonitorRect_ReturnsTrue()
    {
        Assert.True(FullscreenMath.IsCovering(0, 0, 1920, 1200, 0, 0, 1920, 1200));
        Assert.True(FullscreenMath.IsCovering(-8, -8, 1928, 1208, 0, 0, 1920, 1200)); // borda estendida
    }

    [Fact]
    public void IsCovering_SmallWindow_ReturnsFalse()
    {
        Assert.False(FullscreenMath.IsCovering(740, 6, 1180, 70, 0, 0, 1920, 1200)); // a própria ilha
        Assert.False(FullscreenMath.IsCovering(100, 100, 1000, 800, 0, 0, 1920, 1200));
    }

    [Fact]
    public void IsShellWindowClass_DesktopAndTray_AreShell()
    {
        Assert.True(FullscreenMath.IsShellWindowClass("Progman"));
        Assert.True(FullscreenMath.IsShellWindowClass("WorkerW"));
        Assert.True(FullscreenMath.IsShellWindowClass("Shell_TrayWnd"));
        Assert.True(FullscreenMath.IsShellWindowClass("Shell_SecondaryTrayWnd"));
    }

    [Fact]
    public void IsShellWindowClass_RealApps_AreNotShell()
    {
        Assert.False(FullscreenMath.IsShellWindowClass("Chrome_WidgetWin_1"));
        Assert.False(FullscreenMath.IsShellWindowClass("ApplicationFrameWindow"));
        Assert.False(FullscreenMath.IsShellWindowClass(null));
        Assert.False(FullscreenMath.IsShellWindowClass(""));
    }
}

public sealed class IslandGeometryTests
{
    [Fact]
    public void ComputeLeftTop_FullHd_CenteredWithTop6()
    {
        var (left, top) = IslandGeometry.ComputeLeftTop(0, 0, 1920, 440, notchDocked: false);
        Assert.Equal(740, left);
        Assert.Equal(6, top);
    }

    [Fact]
    public void ComputeLeftTop_NotchDocked_TopIsZero()
    {
        var (_, top) = IslandGeometry.ComputeLeftTop(0, 0, 1920, 440, notchDocked: true);
        Assert.Equal(0, top);
    }

    [Fact]
    public void ComputeLeftTop_SecondMonitor_OffsetByScreenLeft()
    {
        var (left, top) = IslandGeometry.ComputeLeftTop(1920, 0, 1920, 440, notchDocked: false);
        Assert.Equal(2660, left);
        Assert.Equal(6, top);
    }

    [Fact]
    public void ComputeLeftTop_Qhd_Centered()
    {
        var (left, _) = IslandGeometry.ComputeLeftTop(0, 0, 2560, 440, notchDocked: false);
        Assert.Equal(1060, left);
    }

    [Fact]
    public void ComputeLeftTop_NonFiniteScale_FallsBackToOne()
    {
        var (left, top) = IslandGeometry.ComputeLeftTop(0, 0, 1920, 440, notchDocked: false, double.PositiveInfinity);
        Assert.Equal(740, left);
        Assert.Equal(6, top);
        var (left2, _) = IslandGeometry.ComputeLeftTop(0, 0, 1920, 440, notchDocked: false, double.NaN);
        Assert.Equal(740, left2);
    }
}

public sealed class StartupMessagesTests
{
    [Fact]
    public void AlreadyRunning_TellsUserWhatToDo()
    {
        Assert.Contains("já está aberto", StartupMessages.AlreadyRunning);
        Assert.Contains("Sair", StartupMessages.AlreadyRunning);
        Assert.Contains("uma ilha por vez", StartupMessages.AlreadyRunning);
    }
}
