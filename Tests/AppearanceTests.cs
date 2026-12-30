using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class AppearanceTests:LocalFixture
{
    [Theory]
    [InlineData(ColorMode.Light,Accent.Ocean,14,true)]
    [InlineData(ColorMode.Dark,Accent.Rose,20,false)]
    [InlineData(ColorMode.Midnight,Accent.Teal,16,true)]
    [InlineData(ColorMode.System,Accent.Plum,18,false)]
    public void AppearanceSurvivesRestart(ColorMode mode,Accent accent,int size,bool compact)
    {
        var options=new Appearance(mode,accent,size,compact);
        using(var first=Open())
        {
            Assert.Equal(new Appearance(),first.ReadAppearance());
            first.SaveAppearance(options);
        }
        using var next=Open();
        Assert.Equal(options,next.ReadAppearance());
        Assert.Empty(next.Conversations());
        Assert.True(next.ReadMemory().IsEmpty);
    }
    [Fact]
    public void SystemFollowsWindowsAndManualChoicesStayFixed()
    {
        var settings=new Appearance(ColorMode.System);
        Assert.Equal(ColorMode.Dark,settings.Resolve(true));
        Assert.Equal(ColorMode.Light,settings.Resolve(false));
        Assert.Equal(ColorMode.Light,new Appearance(ColorMode.Light).Resolve(true));
        Assert.Equal(ColorMode.Midnight,new Appearance(ColorMode.Midnight).Resolve(false));
    }
    [Fact]
    public void UnknownValuesFallBackToDefaults()
    {
        using var db=Open();
        db.SaveAppearance(new((ColorMode)782,(Accent)456,-16));
        Assert.Equal(new Appearance(),db.ReadAppearance());
    }
}
