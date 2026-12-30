using System.IO;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using Jarvis.Core;

namespace Jarvis.Desktop;

public record HeardSpeech(string Text,float Confidence);
public interface IDesktopSpeech
{
    bool FinishOnStop(DesktopOptions options)=>false;
    string[] Recognizers();
    string[] Speakers();
    Task<HeardSpeech> Listen(DesktopOptions settings,bool singleTurn,IProgress<string> preview,
        CancellationToken finish,CancellationToken cancel,IProgress<string>? status=null);
    Task Speak(DesktopOptions settings,string text,CancellationToken cancel);
}

// Only create an in-process recognizer after a microphone action. Tests substitute in-memory audio.
public sealed class WindowsSpeech(Stream? testInput=null,Stream? testOutput=null) : IDesktopSpeech
{
    public bool FinishOnStop(DesktopOptions options)=>LocalTranscription.Selected(options);
    public string[] Recognizers()
    {
        var installed=SpeechRecognitionEngine.InstalledRecognizers().Select(r=>r.Description).ToList();
        if(LocalTranscription.Installed)installed.Insert(0,LocalTranscription.Name);
        return installed.ToArray();
    }
    public string[] Speakers()
    {
        using var synth=new SpeechSynthesizer();
        return synth.GetInstalledVoices().Where(v=>v.Enabled).Select(v=>v.VoiceInfo.Name).ToArray();
    }

    public Task<HeardSpeech> Listen(DesktopOptions settings,bool singleTurn,IProgress<string> preview,
        CancellationToken finish,CancellationToken cancel,IProgress<string>? status=null)=>
        testInput==null&&LocalTranscription.Selected(settings)
        ?LocalTranscription.Listen(singleTurn,preview,status,finish,cancel):Task.Run(async ()=>
    {
        var available=SpeechRecognitionEngine.InstalledRecognizers();
        var selected=available.FirstOrDefault(r=>r.Description==settings.Recognizer)??available.FirstOrDefault()
            ??throw new InvalidOperationException("Install a Windows speech recognition language, then reopen Settings.");
        using var engine=new SpeechRecognitionEngine(selected);
        engine.LoadGrammar(new DictationGrammar());
        engine.InitialSilenceTimeout=TimeSpan.FromSeconds(18);
        engine.BabbleTimeout=TimeSpan.FromSeconds(12);
        engine.EndSilenceTimeout=TimeSpan.FromMilliseconds(1050);
        engine.EndSilenceTimeoutAmbiguous=TimeSpan.FromMilliseconds(1550);
        var done=new TaskCompletionSource<HeardSpeech>(TaskCreationOptions.RunContinuationsAsynchronously);
        string transcript="";
        float confidence=0;
        engine.SpeechHypothesized+=(_,e)=>preview.Report(SpeechText.Append(transcript,e.Result.Text));
        engine.SpeechRecognized+=(_,e)=>{
            transcript=SpeechText.Append(transcript,e.Result.Text);
            confidence=e.Result.Confidence;
            preview.Report(transcript);
        };
        engine.RecognizeCompleted+=(_,e)=>{
            if(e.Error!=null)done.TrySetException(e.Error);
            else if(e.Cancelled)done.TrySetCanceled();
            else done.TrySetResult(new(transcript,confidence));
        };
        cancel.ThrowIfCancellationRequested();
        if(finish.IsCancellationRequested)return new HeardSpeech("",0);
        if(testInput!=null)engine.SetInputToWaveStream(testInput);
        else engine.SetInputToDefaultAudioDevice();
        cancel.ThrowIfCancellationRequested();
        engine.RecognizeAsync(singleTurn?RecognizeMode.Single:RecognizeMode.Multiple);
        using var stop=finish.Register(()=>{try{engine.RecognizeAsyncStop();}catch(InvalidOperationException){}});
        using var abort=cancel.Register(()=>{try{engine.RecognizeAsyncCancel();}catch(InvalidOperationException){}});
        return await done.Task.WaitAsync(singleTurn?TimeSpan.FromSeconds(75):TimeSpan.FromMinutes(5),cancel);
    },cancel);

    public Task Speak(DesktopOptions settings,string text,CancellationToken cancel)=>Task.Run(async ()=>
    {
        using var synth=new SpeechSynthesizer();
        if(settings.Speaker.Length!=0)synth.SelectVoice(settings.Speaker);
        synth.Rate=settings.Validated().Rate;
        if(testOutput!=null)synth.SetOutputToWaveStream(testOutput);
        else synth.SetOutputToDefaultAudioDevice();
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        synth.SpeakCompleted+=(_,e)=>{
            if(e.Error!=null)done.TrySetException(e.Error);
            else if(e.Cancelled)done.TrySetCanceled();
            else done.TrySetResult();
        };
        cancel.ThrowIfCancellationRequested();
        synth.SpeakAsync(text);
        using var abort=cancel.Register(synth.SpeakAsyncCancelAll);
        await done.Task.WaitAsync(cancel);
        if(testOutput!=null)synth.SetOutputToNull();
    },cancel);
}
