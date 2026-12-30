using Jarvis.Core;

namespace Jarvis.Tests;

public sealed class SpeechTests:LocalFixture
{
    [Fact]
    public void VoiceDoesNotStartOrReadByDefault()
    {
        using var db=Open();
        Assert.Equal(new DesktopOptions(),db.ReadOptions());
        Assert.False(db.ReadOptions().ReadReplies);
        Assert.False(db.ReadOptions().MaxGpu);
    }

    [Theory]
    [InlineData(-100,-4)]
    [InlineData(100,4)]
    [InlineData(2,2)]
    [InlineData(0,0)]
    public void SavedPreferencesSurviveRestartAndDoNotCreateChats(int speed,int saved)
    {
        var look=new Appearance(ColorMode.Light,Accent.Rose,18,true);
        var options=new DesktopOptions("English","Test voice",speed,true,true);
        using(var db=Open())db.SaveSettings(look,options);
        using var restored=Open();
        Assert.Equal(look,restored.ReadAppearance());
        Assert.Equal(options with {Rate=saved},restored.ReadOptions());
        Assert.Empty(restored.Conversations());
        Assert.True(restored.ReadMemory().IsEmpty);
    }

    [Theory]
    [InlineData("","words","words")]
    [InlineData("Prefix","text","Prefix text")]
    [InlineData("Prefix "," text ","Prefix text")]
    [InlineData("First\n","Second","First\nSecond")]
    [InlineData("Keep this"," ","Keep this")]
    public void DictationPreservesDraft(string before,string heard,string expected)
        =>Assert.Equal(expected,SpeechText.Append(before,heard));

    [Theory]
    [InlineData("What changed?",0.8f,true)]
    [InlineData("  ",0.9f,false)]
    [InlineData("Unclear",0.15f,false)]
    [InlineData("What is too close to",0.5361f,false)]
    [InlineData("Keep listening",0.55f,true)]
    [InlineData("/remember someone",0.88f,false)]
    [InlineData("   /memory",0.99f,false)]
    [InlineData("Open [[file:test.txt]]",0.98f,false)]
    [InlineData("[[private]]",0.9f,false)]
    [InlineData("[[chat:1]]",0.98f,false)]
    [InlineData("/pdf report",0.97f,false)]
    public void VoiceReview(string text,float confidence,bool expected)
        =>Assert.Equal(expected,SpeechText.CanSend(text,confidence));

    [Fact] public void LongTurnRequiresEditing()=>Assert.False(SpeechText.CanSend(new string('x',16001),1));

    [Theory]
    [InlineData("**Hello**  there","Hello there")]
    [InlineData("First.\n```cs\nint x=5;\n```\nLast.","First. Last.")]
    [InlineData("```cs\nlong code","The code is in the chat.")]
    [InlineData("Read [the guide](https://example.org/sample) today.","Read the guide today.")]
    [InlineData("## Help\nSee [[chat:33]] now.","Help See now.")]
    public void SpokenTextSkipsCodeAndReferenceMarkup(string raw,string expected)
        =>Assert.Equal(expected,SpeechText.ForReading(raw));
}
