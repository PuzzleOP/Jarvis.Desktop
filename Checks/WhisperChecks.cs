using System.IO;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static void PhraseChecks()
    {
        float[] silent=new float[800],loud=Enumerable.Repeat(.05f,800).ToArray();
        var turn=new PhraseBuffer(true);
        for(int i=0;i<1200;i++)turn.Add(silent);
        Check(!turn.Started&&!turn.Complete&&turn.Take().Length==0,"Long silence never creates a speech turn");
        turn.Add(loud);for(int i=0;i<12;i++)turn.Add(silent);
        Check(!turn.Started&&turn.Take().Length==0,"One short click cannot trigger a turn");
        for(int i=0;i<8;i++)turn.Add(loud);
        for(int i=0;i<29;i++)turn.Add(silent);
        Check(turn.Started&&!turn.Complete,"Voice chat keeps a short pause within a phrase");
        turn.Add(silent);
        Check(turn.Complete&&turn.Take().Length==38*800&&!turn.Started,"A sustained pause closes one complete voice turn");
        var multi=new PhraseBuffer(false);
        for(int i=0;i<10;i++)multi.Add(loud);
        for(int i=0;i<20;i++)multi.Add(silent);
        Check(multi.Complete&&multi.Take().Length==30*800,"Dictation transcribes a phrase after a pause");
        for(int i=0;i<480;i++)turn.Add(loud);
        Check(turn.AtLimit&&turn.Complete,"Continuous speech reaches a review boundary");
        Check(!LocalTranscription.Selected(new DesktopOptions(Recognizer:"Explicit Windows voice")),
            "User-selected Windows recognition overrides the optional local model");
    }

    static async Task<int> CheckWhisper()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        Check(LocalTranscription.Installed&&LocalTranscription.Selected(new DesktopOptions())&&
            new WindowsSpeech().Recognizers().First()==LocalTranscription.Name,"English Whisper installed and selected by default");
        var quiet=await LocalTranscription.Decode(new float[16000],timeout.Token);
        Check(quiet.Text==""&&!SpeechText.CanSend(quiet.Text,quiet.Confidence),"Whisper skips silence");
        using var speaker=new SpeechSynthesizer();
        var speakers=speaker.GetInstalledVoices().Where(v=>v.Enabled&&v.VoiceInfo.Culture.TwoLetterISOLanguageName=="en")
            .Select(v=>v.VoiceInfo.Name).Take(2).ToArray();
        Check(speakers.Length>0,"Local synthetic speech available");
        foreach(string name in speakers)
        {
            using var data=new MemoryStream();
            speaker.SelectVoice(name);
            speaker.SetOutputToAudioStream(data,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            speaker.Speak("Please review the project and create three tickets for the team.");
            speaker.SetOutputToNull();
            var bytes=data.ToArray();
            var buffer=new PhraseBuffer(true);
            for(int n=0;n<bytes.Length;n+=1600)
            {
                var frame=new float[Math.Min(1600,bytes.Length-n)/2];
                for(int i=0;i<frame.Length;i++)frame[i]=BitConverter.ToInt16(bytes,n+2*i)/32768f;
                buffer.Add(frame);
            }
            for(int i=0;i<30;i++)buffer.Add(new float[800]);
            Check(buffer.Complete,"Synthetic phrase reached a pause");
            var start=System.Diagnostics.Stopwatch.StartNew();
            var heard=await LocalTranscription.Decode(buffer.Take(),timeout.Token);
            Console.WriteLine($"English test · {heard.Text.Length} characters · {heard.Confidence:F2} score · {start.Elapsed.TotalSeconds:F1}s");
            Check(heard.Text.Contains("project",StringComparison.OrdinalIgnoreCase)&&
                heard.Text.Contains("tickets",StringComparison.OrdinalIgnoreCase)&&
                (heard.Text.Contains("three",StringComparison.OrdinalIgnoreCase)||heard.Text.Contains('3')),
                "Whisper recognized the project, task and count");
            Check(SpeechText.CanSend(heard.Text,heard.Confidence),"Clear phrase passed the voice review threshold");
        }
        return 0;
    }
}
