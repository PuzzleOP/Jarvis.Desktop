using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static int LiveFilesOnly()
    {
        var dir=Directory.CreateTempSubdirectory("Jarvis-Project-Test-");
        var app=new App {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        void Pump()
        {
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,()=>frame.Continue=false);
            Dispatcher.PushFrame(frame);
        }
        try { FileFlowTest(dir.FullName,Pump,true);return 0; }
        finally
        {
            app.Shutdown();
            SynchronizationContext.SetSynchronizationContext(null);
            foreach(var path in Directory.EnumerateFiles(dir.FullName))File.Delete(path);
            dir.Delete();
        }
    }
    static void FileFlowTest(string dir,Action pump,bool live)
    {
        var source=live?"live-input.txt":"test-input.txt";
        string expected=live?"AutumnLake387":"missing guard";
        string result=Path.Combine(dir,live?"live-output.pdf":"test-output.pdf");
        File.WriteAllText(Path.Combine(dir,source),"The inventory label on the crate is AutumnLake387.");
        using var db=new Library(Path.Combine(dir,live?"live-project.db":"fake-project.db"));
        var grant=db.SaveProject("Sample",new FolderAccess(dir,true,false));
        var chat=db.Append(null,LocalModel.Coder,"Start with a project","Ready",null,"",grant);
        var transport=new Fake();
        var app=new MainWindow(db,live?new LocalModel(cpuOnly:true):new LocalModel(transport)){
            ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        try
        {
            app.Show();
            pump();
            var list=(ListBox)app.FindName("Chats");
            list.SelectedIndex=0;
            if(live)((RadioButton)app.FindName("Vision")).IsChecked=true;
            var prompt=(TextBox)app.FindName("Prompt");
            prompt.Text="[[file:"+source+"]] Give me a PDF containing only the inventory label from the file. No title or other text.";
            pump();
            Check(!((Button)app.FindName("Ask")).IsEnabled,"Project chats disable cloud sharing");
            bool reviewed=false;
            var monitor=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(25)};
            monitor.Tick+=(_,_)=>{
                var preview=app.OwnedWindows.OfType<SaveFileWindow>().FirstOrDefault();
                if(preview==null||!preview.IsVisible)return;
                monitor.Stop();
                var field=(TextBox)preview.FindName("Filename");
                reviewed=field.Text.EndsWith(".pdf")&&!File.Exists(result);
                field.Text=Path.GetFileName(result);
                ((Button)preview.FindName("CreateButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(preview.IsVisible)preview.Close();
            };
            monitor.Start();
            try
            {
                ((Button)app.FindName("Send")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var end=DateTime.UtcNow.AddSeconds(live?315:10);
                while(prompt.IsReadOnly&&DateTime.UtcNow<end){Thread.Sleep(15);pump();}
                pump();
            }
            finally{monitor.Stop();}
            if(!reviewed||!File.Exists(result))
                throw new InvalidOperationException("File preview was not completed. "+((TextBlock)app.FindName("Notice")).Text);
            Check(true,"A local file request reaches review before saving a PDF");
            Check(ProjectFiles.Read(grant,Path.GetFileName(result)).Contains(expected,StringComparison.OrdinalIgnoreCase),
                live?"Live model reads a selected file and returns its fact in a saved PDF":"Generated reply is readable in the actual saved PDF");
            var saved=db.History(chat).Last();
            Check(saved.Stats.Contains(source),"File citation saved with the reply");
            if(!live)Check(transport.Body?.Contains("AutumnLake387")==true,"Request includes selected file text");
            ((Button)app.FindName("NewButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            prompt.Text="New conversation";
            pump();
            Check(((Button)app.FindName("Ask")).IsEnabled,"New chat starts without folder access");
        }
        finally {app.Close();}
    }
}
