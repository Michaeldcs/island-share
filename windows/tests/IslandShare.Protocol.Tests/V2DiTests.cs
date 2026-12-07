using IslandShare.Protocol;
using Xunit;

namespace IslandShare.Protocol.Tests;

/// <summary>
/// Testes da v2.0.2 — Dynamic Island como modelo selecionável.
/// Só lógica pura, sem rede, sem Windows real.
/// </summary>
public sealed class IslandModelsTests
{
    [Fact]
    public void All_HasThreeModels_WithDistinctIds()
    {
        Assert.Equal(3, IslandModels.All.Count);
        Assert.Equal(3, IslandModels.All.Select(m => m.Id).Distinct().Count());
        Assert.Contains(IslandModels.All, m => m.Id == "notchnook");
        Assert.Contains(IslandModels.All, m => m.Id == "dynamic-island");
        Assert.Contains(IslandModels.All, m => m.Id == "ios");
    }

    [Fact]
    public void Get_Unknown_FallsBackToNotchnook()
    {
        Assert.Equal("notchnook", IslandModels.Get("inexistente").Id);
        Assert.Equal("notchnook", IslandModels.Get(null).Id);
    }

    [Fact]
    public void DynamicIsland_IsCompactBlackPill_WithPulse()
    {
        var di = IslandModels.Get("dynamic-island");
        Assert.Equal(360, di.PillWidth);
        Assert.Equal(48, di.PillHeight);
        Assert.Equal("di-split", di.CompactLayout);
        Assert.True(di.PulseOnActivity);
        Assert.Equal("spring", di.Easing);
        Assert.True(di.ExpandMs >= 400, "Dynamic Island expande com animação de mola, mais longa");
    }

    [Fact]
    public void Notchnook_And_Ios_HaveClassicLayout_AndDifferentShape()
    {
        var nn = IslandModels.Get("notchnook");
        var ios = IslandModels.Get("ios");
        Assert.Equal("classic", nn.CompactLayout);
        Assert.Equal("classic", ios.CompactLayout);
        Assert.False(nn.PulseOnActivity);
        Assert.False(ios.PulseOnActivity);
        Assert.NotEqual(nn.PillWidth, ios.PillWidth);
        Assert.True(ios.CornerRadius > nn.CornerRadius, "iOS tem cantos mais redondos");
        Assert.Equal("smooth", ios.Easing);
    }

    [Fact]
    public void EveryModel_HasPositiveSize_AndDescription()
    {
        foreach (var m in IslandModels.All)
        {
            Assert.True(m.PillWidth > 200, m.Id);
            Assert.True(m.PillHeight >= 48, m.Id);
            Assert.True(m.ExpandMs > 0, m.Id);
            Assert.False(string.IsNullOrWhiteSpace(m.Description), m.Id);
        }
    }
}

public sealed class LiveActivityPillTests
{
    [Fact]
    public void For_Music_ShowsTitleAndArtist()
    {
        var (leading, trailing) = LiveActivityPill.For(LiveActivityPill.Kind.Music, "Rooftop Rain", "lo.cafe");
        Assert.Contains("Rooftop Rain", leading);
        Assert.Equal("lo.cafe", trailing);
    }

    [Fact]
    public void For_Timer_ShowsCountdown()
    {
        var (leading, trailing) = LiveActivityPill.For(LiveActivityPill.Kind.Timer, "Foco", "24:59");
        Assert.Contains("Foco", leading);
        Assert.Equal("24:59", trailing);
    }

    [Fact]
    public void For_Transfer_ShowsPercent()
    {
        var (leading, trailing) = LiveActivityPill.For(LiveActivityPill.Kind.Transfer, "foto.jpg", "Recebendo", 0.5);
        Assert.Contains("foto.jpg", leading);
        Assert.Contains("50", trailing);
    }

    [Fact]
    public void For_None_ShowsDefaultPill()
    {
        var (leading, trailing) = LiveActivityPill.For(LiveActivityPill.Kind.None, "", "");
        Assert.Equal("Island Share", leading);
        Assert.Contains("pronto para receber", trailing);
    }

    [Fact]
    public void TimerText_Formats_MinutesAndHours()
    {
        Assert.Equal("24:59", LiveActivityPill.TimerText(TimeSpan.FromMinutes(24) + TimeSpan.FromSeconds(59)));
        Assert.Equal("1:05:00", LiveActivityPill.TimerText(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(5)));
    }
}
