using System.Windows;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class MainWindow
{
    readonly IDesktopSpeech speech;
    DesktopOptions options;
    CancellationTokenSource? session;
    CancellationTokenSource? finishPhrase;
    enum AudioMode { Dictate, Conversation, Playback }
    AudioMode audioMode;

    void Dictate(object sender,RoutedEventArgs e)=>RunAudio(AudioMode.Dictate);
    void VoiceChat(object sender,RoutedEventArgs e)
    {
        if(!string.IsNullOrWhiteSpace(Prompt.Text)||attachment!=null)
        {
            ShowNotice("Send or clear your draft before voice chat. Dictate adds speech to an existing draft.");
            return;
        }
        RunAudio(AudioMode.Conversation);
    }
    void ReadAloud(string answer)=>RunAudio(AudioMode.Playback,answer);
    void EndAudio(object sender,RoutedEventArgs e)=>FinishOrEndChat();
    void FinishOrEndChat()
    {
        if(finishPhrase!=null&&speech.FinishOnStop(options))
        {
            AudioStatus.Text="Microphone off · Finishing your draft…";
            finishPhrase.Cancel();
        }
        else StopSpeech();
    }
    void OnDeactivate(object? sender,EventArgs e)
    {
        office?.FinishOrEndAudio();
        if(audioMode!=AudioMode.Playback)FinishOrEndChat();
    }
    void StopSpeech()
    {
        if(session==null)return;
        session.Cancel();
        if(audioMode==AudioMode.Conversation)active?.Cancel();
    }
    void FinishSpeech(object sender,RoutedEventArgs e)
    {
        FinishDictation.IsEnabled=false;
        AudioStatus.Text="Finishing dictation…";
        finishPhrase?.Cancel();
    }

    async Task<HeardSpeech> Hear(bool conversation,CancellationToken token)
    {
        string before=Prompt.Text;
        using var finish=new CancellationTokenSource();
        finishPhrase=finish;
        void Display(string heard)
        {
            Prompt.Text=SpeechText.Append(before,heard);
            Prompt.CaretIndex=Prompt.Text.Length;
            Prompt.ScrollToEnd();
        }
        var progress=new Progress<string>(heard=>{
            if(finishPhrase==finish && !token.IsCancellationRequested)Display(heard);
        });
        try
        {
            AudioStatus.Text=conversation?"Listening · A pause sends your turn locally":"Listening · Speech goes into your draft";
            var state=new Progress<string>(s=>{
                if(finishPhrase==finish&&!finish.IsCancellationRequested&&!token.IsCancellationRequested)AudioStatus.Text=s;
            });
            var result=await speech.Listen(options,conversation,progress,finish.Token,token,state);
            token.ThrowIfCancellationRequested();
            if(result.Text.Length>0)Display(result.Text);
            return finish.IsCancellationRequested?result with {Confidence=0}:result;
        }
        finally { finishPhrase=null; }
    }

    async Task Say(string answer,CancellationToken token)
    {
        AudioStatus.Text=audioMode==AudioMode.Conversation?"Speaking · Microphone paused":"Reading aloud";
        string prose=SpeechText.ForReading(answer);
        if(prose.Length>0)await speech.Speak(options,prose,token);
    }

    async void RunAudio(AudioMode mode,string answer="")
    {
        if(session!=null||active!=null||lifetime.IsCancellationRequested)return;
        using var source=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        session=source;
        audioMode=mode;
        var token=source.Token;
        ShowNotice();
        FinishDictation.Visibility=mode==AudioMode.Dictate?Visibility.Visible:Visibility.Collapsed;
        FinishDictation.IsEnabled=true;
        StopAudio.Content=mode==AudioMode.Conversation?"End voice chat":"Stop";
        UpdateControls();
        bool playing=mode==AudioMode.Playback;
        try
        {
            if(playing){await Say(answer,token);return;}
            if(mode==AudioMode.Dictate)
            {
                var input=await Hear(false,token);
                ShowNotice(input.Text.Length==0?"No clear speech detected. Review your draft.":"Dictation finished. Review your message before sending.");
                return;
            }
            while(!token.IsCancellationRequested)
            {
                var heard=await Hear(true,token);
                token.ThrowIfCancellationRequested();
                if(!SpeechText.CanSend(heard.Text,heard.Confidence))
                {
                    ShowNotice(heard.Text.Length==0?"Voice chat ended. No clear speech detected.":
                        "Voice chat paused for review. Check the draft and press Send when ready.");
                    return;
                }
                AudioStatus.Text="Thinking · Microphone paused";
                int start=history.Count;
                await Submit(false);
                token.ThrowIfCancellationRequested();
                if(history.Count==start)return;
                playing=true;
                await Say(history[^1].Answer,token);
                playing=false;
                // Allow the audio endpoint to drain before opening the next microphone stream.
                await Task.Delay(350,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested)
        {
            if(!lifetime.IsCancellationRequested && mode!=AudioMode.Playback)
                ShowNotice(mode==AudioMode.Dictate?"Dictation stopped. Your draft was kept.":"Voice chat ended.");
        }
        catch(TimeoutException)
        {
            ShowNotice("Listening timed out. Review the draft before sending.");
        }
        catch(Exception)
        {
            if(!lifetime.IsCancellationRequested)ShowNotice(playing?
                "Could not play speech. Check your output device and test the voice in Settings.":
                "Could not recognize speech. Check Windows microphone access, the default input and the language in Settings.",true);
        }
        finally
        {
            session=null;
            if(!lifetime.IsCancellationRequested){UpdateControls();Prompt.Focus();}
        }
    }
}
