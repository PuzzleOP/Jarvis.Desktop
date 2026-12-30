using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static void FileTests(string dir)
    {
        var folder=Directory.CreateDirectory(Path.Combine(dir,"workspace")).FullName;
        var outside=Directory.CreateDirectory(Path.Combine(dir,"another folder")).FullName;
        var target=new FolderAccess(folder);
        static bool Fails(Action action)
        {
            try{action();return false;}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException){return true;}
        }
        string link=Path.Combine(folder,"linked");
        try
        {
            File.WriteAllText(Path.Combine(outside,"unrelated.txt"),"other project");
            Directory.CreateDirectory(Path.Combine(folder,"src"));
            ProjectFiles.Create(target,"src/Program.cs",FileDraft.Encode("Program.cs","// Example solution\nconst int OrchardSize = 672;"));
            Check(ProjectFiles.Read(target,"src/Program.cs").Contains("672"),"Source file created and read inside nested directory");
            Check(Fails(()=>ProjectFiles.Create(target,"src/Program.cs",[1]))&&ProjectFiles.Read(target,"src/Program.cs").Contains("672"),"No overwrites, original content preserved");
            Check(Fails(()=>ProjectFiles.Create(target with {Create=false},"output.txt",[1]))&&!File.Exists(Path.Combine(folder,"output.txt")),"Read-only permission prevents creation");
            foreach(string path in new[]{"../another folder/unrelated.txt",Path.Combine(outside,"unrelated.txt"),"src/../../escape.txt","NUL.txt","a.txt:stream.txt",".git/secret.txt","\\\\server\\share\\test.txt","secrets.json",".env","folder./test.txt"})
                Check(Fails(()=>ProjectFiles.Resolve(folder,path,true)),"Reject unsafe file path "+Path.GetFileName(path));
            try
            {
                Directory.CreateSymbolicLink(link,outside);
                Check(Fails(()=>ProjectFiles.Read(target,"linked/unrelated.txt"))&&Fails(()=>ProjectFiles.Create(target,"linked/escape.txt",[1])),"Linked directory excluded from reads and creates");
            }
            catch(Exception e) when(e is UnauthorizedAccessException or IOException){Console.WriteLine("Symlink creation unavailable, checking other boundary cases.");}
            finally {if(Directory.Exists(link))Directory.Delete(link);}
            var wanted=ProjectFiles.Collect(target,"How is OrchardSize defined?",default);
            Check(wanted?.Text.Contains("672")==true&&!wanted.Text.Contains("other project"),"Automatic lookup finds source in the selected folder only");
            var selected=target with {Automatic=false};
            Check(ProjectFiles.Collect(selected,"How is OrchardSize defined?",default)==null,"Picked files only disables automatic reading");
            const string prompt="[[file:src/Program.cs]] What is OrchardSize?";
            var evidence=ProjectFiles.Collect(selected,prompt,default);
            var context=ContextBuilder.Build([],LocalModel.Coder,prompt,null,null,null,evidence);
            Check(context.Last().Content.Contains("672")&&!context.Last().Content.Contains("[[file:"),"Explicit file excerpt reaches local model");
            Check(Fails(()=>ProjectFiles.Collect(null,prompt,default))&&Fails(()=>ContextBuilder.Build([],CodexBridge.Name,prompt,null,null,null,evidence)),"No implicit folder access or cloud context");
            Check(FileDraft.Detect("Give me a PDF")?.Name=="document.pdf"&&FileDraft.Detect("Give me a txt file")?.Name=="document.txt"&&
                FileDraft.Detect("Create Report.cs")?.Name=="Report.cs"&&FileDraft.Detect("Summarize the report.pdf")==null,"Natural requests for PDF, text and source files");
            var text="A short brief.\nSecond line.\nКраток опис.";
            ProjectFiles.Create(target,"brief.txt",FileDraft.Encode("brief.txt",text));
            Check(ProjectFiles.Read(target,"brief.txt")==text,"UTF-8 plain text round trip");
            using(var zip=ZipFile.Open(Path.Combine(folder,"brief.docx"),ZipArchiveMode.Create))
            {
                using var w=new StreamWriter(zip.CreateEntry("word/document.xml").Open());
                w.Write("<w:document xmlns:w=\"urn:test\"><w:p><w:r><w:t>Example Word document</w:t></w:r></w:p></w:document>");
            }
            Check(ProjectFiles.Read(target,"brief.docx").Contains("Example Word document"),"Extract Word document text");
            var pdf=FileDraft.Encode("brief.pdf","# Project brief\n"+text+"\n\n## Summary\n"+
                string.Join('\n',Enumerable.Range(1,90).Select(i=>$"Item {i}. Review the prototype and record feedback."))+"\nLast section");
            ProjectFiles.Create(target,"brief.pdf",pdf);
            var extracted=ProjectFiles.Read(target,"brief.pdf");
            Check(extracted.Contains("Project brief")&&extracted.Contains("Last section")&&extracted.Contains("Краток"),"Multipage PDF creation and selectable Cyrillic text round trip");
            using(var document=UglyToad.PdfPig.PdfDocument.Open(pdf))Check(document.NumberOfPages>=2,"PDF pagination");
            if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is string dest)
                File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(dest).FullName,"brief.pdf"),pdf);
            var file=Path.Combine(dir,"folders.db");
            using(var db=new Library(file))
            {
                var project=db.SaveProject("Sample",target);
                var one=db.Append(null,LocalModel.Coder,"First","Reply",null,"",project);
                var other=db.Append(null,LocalModel.Coder,"Second","Reply",null,"");
                Check(db.ChatFolder(one)==project&&db.ChatFolder(other)==null,"New chats do not inherit access");
                db.SetChatFolder(other,selected);
            }
            using(var db=new Library(file))
            {
                Check(db.ChatFolder(1)==db.Projects().Single()&&db.ChatFolder(2)==selected,"Reusable and chat-only settings persist independently");
                db.ForgetProject(db.Projects()[0].ProjectId!.Value);
                Check(db.ChatFolder(1)==null&&db.ChatFolder(2)==selected,"Project removal revokes only its own grants");
                db.SetChatFolder(2,null);
                Check(db.ChatFolder(2)==null,"Chat disconnect revokes folder access");
            }
        }
        finally
        {
            foreach(var path in new[]{folder,outside})
            {
                if(Path.GetDirectoryName(path)!=dir)throw new InvalidOperationException();
                Directory.Delete(path,true);
            }
        }
    }
    static void FolderScreenTests(Window owner,Library db,string dir,Action pump)
    {
        void Show(Window dialog,string label)
        {
            dialog.Owner=owner;
            dialog.ShowInTaskbar=false;
            dialog.ShowActivated=false;
            dialog.WindowStartupLocation=WindowStartupLocation.Manual;
            dialog.Left=dialog.Top=-20000;
            dialog.Show();
            pump();
            Check(dialog.IsLoaded,label+" window loads");
            if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is string preview)
            {
                var image=new RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(dialog);
                var encoder=new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var stream=File.Create(Path.Combine(preview,label+".png"));
                encoder.Save(stream);
            }
            dialog.Close();
        }
        Show(new FolderWindow(db,null),"folder");
        Show(new SaveFileWindow(null,"new-file.pdf","# Project overview\nA sample document for review."),"document");
        Check(!File.Exists(Path.Combine(dir,"new-file.pdf")),"Closing preview writes nothing");
        var create=new SaveFileWindow(new FolderAccess(dir),"test-preview.txt","One"){Owner=owner,ShowInTaskbar=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        create.Loaded+=(_,_)=>{
            ((TextBox)create.FindName("Contents")).Text="Reviewed and changed";
            ((Button)create.FindName("CreateButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(create.IsVisible)create.Close();
        };
        create.ShowDialog();
        Check(create.Created!=null&&File.ReadAllText(create.Created)=="Reviewed and changed","Create writes the reviewed content");
    }
}
