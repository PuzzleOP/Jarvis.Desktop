using System.Windows;
using Jarvis.Core;
using Microsoft.Win32;

namespace Jarvis.Desktop;

public partial class MemoryWindow : Window
{
    readonly Library library;
    public MemoryWindow(Library db)
    {
        InitializeComponent();
        library=db;
        var profile=db.ReadMemory();
        UserName.MaxLength=PersonalMemory.NameLimit;
        Display(profile);
        foreach(var box in new[]{Facts,Preferences,Identity,PrivateNotes})box.TextChanged+=(_,_)=>UpdateCounts();
        Fields.SelectionChanged+=(_,_)=>UpdateCounts();
        Forget.IsEnabled=!profile.IsEmpty;
        UpdateCounts();
        Loaded+=(_,_)=>UserName.Focus();
    }
    void Display(PersonalMemory profile)
    {
        UserName.Text=profile.Name;
        Facts.Text=profile.Facts;
        Preferences.Text=profile.Preferences;
        Identity.Text=profile.Identity;
        PrivateNotes.Text=profile.PrivateNotes;
        Fields.SelectedIndex=0;
    }
    void UpdateCounts()
    {
        var fields=new[]{Facts,Preferences,Identity,PrivateNotes};
        Count.Text=$"{fields[Math.Max(0,Fields.SelectedIndex)].Text.Length:N0} characters in this section";
    }
    PersonalMemory Value()=>new(UserName.Text,Facts.Text,Preferences.Text,Identity.Text,PrivateNotes.Text);
    void ImportProfile(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFileDialog {Filter="Jarvis profile|*.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try
        {
            var profile=PersonalMemory.Import(dialog.FileName);
            if(MessageBox.Show(this,"Replace all four fields in this editor? Review them and choose Save memory to apply the changes.",
                "Import profile",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)Display(profile);
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not read profile");}
    }
    void ExportProfile(object sender,RoutedEventArgs e)
    {
        var dialog=new SaveFileDialog{Title="Export all fields, including private notes, to a new file",Filter="Jarvis profile|*.json",FileName="Jarvis-profile.json"};
        if(dialog.ShowDialog(this)!=true)return;
        try { Value().Export(dialog.FileName); }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Choose a new file for your profile");}
    }
    void Save(object sender,RoutedEventArgs e) => Commit(Value());

    void Clear(object sender,RoutedEventArgs e)
    {
        if(MessageBox.Show(this,"Clear all four sections and your name? Chats, archives, exported copies and reviewed examples will stay on disk.",
            "Clear personal memory",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)
            Commit(new());
    }

    void Commit(PersonalMemory value)
    {
        try { library.SaveMemory(value); DialogResult=true; }
        catch(Exception ex){ MessageBox.Show(this,ex.Message,"Could not save memory"); }
    }
}
