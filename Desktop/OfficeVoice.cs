using System.Windows;
using System.Windows.Input;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class OfficeView
{
    readonly IDesktopSpeech voice;
    readonly Func<DesktopOptions> voiceOptions;
    CancellationTokenSource? officeAudio,finishVoice;
    bool InVoice=>officeAudio!=null;

    public void StopOfficeAudio()=>officeAudio?.Cancel();
    public void FinishOrEndAudio()
    {
        if(finishVoice!=null&&voice.FinishOnStop(voiceOptions()))
        {
            OfficeAudioStatus.Text="Microphone off · Finishing your draft…";
            finishVoice.Cancel();
        }
        else StopOfficeAudio();
    }
    void EndOfficeVoice(object sender,RoutedEventArgs e)=>FinishOrEndAudio();
    void CompletePhrase(object sender,RoutedEventArgs e)
    {
        OfficeAudioStatus.Text="Finishing dictation…";
        FinishOfficeDictation.IsEnabled=false;
        finishVoice?.Cancel();
    }
    public void VoiceShortcut(KeyEventArgs e)
    {
        if(InVoice&&e.Key==Key.Escape){e.Handled=true;FinishOrEndAudio();return;}
        if(Keyboard.Modifiers!=(ModifierKeys.Control|ModifierKeys.Shift))return;
        if(e.Key==Key.D&&OfficeDictate.IsEnabled){e.Handled=true;StartDictation(this,new());}
        if(e.Key==Key.V&&OfficeVoice.IsEnabled){e.Handled=true;StartConversation(this,new());}
    }
    void RefreshAudio()
    {
        OfficeDictate.IsEnabled=!InVoice&&demo==null;
        OfficeVoice.IsEnabled=!InVoice&&demo==null&&!Busy&&!paused;
        OfficeVoice.ToolTip=Busy||paused?"Finish or stop pending work first. Dictate can still add a draft.":
            "Speak to the team and hear its answer (Ctrl+Shift+V)";
        ClearLinks.IsEnabled=Cards.IsEnabled=ResumeQueue.IsEnabled=!InVoice;
        TaskTools.Visibility=Assign.Visibility=InVoice?Visibility.Collapsed:Visibility.Visible;
        TaskActions.Visibility=InVoice&&!Busy?Visibility.Collapsed:Visibility.Visible;
        OfficeAudioBar.Visibility=InVoice?Visibility.Visible:Visibility.Collapsed;
    }
    async void StartDictation(object sender,RoutedEventArgs e)=>await RunOfficeVoice(false);
    async void StartConversation(object sender,RoutedEventArgs e)=>await RunOfficeVoice(true);

    async Task<HeardSpeech> HearBrief(bool talk,CancellationToken token)
    {
        string before=Goal.Text;
        using var finish=new CancellationTokenSource();
        finishVoice=finish;
        void Display(string text)
        {
            Goal.Text=SpeechText.Append(before,text);
            Goal.CaretIndex=Goal.Text.Length;
            Goal.ScrollToEnd();
        }
        var progress=new Progress<string>(part=>{
            if(finishVoice==finish&&!token.IsCancellationRequested&&!closed)Display(part);
        });
        try
        {
            OfficeAudioStatus.Text=talk?"Listening · Pause to send locally":"Listening · Adding to your draft";
            var state=new Progress<string>(s=>{
                if(finishVoice==finish&&!finish.IsCancellationRequested&&!token.IsCancellationRequested&&!closed)OfficeAudioStatus.Text=s;
            });
            var heard=await voice.Listen(voiceOptions(),talk,progress,finish.Token,token,state);
            token.ThrowIfCancellationRequested();
            if(heard.Text.Length>0)Display(heard.Text);
            return finish.IsCancellationRequested?heard with {Confidence=0}:heard;
        }
        finally {finishVoice=null;}
    }
    async Task RunOfficeVoice(bool talk)
    {
        if(closed||InVoice||demo!=null||!IsVisible)return;
        if(talk)
        {
            if(Busy||paused){Hint("Finish the current queue or use Dictate for a draft.");return;}
            if(team==0){Hint("Choose at least one teammate for voice chat.");return;}
            if(!string.IsNullOrWhiteSpace(Goal.Text)||target!=""||context!="")
            {Hint("Send or clear the current draft and links first. Dictate adds to a draft.");return;}
        }
        using var cancel=new CancellationTokenSource();
        officeAudio=cancel;
        var token=cancel.Token;
        FinishOfficeDictation.Visibility=talk?Visibility.Collapsed:Visibility.Visible;
        FinishOfficeDictation.IsEnabled=true;
        EndOfficeAudio.Content=talk?"End voice chat":"Stop";
        EndOfficeAudio.ToolTip="End audio (Esc). Submitted work continues until you stop the task.";
        LogTab.IsChecked=true;
        RefreshBoard();
        string prior="";
        string stage="input";
        try
        {
            while(!token.IsCancellationRequested)
            {
                stage="input";
                var heard=await HearBrief(talk,token);
                token.ThrowIfCancellationRequested();
                if(!talk)
                {
                    Hint(heard.Text.Length==0?"No clear speech detected. Try Test microphone in Settings.":Goal.Text.Length>3000?"Trim the draft to 3,000 characters before sending.":"Dictation finished. Review your brief before sending.");
                    return;
                }
                if(!SpeechText.CanSend(heard.Text,heard.Confidence)||Goal.Text.Length>3000)
                {
                    Hint(heard.Text.Length==0?"Voice chat ended. No clear speech detected.":"Check the spoken brief before sending. Voice chat has ended.");
                    return;
                }
                stage="task";
                OfficeAudioStatus.Text="Team working · Microphone paused";
                var job=CreateAssignment(prior);
                await DrainAsync(job).WaitAsync(token);
                token.ThrowIfCancellationRequested();
                if(job.State is not (JobState.Planned or JobState.Done))
                {
                    Hint("Voice chat ended. Check the task log for details.");return;
                }
                var reply=job.Messages.Last();
                var answer=job.State==JobState.Planned?job.Summary+" Review the tickets on the board before starting.":reply.Text;
                string words=SpeechText.ForReading(answer);
                stage="output";
                OfficeAudioStatus.Text="Speaking · Microphone paused";
                if(words.Length>0)await voice.Speak(voiceOptions(),words,token);
                token.ThrowIfCancellationRequested();
                if(job.State==JobState.Planned||paused||!IsVisible)return;
                prior=OfficeTeam.FollowUp(job,reply);
                await Task.Delay(350,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested)
        {
            if(!closed)Hint(Busy?"Audio ended. Assigned work continues.":"Audio ended. Unsent text stays in the draft.");
        }
        catch(TimeoutException){if(!closed)Hint("Listening timed out. Review the draft.");}
        catch(Exception ex)
        {
            if(!closed)Hint(stage switch{
                "input"=>"Could not listen. Check Windows microphone access and the recognizer in Settings.",
                "output"=>"Could not play the reply. Check the voice and output device in Settings.",
                _=>ex.Message});
        }
        finally
        {
            officeAudio=null;
            if(!closed){RefreshBoard();if(IsVisible)Goal.Focus();}
        }
    }
}
