using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using System.IO;
using System.Text.Json;

namespace SoundSplitter;

public sealed class MixerSettings
{
    public List<string> Outputs { get; set; } = new();
    public bool Initialized { get; set; }
    public bool AutoUpdate { get; set; } = true;
}

public sealed class MainWindow : Window
{
    readonly Audio audio = new();
    readonly MixerSettings settings;
    readonly string settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Sound Splitter","settings.json");
    readonly StackPanel root = new(), devices = new();
    readonly TextBlock status = new();
    readonly ComboBox addDevice = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly Brush surface = new SolidColorBrush(Color.FromRgb(32,34,47));
    readonly Brush accent = new SolidColorBrush(Color.FromRgb(161,134,255));
    List<Output> snapshot = new();
    string shape = "";
    bool busy;
    public MainWindow()
    {
        settings = Load();
        Title = "Sound Splitter by Maximilian — 0.1.0 Testversion";
        Width=1040; Height=750; MinWidth=660; MinHeight=450;
        Background = new SolidColorBrush(Color.FromRgb(20,21,30)); Foreground=Brushes.White;
        FontFamily=new FontFamily("Segoe UI"); FontSize=14;
        root.Margin=new Thickness(26);
        var scroll=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Content=scroll;
        var title=Label("Sound Splitter",30); title.FontWeight=FontWeights.SemiBold; root.Children.Add(title);
        root.Children.Add(Label("by Maximilian  ·  Windows x64  ·  0.1.0 Testversion",13,accent));
        var bar=new WrapPanel{Margin=new Thickness(0,20,0,14)};
        addDevice.Width=275; addDevice.Margin=new Thickness(0,0,8,4); bar.Children.Add(addDevice);
        bar.Children.Add(Button("+ Ausgang",()=>{ if(addDevice.SelectedItem is Output d) { settings.Outputs.Add(d.Id); Save(); Refresh(true); } }));
        bar.Children.Add(Button("Aktualisieren",()=>Refresh(true)));
        bar.Children.Add(Button("Windows-Mixer",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:apps-volume"){UseShellExecute=true})));
        var update=Button("Updates prüfen",()=>CheckUpdate(true)); bar.Children.Add(update);
        var auto=new CheckBox{Content="Automatisch aktualisieren",IsChecked=settings.AutoUpdate,Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,4)};
        auto.Checked+=(_,_)=>{settings.AutoUpdate=true;Save();};auto.Unchecked+=(_,_)=>{settings.AutoUpdate=false;Save();};bar.Children.Add(auto);
        root.Children.Add(bar);
        status.TextWrapping=TextWrapping.Wrap; status.Foreground=accent; status.Margin=new Thickness(0,0,0,16); root.Children.Add(status);
        root.Children.Add(devices);
        Loaded+=(_,_)=>{Refresh(true);timer.Start();if(settings.AutoUpdate)CheckUpdate(false);};
        timer.Tick+=(_,_)=>{if(!busy && Mouse.LeftButton!=MouseButtonState.Pressed && !AnyComboOpen(this))Refresh(false);};
        Closed+=(_,_)=>{timer.Stop();audio.Dispose();};
    }
    static bool AnyComboOpen(DependencyObject node)
    {
        if(node is ComboBox c && c.IsDropDownOpen)return true;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++) if(AnyComboOpen(VisualTreeHelper.GetChild(node,i)))return true;
        return false;
    }
    MixerSettings Load(){try{return JsonSerializer.Deserialize<MixerSettings>(File.ReadAllText(settingsFile))??new();}catch{return new();}}
    void Save(){try{Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!);File.WriteAllText(settingsFile,JsonSerializer.Serialize(settings));}catch(Exception ex){status.Text="Einstellungen konnten nicht gespeichert werden: "+ex.Message;}}
    TextBlock Label(string text,double size=14,Brush? color=null)=>new(){Text=text,FontSize=size,Foreground=color??Brushes.White,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,4)};
    Button Button(string text,Action action)
    {
        var b=new Button{Content=text,Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,0,8,4),Background=surface,Foreground=Brushes.White,BorderBrush=accent,Cursor=Cursors.Hand};
        b.Click+=(_,_)=>{try{action();}catch(Exception ex){status.Text="Aktion nicht möglich: "+ex.Message;}};return b;
    }
    Border Card(StackPanel panel)=>new(){Background=surface,CornerRadius=new CornerRadius(10),Padding=new Thickness(18),Margin=new Thickness(0,0,0,15),Child=panel};
    void Refresh(bool force)
    {
        try {
            var latest=audio.Read();
            if(!settings.Initialized && latest.Count>0) {
                try{settings.Outputs.Add(audio.DefaultId());}catch{}
                foreach(var d in latest)if(settings.Outputs.Count<2&&!settings.Outputs.Contains(d.Id))settings.Outputs.Add(d.Id);
                settings.Initialized=true;Save();
            }
            // Rebuild only when devices, sessions or values change. Never rebuild during pointer interactions.
            var fingerprint=JsonSerializer.Serialize(latest)+JsonSerializer.Serialize(settings.Outputs);
            if(!force && fingerprint==shape)return;
            shape=fingerprint;snapshot=latest;Render();
            if(force)status.Text="Bereit. Programme erscheinen, sobald Windows eine Audiositzung für sie erstellt.";
        } catch(Exception ex){status.Text="Audiogeräte konnten nicht gelesen werden: "+ex.Message;}
    }
    void Render()
    {
        var missing=snapshot.Where(o=>!settings.Outputs.Contains(o.Id)).ToList();
        string? selected=(addDevice.SelectedItem as Output)?.Id;
        addDevice.ItemsSource=missing;addDevice.DisplayMemberPath="Name";
        addDevice.SelectedItem=missing.FirstOrDefault(x=>x.Id==selected)??missing.FirstOrDefault();
        devices.Children.Clear();
        foreach(var id in settings.Outputs.Distinct())
        {
            var output=snapshot.FirstOrDefault(o=>o.Id==id);
            if(output==null){
                var offline=new StackPanel();offline.Children.Add(Label("Ausgang momentan getrennt",18,accent));
                offline.Children.Add(Button("Aus Ansicht entfernen",()=>Remove(id,null)));devices.Children.Add(Card(offline));continue;
            }
            var p=new StackPanel();
            var header=new DockPanel();
            var remove=Button("Entfernen",()=>Remove(id,output));DockPanel.SetDock(remove,Dock.Right);header.Children.Add(remove);
            header.Children.Add(Label(output.Name,21,accent));p.Children.Add(header);
            p.Children.Add(VolumeRow("Gesamtlautstärke",output.Volume,output.Muted,
                v=>audio.DeviceVolume(id,v,null),m=>audio.DeviceVolume(id,null,m)));
            p.Children.Add(Label("Programme",15,accent));
            if(output.Apps.Count==0)p.Children.Add(Label("Noch keine Audiositzungen auf diesem Ausgang.",13,Brushes.LightGray));
            foreach(var app in output.Apps)p.Children.Add(AppRow(app));
            devices.Children.Add(Card(p));
        }
        var outside=snapshot.Where(x=>!settings.Outputs.Contains(x.Id)).SelectMany(x=>x.Apps).ToList();
        if(outside.Count>0){
            var p=new StackPanel();p.Children.Add(Label("Programme auf anderen Ausgängen",19,accent));
            foreach(var app in outside)p.Children.Add(AppRow(app));devices.Children.Add(Card(p));
        }
        if(settings.Outputs.Count==0)devices.Children.Add(Label("Wähle oben ein Audiogerät und füge es hinzu.",16));
    }
    void Remove(string id,Output? output)
    {
        if(output!=null && MessageBox.Show("Ausgang aus der Ansicht entfernen? Aktive Programme werden nach Möglichkeit auf Windows-Standard zurückgesetzt.","Ausgang entfernen",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        var errors=new List<string>();
        if(output!=null)foreach(var app in output.Apps.Where(a=>!a.Pids.Contains(0u)))try{audio.Route(app,null);}catch(Exception ex){errors.Add(app.Name+": "+ex.Message);}
        if(errors.Count>0){status.Text="Ausgang nicht entfernt: "+string.Join("; ",errors);return;}
        settings.Outputs.RemoveAll(x=>x==id);Save();Refresh(true);
    }
    FrameworkElement AppRow(AudioApp app)
    {
        var p=new StackPanel{Margin=new Thickness(0,9,0,6)};
        var row=new DockPanel();
        var choices=snapshot.Where(o=>settings.Outputs.Contains(o.Id)&&o.Id!=app.DeviceId).ToList();
        choices.Insert(0,new Output("","Windows-Standard",0,false,new()));
        var route=new ComboBox{Width=215,ItemsSource=choices,DisplayMemberPath="Name",SelectedIndex=-1,IsEnabled=!app.Pids.Contains(0u),ToolTip="Zielgerät auswählen"};
        DockPanel.SetDock(route,Dock.Right);
        row.Children.Add(route);
        row.Children.Add(Label(app.Name,15));p.Children.Add(row);
        route.SelectionChanged+=(_,_)=>{
            if(route.SelectedItem is not Output target)return;
            try{audio.Route(app,target.Id==""?null:target.Id);status.Text=app.Name+" → "+target.Name+". Manche Anwendungen müssen neu gestartet werden.";}
            catch(Exception ex){status.Text="Routing fehlgeschlagen: "+ex.Message;}
            route.SelectedIndex=-1;
        };
        p.Children.Add(VolumeRow("Lautstärke",app.Volume,app.Muted,
            v=>audio.AppVolume(app,v,null),m=>audio.AppVolume(app,null,m)));
        return p;
    }
    FrameworkElement VolumeRow(string name,float initial,bool muted,Action<float> apply,Action<bool> applyMute)
    {
        var row=new Grid{Margin=new Thickness(0,5,0,12)};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(130)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(62)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(130)});
        var label=Label(name,13);row.Children.Add(label);
        var slider=new Slider{Minimum=0,Maximum=100,Value=initial*100,IsEnabled=!muted,Margin=new Thickness(8,0,8,0),VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true,Ticks=new DoubleCollection{0,25,50,75,100}};
        Grid.SetColumn(slider,1);row.Children.Add(slider);
        var percent=Label(muted?"0 %":Math.Round(slider.Value)+" %",13);Grid.SetColumn(percent,2);row.Children.Add(percent);
        Button? mute=null;
        mute=Button(muted?"Ton an":"Stumm",()=>{
            bool next=!muted;applyMute(next);muted=next;
            // Keep slider's original scalar intact; only the real mute flag changes.
            slider.IsEnabled=!muted;percent.Text=muted?"0 %":Math.Round(slider.Value)+" %";mute!.Content=muted?"Ton an":"Stumm";
        });
        mute.ToolTip="Beim Aufheben der Stummschaltung bleibt die vorherige Lautstärke erhalten.";
        Grid.SetColumn(mute,3);row.Children.Add(mute);
        slider.ValueChanged+=(_,_)=>{try{apply((float)(slider.Value/100));percent.Text=Math.Round(slider.Value)+" %";}catch(Exception ex){status.Text="Lautstärke: "+ex.Message;}};
        return row;
    }
    async void CheckUpdate(bool manual)
    {
        if(busy)return;busy=true;
        try{
            if(manual)status.Text="Suche nach stabilen Updates …";
            var update=await Updater.Find();
            if(update==null){if(manual)status.Text="Keine neuere stabile Version gefunden.";return;}
            if(manual && MessageBox.Show("Version "+update.Version+" installieren?","Update",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            status.Text="Update wird heruntergeladen und geprüft …";
            var installer=await Updater.Download(update);
            status.Text="Geprüft. Windows fordert gegebenenfalls Administratorrechte an.";
            Updater.Install(installer);Application.Current.Shutdown();
        }catch(Exception ex){if(manual)status.Text="Update nicht möglich: "+ex.Message;}
        finally{busy=false;}
    }
}
