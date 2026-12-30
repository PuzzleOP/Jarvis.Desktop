using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jarvis.Core;
using Microsoft.Win32;

namespace Jarvis.Desktop;

public partial class FolderWindow : Window
{
    readonly Library db;
    readonly List<FolderAccess> projects;
    FolderAccess? original;
    public FolderAccess? Selection{get;private set;}
    public FolderWindow(Library library,FolderAccess? current)
    {
        db=library;
        original=current;
        projects=db.Projects();
        InitializeComponent();
        Refresh();
    }
    void Refresh()
    {
        Saved.ItemsSource=new[]{"This chat only  /  New project"}.Concat(projects.Select(p=>p.Label)).ToArray();
        Saved.SelectedIndex=original?.ProjectId is long id?projects.FindIndex(p=>p.ProjectId==id)+1:0;
        Disconnect.IsEnabled=original!=null;
    }
    void SelectProject(object sender,SelectionChangedEventArgs e)
    {
        if(Saved.SelectedIndex<0)return;
        var project=Saved.SelectedIndex>0?projects[Saved.SelectedIndex-1]:null;
        var folder=project??original;
        Location.Text=folder?.Root??"";
        Location.ToolTip=Location.Text;
        Automatic.IsChecked=folder?.Automatic??true;
        Creating.IsChecked=folder?.Create??true;
        Reusable.IsChecked=false;
        ProjectName.Text=folder?.Label??"";
        Options.IsEnabled=project==null;
        Apply.Content=project==null?"Use folder":"Use project";
        ForgetButton.IsEnabled=project!=null;
    }
    void Browse(object sender,RoutedEventArgs e)
    {
        var pick=new OpenFolderDialog{Title="Choose the folder Jarvis can access"};
        if(Directory.Exists(Location.Text))pick.InitialDirectory=Location.Text;
        if(pick.ShowDialog(this)!=true)return;
        try
        {
            string root=ProjectFiles.Root(pick.FolderName);
            Saved.SelectedIndex=0;
            Location.Text=root;
            Location.ToolTip=root;
            ProjectName.Text=Path.GetFileName(root);
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Choose a local folder");}
    }
    void ChangeScope(object sender,RoutedEventArgs e)
    {
        if(ProjectName==null)return;
        ProjectName.Visibility=Reusable.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
        Apply.Content=Reusable.IsChecked==true?"Save and use":"Use folder";
    }
    void Forget(object sender,RoutedEventArgs e)
    {
        if(Saved.SelectedIndex<=0)return;
        var value=projects[Saved.SelectedIndex-1];
        if(MessageBox.Show(this,"Revoke this project's access in every linked chat? Files and chat history will stay in place.",
            "Forget project",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        db.ForgetProject(value.ProjectId!.Value);
        projects.Remove(value);
        if(original?.ProjectId==value.ProjectId)original=null;
        Refresh();
    }
    void Detach(object sender,RoutedEventArgs e){Selection=null;DialogResult=true;}
    void Save(object sender,RoutedEventArgs e)
    {
        try
        {
            var folder=new FolderAccess(ProjectFiles.Root(Location.Text),Creating.IsChecked==true,Automatic.IsChecked==true);
            Selection=Saved.SelectedIndex>0?projects[Saved.SelectedIndex-1]:
                Reusable.IsChecked==true?db.SaveProject(ProjectName.Text,folder):folder;
            DialogResult=true;
        }
        catch(Exception ex){MessageBox.Show(this,ex.Message,"Could not select folder");}
    }
}
