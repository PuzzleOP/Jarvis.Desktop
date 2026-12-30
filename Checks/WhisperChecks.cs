using System.IO;
using System.Threading.Channels;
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

    sealed class Transcript : IProgress<string>
    {
        public readonly List<string> Values=[];
        public void Report(string value)=>Values.Add(value);
    }

    static async Task CheckLivePhrases()
    {
        var input=Channel.CreateUnbounded<float[]>();
        var progress=new Transcript();
        int decodes=0;
        bool stopped=false;
        for(int i=0;i<45;i++)input.Writer.TryWrite(Enumerable.Repeat(.09f,800).ToArray());
        for(int i=0;i<30;i++)input.Writer.TryWrite(Enumerable.Repeat(.007f,800).ToArray());
        input.Writer.TryComplete();
        var heard=await LocalTranscription.ReadFrames(input.Reader,true,progress,null,default,default,
            ()=>stopped=true,(_,_)=>Task.FromResult(new HeardSpeech(++decodes==1?"early":"complete",.91f)));
        Check(progress.Values.SequenceEqual(new[]{"early","complete"})&&heard.Text=="complete",
            "Provisional words are replaced by the final transcription, never repeated");
        Check(stopped&&decodes==2&&SpeechText.CanSend(heard.Text,heard.Confidence),
            "A pause above the old fixed cutoff still ends a voice turn");

        input=Channel.CreateUnbounded<float[]>();
        for(int i=0;i<15;i++)input.Writer.TryWrite(Enumerable.Repeat(.025f,800).ToArray());
        input.Writer.TryComplete();
        using var end=new CancellationTokenSource();end.Cancel();
        var draft=await LocalTranscription.ReadFrames(input.Reader,true,progress,null,end.Token,default,
            ()=>{},(_,_)=>Task.FromResult(new HeardSpeech("finished draft",.99f)));
        Check(draft.Text=="finished draft"&&!SpeechText.CanSend(draft.Text,draft.Confidence),
            "Manual finish transcribes a short phrase before its natural pause and prevents automatic sending");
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
            var frames=Channel.CreateUnbounded<float[]>();
            var noise=new Random(32);
            for(int n=0;n<bytes.Length;n+=1600)
            {
                var frame=new float[Math.Min(1600,bytes.Length-n)/2];
                for(int i=0;i<frame.Length;i++)frame[i]=BitConverter.ToInt16(bytes,n+2*i)/32768f;
                for(int i=0;i<frame.Length;i++)frame[i]+=(noise.NextSingle()-.5f)*.02f;
                frames.Writer.TryWrite(frame);
            }
            for(int i=0;i<40;i++)frames.Writer.TryWrite(Enumerable.Range(0,800).Select(_=>(noise.NextSingle()-.5f)*.02f).ToArray());
            frames.Writer.TryComplete();
            var progress=new Transcript();
            var start=System.Diagnostics.Stopwatch.StartNew();
            var heard=await LocalTranscription.ReadFrames(frames.Reader,true,progress,null,default,timeout.Token,()=>{});
            Check(progress.Values.Count>=1&&progress.Values.Last()==heard.Text,"Noisy speech passed the live preview and pause path");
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
