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
    float recentPeak;
    readonly Queue<float> levels=new();
    public int Length=>samples.Count;
    public float[] Snapshot()=>samples.ToArray();
    public bool Talking=>Started&&quiet<Second/4;
    public bool Started=>voiced>=Second/5;
    public bool AtLimit=>samples.Count>=24*Second;
    public bool Complete=>AtLimit||Started&&quiet>=(single?24000:16000);

    public void Add(ReadOnlySpan<float> frame)
    {
        if(frame.Length==0)return;
        double power=0;
        foreach(float value in frame){samples.Add(value);power+=value*value;}
        var rms=(float)Math.Sqrt(power/frame.Length);
        // Estimate room noise separately from the user's level. A fixed cutoff can
        // keep a sensitive USB microphone above the silence threshold indefinitely.
        levels.Enqueue(rms);
        if(levels.Count>60)levels.Dequeue();
        recentPeak=Math.Max(rms,recentPeak*.994f);
        float low=levels.Order().ElementAt(levels.Count/8);
        float floor=levels.Count>=6&&recentPeak>low*1.8f?low*1.65f:0;
        float threshold=Math.Max(.0015f,Math.Max(floor,recentPeak*.12f));
        if(rms>=threshold)
        {
            voiced+=frame.Length;
            quiet=0;
        }
        else
        {
            quiet+=frame.Length;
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
        samples.Clear();voiced=quiet=0;levels.Clear();recentPeak=0;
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
        using var mic=new WaveInEvent{DeviceNumber=-1,WaveFormat=new WaveFormat(16000,16,1),BufferMilliseconds=50,NumberOfBuffers=4};
        mic.DataAvailable+=(_,e)=>{
            var frame=new float[e.BytesRecorded/2];
            for(int i=0;i<frame.Length;i++)frame[i]=BitConverter.ToInt16(e.Buffer,i*2)/32768f;
            chunks.Writer.TryWrite(frame);
        };
        mic.RecordingStopped+=(_,e)=>chunks.Writer.TryComplete(e.Exception);
        int running=0;
        void StopInput()
        {
            if(Interlocked.Exchange(ref running,0)!=0)mic.StopRecording();
        }
        try
        {
            if(finish.IsCancellationRequested)return new HeardSpeech("",0);
            mic.StartRecording();Interlocked.Exchange(ref running,1);
            using var done=finish.Register(()=>{chunks.Writer.TryComplete();StopInput();});
            return await ReadFrames(chunks.Reader,single,preview,status,finish,cancel,StopInput);
        }
        finally {chunks.Writer.TryComplete();StopInput();}
    },cancel);

    public static async Task<HeardSpeech> ReadFrames(ChannelReader<float[]> chunks,bool single,
        IProgress<string> preview,IProgress<string>? status,CancellationToken finish,CancellationToken cancel,
        Action stopInput,Func<float[],CancellationToken,Task<HeardSpeech>>? decoder=null)
    {
        decoder??=Decode;
        var buffer=new PhraseBuffer(single);
        using var time=CancellationTokenSource.CreateLinkedTokenSource(cancel);
        time.CancelAfter(single?TimeSpan.FromSeconds(75):TimeSpan.FromMinutes(5));
        int nextPreview=32000;
        string provisional="";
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
            var heard=await decoder(phrase,time.Token);
            nextPreview=32000;
            cancel.ThrowIfCancellationRequested();
            string visible=heard.Text.Length==0?provisional:heard.Text;
            provisional="";
            if(visible.Length!=0)
            {
                transcript=SpeechText.Append(transcript,visible);
                confidence=shortTurn||finish.IsCancellationRequested||heard.Text.Length==0?0:heard.Confidence;
                preview.Report(transcript);
            }
            if(!single&&!finish.IsCancellationRequested)Ready();
        }
        try
        {
            Ready();
            await foreach(var frame in chunks.ReadAllAsync(time.Token))
            {
                time.Token.ThrowIfCancellationRequested();
                elapsed+=frame.Length;
                bool wasSpeaking=buffer.Started;
                buffer.Add(frame);
                if(!wasSpeaking&&buffer.Started)status?.Report(single?"Whisper · Hearing speech · Pause to send locally":"Whisper · Hearing speech · Pause to see text");
                if(buffer.Complete)
                {
                    if(single||finish.IsCancellationRequested)stopInput();
                    await Flush();
                    if(single)return new HeardSpeech(transcript,confidence);
                }
                else if(buffer.Talking&&buffer.Length>=nextPreview&&!finish.IsCancellationRequested)
                {
                    // The capture thread continues to queue frames during this preview.
                    // Replace the provisional phrase when the complete utterance arrives.
                    status?.Report("Whisper · Transcribing · Still listening…");
                    var draft=await decoder(buffer.Snapshot(),time.Token);
                    time.Token.ThrowIfCancellationRequested();
                    if(!string.IsNullOrWhiteSpace(draft.Text))
                    {
                        provisional=draft.Text;
                        preview.Report(SpeechText.Append(transcript,provisional));
                    }
                    nextPreview=buffer.Length+80000;
                    status?.Report("Whisper · Listening · Pause or finish the phrase");
                }
                if(!buffer.Started&&transcript==""&&elapsed>=18*16000)break;
            }
            stopInput();
            await Flush();
            return new HeardSpeech(transcript,confidence);
        }
        catch(OperationCanceledException) when(!cancel.IsCancellationRequested){throw new TimeoutException();}
    }
}
