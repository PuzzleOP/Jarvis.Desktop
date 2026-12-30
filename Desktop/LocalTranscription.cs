using System.IO;
using System.Threading.Channels;
using NAudio.Wave;
using Whisper.net;
using Jarvis.Core;

namespace Jarvis.Desktop;

// Input and thresholds use 16 kHz mono samples. The lead-in keeps soft initial consonants.
public sealed class PhraseBuffer(bool single)
{
    const int Second=16000;
    readonly List<float> samples=[];
    int voiced,quiet;
    float noise=0.001f;
    public bool Started=>voiced>=Second/5;
    public bool AtLimit=>samples.Count>=24*Second;
    public bool Complete=>AtLimit||Started&&quiet>=(single?24000:16000);

    public void Add(ReadOnlySpan<float> frame)
    {
        if(frame.Length==0)return;
        double power=0;
        foreach(float value in frame){samples.Add(value);power+=value*value;}
        var rms=(float)Math.Sqrt(power/frame.Length);
        if(rms>=Math.Clamp(noise*3,0.0035f,0.025f))
        {
            voiced+=frame.Length;
            quiet=0;
        }
        else
        {
            quiet+=frame.Length;
            noise=0.95f*noise+0.05f*rms;
        }
        if(!Started&&quiet>=Second/2)
        {
            voiced=0;
            if(samples.Count>Second/2)samples.RemoveRange(0,samples.Count-Second/2);
        }
    }
    public float[] Take()
    {
        var result=Started?samples.ToArray():Array.Empty<float>();
        samples.Clear();voiced=quiet=0;
        return result;
    }
}

public static class LocalTranscription
{
    public const string Name="Whisper small.en · English (local CPU)";
    public static readonly string ModelPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "JarvisDesktop","Models","ggml-small.en.bin");
    public static bool Installed=>File.Exists(ModelPath)&&new FileInfo(ModelPath).Length==487614201;
    public static bool Selected(DesktopOptions options)=>options.Recognizer==Name||options.Recognizer.Length==0&&Installed;

    public static async Task<HeardSpeech> Decode(float[] samples,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(samples.Length<3200)return new("",0);
        float peak=0;
        foreach(float sample in samples)peak=Math.Max(peak,Math.Abs(sample));
        if(peak<.0035f)return new("",0);
        float gain=Math.Min(10,0.9f/peak);
        for(int i=0;i<samples.Length;i++)samples[i]*=gain;
        using var factory=WhisperFactory.FromPath(ModelPath,new WhisperFactoryOptions{UseGpu=false});
        await using var processor=factory.CreateBuilder()
            .WithLanguage("en").WithThreads(Math.Clamp(Environment.ProcessorCount/2,1,6))
            .WithNoContext().WithProbabilities().WithTemperature(0).Build();
        float confidence=1;
        string text="";
        await foreach(var segment in processor.ProcessAsync(samples,token))
        {
            token.ThrowIfCancellationRequested();
            text=SpeechText.Append(text,segment.Text);
            confidence=Math.Min(confidence,segment.Probability);
        }
        return new(text,text.Length==0?0:confidence);
    }

    public static Task<HeardSpeech> Listen(bool single,IProgress<string> preview,IProgress<string>? status,
        CancellationToken finish,CancellationToken cancel)=>Task.Run(async ()=>
    {
        cancel.ThrowIfCancellationRequested();
        if(!Installed)throw new FileNotFoundException("Whisper model unavailable.");
        var chunks=Channel.CreateUnbounded<float[]>(new(){SingleReader=true,SingleWriter=false});
        var buffer=new PhraseBuffer(single);
        using var mic=new WaveInEvent{DeviceNumber=-1,WaveFormat=new WaveFormat(16000,16,1),BufferMilliseconds=50,NumberOfBuffers=4};
        mic.DataAvailable+=(_,e)=>{
            var frame=new float[e.BytesRecorded/2];
            for(int i=0;i<frame.Length;i++)frame[i]=BitConverter.ToInt16(e.Buffer,i*2)/32768f;
            chunks.Writer.TryWrite(frame);
        };
        mic.RecordingStopped+=(_,e)=>chunks.Writer.TryComplete(e.Exception);
        using var time=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        time.CancelAfter(single?TimeSpan.FromSeconds(75):TimeSpan.FromMinutes(5));
        using var done=finish.Register(()=>chunks.Writer.TryComplete());
        bool recording=false;
        void StopInput()
        {
            if(!recording)return;
            recording=false;
            mic.StopRecording();
        }
        string transcript="";
        float confidence=0;
        int elapsed=0;
        void Ready()=>status?.Report(single?"Whisper · Listening · Pause to send locally":"Whisper · Listening · Pause to see text");
        async Task Flush()
        {
            bool shortTurn=buffer.AtLimit;
            var phrase=buffer.Take();
            if(phrase.Length==0)return;
            status?.Report("Whisper · Transcribing on this PC…");
            var heard=await Decode(phrase,time.Token);
            cancel.ThrowIfCancellationRequested();
            if(heard.Text.Length!=0)
            {
                transcript=SpeechText.Append(transcript,heard.Text);
                confidence=shortTurn?0:heard.Confidence;
                preview.Report(transcript);
            }
            if(!single&&!finish.IsCancellationRequested)Ready();
        }
        try
        {
            if(finish.IsCancellationRequested)return new HeardSpeech("",0);
            mic.StartRecording();recording=true;
            Ready();
            await foreach(var frame in chunks.Reader.ReadAllAsync(time.Token))
            {
                time.Token.ThrowIfCancellationRequested();
                elapsed+=frame.Length;
                bool wasSpeaking=buffer.Started;
                buffer.Add(frame);
                if(!wasSpeaking&&buffer.Started)status?.Report(single?"Whisper · Hearing speech · Pause to send locally":"Whisper · Hearing speech · Pause to see text");
                if(buffer.Complete)
                {
                    if(single||finish.IsCancellationRequested)StopInput();
                    await Flush();
                    if(single)return new HeardSpeech(transcript,confidence);
                }
                if(!buffer.Started&&transcript==""&&elapsed>=18*16000)break;
            }
            StopInput();
            await Flush();
            return new HeardSpeech(transcript,confidence);
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested){throw new TimeoutException();}
        finally
        {
            chunks.Writer.TryComplete();
            StopInput();
        }
    },cancel);
}
