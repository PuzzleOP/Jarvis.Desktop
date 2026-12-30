using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jarvis.Core;
using Jarvis.Desktop;

internal static partial class Program
{
    static void CheckAppearance(MainWindow owner,Library db,Action pump)
    {
        AppearanceWindow Create()=>new(db){Owner=owner,ShowInTaskbar=false,ShowActivated=false,
            WindowStartupLocation=WindowStartupLocation.Manual,Left=-20000,Top=-20000};
        static void Choose(Window editor,string group,object option)=>
            ((Panel)editor.FindName(group)).Children.OfType<RadioButton>().Single(o=>Equals(o.Tag,option)).IsChecked=true;
        static void Preview(Window editor,string name)
        {
            if(Environment.GetEnvironmentVariable("JARVIS_PREVIEW") is not string dest)return;
            var image=new RenderTargetBitmap((int)editor.ActualWidth,(int)editor.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(editor);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream=File.Create(Path.Combine(dest,name+".png"));
            encoder.Save(stream);
        }
        var editor=Create();
        editor.Show();
        pump();
        Preview(editor,"appearance");
        var original=db.ReadAppearance();
        var chat=(TextBox)owner.FindName("Prompt");
        Check(Theme.IsDark && chat.FontSize==16,"Dark theme is the initial setting");
        Choose(editor,"Modes",ColorMode.Light);
        Choose(editor,"Swatches",Accent.Teal);
        Choose(editor,"Spacing",true);
        Choose(editor,"Sizes",20);
        pump();
        Preview(editor,"appearance-light");
        Check(!Theme.IsDark && chat.FontSize==20 && Theme.Current.Compact && Theme.Current.Accent==Accent.Teal,
            "Live preview applies size, spacing, theme and accent to open chat");
        Check(db.ReadAppearance()==original,"Preview does not persist until saved");
        editor.Close();pump();
        Check(Theme.Current==original && chat.FontSize==16,"Cancel reverts all appearance changes");
        var confirm=Create();
        confirm.Loaded+=(_,_)=>{
            Choose(confirm,"Modes",ColorMode.Midnight);
            Choose(confirm,"Swatches",Accent.Rose);
            ((Button)confirm.FindName("SaveButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        confirm.ShowDialog();pump();
        Check(db.ReadAppearance()==new Appearance(ColorMode.Midnight,Accent.Rose),"Save commits the selected theme");
        Preview(owner,"midnight");
        db.SaveAppearance(original);
        Theme.Apply(original);
        pump();
    }
}
