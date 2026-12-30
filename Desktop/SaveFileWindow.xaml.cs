using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Jarvis.Core;

namespace Jarvis.Desktop;

public partial class SaveFileWindow : Window
{
    readonly FolderAccess? grant;
    string? destination;
    public string? Created{get;private set;}
    public SaveFileWindow(FolderAccess? folder,string name,string text)
    {
        InitializeComponent();
        grant=folder;
        destination=folder?.Root;
        Where.Text=destination??"Choose where to save this file. This will not give Jarvis access to that folder.";
        Filename.Text=name;
        Contents.Text=FileDraft.Body(text);
    }
    void Format(object sender,RoutedEventArgs e)=>Filename.Text=Path.ChangeExtension(Filename.Text,(string)((Button)sender).Tag);
    void Choose(object sender,RoutedEventArgs e)=>PickPath();
    bool PickPath()
    {
        try
        {
            var picker=new SaveFileDialog{Title="Choose a new file name",FileName=Path.GetFileName(Filename.Text),
                AddExtension=false,OverwritePrompt=false,Filter="All files|*.*"};
            if(destination!=null)picker.InitialDirectory=destination;
            if(picker.ShowDialog(this)!=true)return false;
            string target=grant?.Root??ProjectFiles.Root(Path.GetDirectoryName(picker.FileName)!);
            string name=Path.GetRelativePath(target,picker.FileName);
            ProjectFiles.Resolve(target,name,true);
            destination=target;
            Where.Text=target;
            Filename.Text=name;
            Error.Text="";
            return true;
        }
        catch(Exception ex){Error.Text=ex.Message;return false;}
    }
    void Save(object sender,RoutedEventArgs e)
    {
        try
        {
            if(destination==null&&!PickPath())return;
            var name=Filename.Text.Trim();
            if(grant==null&&name!=Path.GetFileName(name))throw new IOException("Use Browse to select a different destination.");
            var folder=grant??new FolderAccess(destination!,true,false);
            ProjectFiles.Resolve(folder.Root,name,true);
            Created=ProjectFiles.Create(folder,name,FileDraft.Encode(name,Contents.Text));
            DialogResult=true;
        }
        catch(Exception ex){Error.Text=ex.Message;}
    }
}
