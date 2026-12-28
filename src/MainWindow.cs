using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Text.Json;

namespace SoundSplitter;

public sealed class MixerSettings
{
    public List<string> Outputs { get; set; } = new();
    public bool ManualLayout { get; set; }
    public Dictionary<string,string> Assignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool CableMigrationDone { get; set; }
    public string? FallbackId { get; set; }
    public List<string> PendingReset { get; set; } = new();
    public bool AutoUpdate { get; set; } = true;
}

public sealed class MainWindow : Window
{
    readonly Audio audio = new();
    CableBridge? bridge;
    bool active, cableSelected, renderingFallback;
    readonly TextBlock activation = new();
    readonly ComboBox fallback = new();
    readonly Dictionary<string,string> applied = new(StringComparer.OrdinalIgnoreCase);
    readonly int ownPid=Environment.ProcessId;
    readonly MixerSettings settings;
    readonly string settingsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Sound Splitter","settings.json");
    readonly StackPanel root = new(), devices = new(), available = new();
    readonly Dictionary<string, ImageSource?> icons = new(StringComparer.OrdinalIgnoreCase);
    const string DragFormat = "SoundSplitter.AudioAppKey";
    bool dragging;
    readonly TextBlock status = new();
    readonly ComboBox addDevice = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(2) };
    readonly Brush surface = new SolidColorBrush(Color.FromRgb(32,34,47));
    readonly Brush accent = new SolidColorBrush(Color.FromRgb(161,134,255));
    List<Output> snapshot = new();
    string shape = "";
    bool busy;
    public MainWindow()
    {
        settings = Load();
        settings.Assignments = new Dictionary<string,string>(settings.Assignments ?? new Dictionary<string,string>(), StringComparer.OrdinalIgnoreCase);
        if(!settings.ManualLayout) { settings.Outputs.Clear(); settings.Assignments.Clear(); settings.ManualLayout=true; Save(); }
        settings.PendingReset ??= new();
        if(!settings.CableMigrationDone){
            // Prior versions applied all explicit assignments directly to Windows.
            // Reset those rules when inactive; retain the user's chosen layout.
            settings.PendingReset.AddRange(settings.Assignments.Keys.Where(k=>!settings.PendingReset.Contains(k,StringComparer.OrdinalIgnoreCase)));
            settings.CableMigrationDone=true;Save();
        }
        Title = "Sound Splitter by Maximilian — 0.3.0";
        Width=1000; Height=690; MinWidth=760; MinHeight=450;
        Background = new SolidColorBrush(Color.FromRgb(20,21,30)); Foreground=Brushes.White;
        FontFamily=new FontFamily("Segoe UI"); FontSize=14;
        root.Margin=new Thickness(18);
        var scroll=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Content=scroll;
        var title=Label("Sound Splitter",30); title.FontWeight=FontWeights.SemiBold; root.Children.Add(title);
        root.Children.Add(Label("by Maximilian  ·  Windows x64  ·  0.3.0 · Cable-Modus",13,accent));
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
        var mode=new StackPanel{Margin=new Thickness(0,0,0,10)};
        activation.TextWrapping=TextWrapping.Wrap;activation.Foreground=accent;activation.FontSize=14;mode.Children.Add(activation);
        var fallbackRow=new DockPanel{Margin=new Thickness(0,5,0,0)};
        var fallbackLabel=Label("Standard für freie Programme:",12,Brushes.LightGray);DockPanel.SetDock(fallbackLabel,Dock.Left);fallbackRow.Children.Add(fallbackLabel);
        fallback.Width=250;fallback.HorizontalAlignment=HorizontalAlignment.Left;fallback.DisplayMemberPath="Name";fallback.ToolTip="Nicht zugewiesener Cable-Ton wird hier ausgegeben.";
        fallbackRow.Children.Add(fallback);mode.Children.Add(fallbackRow);
        fallback.SelectionChanged+=(_,_)=>{
            if(renderingFallback)return;
            if(fallback.SelectedItem is Output d){settings.FallbackId=d.Id;Save();Refresh(true);}
        };
        root.Children.Add(Card(mode));
        var columns=new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        columns.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(240)});
        devices.Margin=new Thickness(0,0,12,0);
        columns.Children.Add(devices);
        Grid.SetColumn(available,1);columns.Children.Add(available);
        root.Children.Add(columns);
        Loaded+=(_,_)=>{Refresh(true);timer.Start();if(settings.AutoUpdate)CheckUpdate(false);};
        timer.Tick+=(_,_)=>{if(!busy && !dragging && Mouse.LeftButton!=MouseButtonState.Pressed && !AnyComboOpen(this))Refresh(false);};
        Closing+=(_,e)=>{
            if(cableSelected){e.Cancel=true;WindowState=WindowState.Minimized;status.Text="Sound Splitter läuft weiter. Wähle zum Beenden zuerst ein anderes Windows-Wiedergabegerät.";return;}
            try{ResetPending();}catch{}
        };
        Closed+=(_,_)=>{timer.Stop();StopBridge();audio.Dispose();};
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
        var b=new Button{Content=text,Padding=new Thickness(9,4,9,4),Margin=new Thickness(0,0,8,4),Background=surface,Foreground=Brushes.White,BorderBrush=accent,Cursor=Cursors.Hand};
        b.Click+=(_,_)=>{try{action();}catch(Exception ex){status.Text="Aktion nicht möglich: "+ex.Message;}};return b;
    }
    Border Card(StackPanel panel)=>new(){Background=surface,CornerRadius=new CornerRadius(10),Padding=new Thickness(12),Margin=new Thickness(0,0,0,10),Child=panel};
    void StopBridge()
    {
        if(bridge!=null){bridge.Dispose();bridge=null;}
        active=false;applied.Clear();
    }
    List<AudioApp> Sessions(string key) => snapshot.SelectMany(o=>o.Apps)
        .Where(a=>StringComparer.OrdinalIgnoreCase.Equals(a.Key,key) && !a.Pids.Contains(0u) && !a.Pids.Contains((uint)ownPid)).ToList();
    AudioApp? Combine(string key)
    {
        var list=Sessions(key);
        return list.Count==0?null:list[0] with {Pids=list.SelectMany(a=>a.Pids).Distinct().OrderBy(x=>x).ToArray()};
    }
    void ResetPending()
    {
        bool changed=false;
        foreach(var key in settings.PendingReset.Distinct(StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if(active && settings.Assignments.ContainsKey(key))continue;
            var app=Combine(key);if(app==null)continue;
            try{
                audio.Route(app,null);
                settings.PendingReset.RemoveAll(k=>StringComparer.OrdinalIgnoreCase.Equals(k,key));
                applied.Remove(key);changed=true;
            }catch(Exception ex){status.Text="Windows-Standard für "+app.Name+" nicht wiederhergestellt: "+ex.Message;}
        }
        if(changed)Save();
    }
    void ApplyAssigned()
    {
        if(!active)return;
        foreach(var entry in settings.Assignments.ToArray())
        {
            var key=entry.Key;var target=entry.Value;
            var app=Combine(key);
            if(app==null){applied.Remove(key);continue;}
            if(!settings.Outputs.Contains(target)||!snapshot.Any(o=>o.Id==target&&!CableBridge.IsCable(o.Name))){
                if(applied.Remove(key))try{audio.Route(app,null);}catch(Exception ex){status.Text=ex.Message;}
                continue;
            }
            var stamp=target+"|"+string.Join(",",app.Pids);
            if(applied.TryGetValue(key,out var last)&&last==stamp)continue;
            if(!settings.PendingReset.Contains(key,StringComparer.OrdinalIgnoreCase)){settings.PendingReset.Add(key);Save();}
            try{audio.Route(app,target);applied[key]=stamp;}
            catch(Exception ex){status.Text="Routing für "+app.Name+" fehlgeschlagen: "+ex.Message;}
        }
    }
    void SyncActivation()
    {
        string? defaultId=null;
        try{defaultId=audio.DefaultId();}catch{}
        var selected=snapshot.FirstOrDefault(x=>x.Id==defaultId);
        cableSelected=selected!=null&&CableBridge.IsCable(selected.Name);
        var physical=snapshot.Where(o=>!CableBridge.IsCable(o.Name)).ToList();
        if(!cableSelected&&selected!=null&&settings.FallbackId==null){
            settings.FallbackId=selected.Id;Save();
        }
        var dest=physical.FirstOrDefault(o=>o.Id==settings.FallbackId);
        renderingFallback=true;
        try{
            fallback.ItemsSource=physical;fallback.SelectedItem=dest;
        }finally{renderingFallback=false;}
        if(!cableSelected)
        {
            if(bridge!=null)StopBridge();
            activation.Text="Inaktiv – wähle CABLE In (VB-Audio Virtual Cable) als Windows-Wiedergabegerät.";
            ResetPending();return;
        }
        if(dest==null)
        {
            if(bridge!=null)StopBridge();
            activation.Text="Cable ausgewählt – bitte einen Standard-Ausgang für freie Programme wählen. Bis dahin ggf. kein Ton.";
            ResetPending();return;
        }
        if(bridge!=null&&(bridge.SourceId!=selected!.Id||bridge.DestinationId!=dest.Id))StopBridge();
        if(bridge?.Error!=null)
        {
            activation.Text="Cable-Weiterleitung gestört: "+bridge.Error+" – bitte anderes Windows-Wiedergabegerät auswählen.";
            active=false;ResetPending();return;
        }
        if(bridge==null)
        {
            try{bridge=new CableBridge(selected!.Id,dest.Id);}
            catch(Exception ex){active=false;activation.Text="Cable konnte nicht gestartet werden: "+ex.Message+" – bitte anderes Windows-Wiedergabegerät wählen.";ResetPending();return;}
        }
        active=true;
        activation.Text="Aktiv · freie Programme → "+dest.Name;
        ResetPending();ApplyAssigned();
    }
    void Refresh(bool force)
    {
        try {
            var latest=audio.Read();
            snapshot=latest;
            SyncActivation();
            var fingerprint=JsonSerializer.Serialize(latest)+JsonSerializer.Serialize(settings.Outputs)+JsonSerializer.Serialize(settings.Assignments)+active;
            if(!force && fingerprint==shape)return;
            shape=fingerprint;Render();
            if(force)status.Text="Ausgang hinzufügen, dann Programme aus der Seitenleiste dorthin ziehen.";
        } catch(Exception ex){status.Text="Audiogeräte konnten nicht gelesen werden: "+ex.Message;}
    }
    void Render()
    {
        var missing=snapshot.Where(o=>!settings.Outputs.Contains(o.Id)&&!CableBridge.IsCable(o.Name)).ToList();
        string? selected=(addDevice.SelectedItem as Output)?.Id;
        addDevice.ItemsSource=missing;addDevice.DisplayMemberPath="Name";
        addDevice.SelectedItem=missing.FirstOrDefault(x=>x.Id==selected);
        devices.Children.Clear();available.Children.Clear();
        foreach(var id in settings.Outputs.Distinct())
        {
            var output=snapshot.FirstOrDefault(o=>o.Id==id&&!CableBridge.IsCable(o.Name));
            var p=new StackPanel();
            var header=new DockPanel();
            var remove=Button("Entfernen",()=>Remove(id));DockPanel.SetDock(remove,Dock.Right);header.Children.Add(remove);
            header.Children.Add(Label(output?.Name??"Ausgang momentan getrennt",18,accent));p.Children.Add(header);
            if(output!=null&&active)p.Children.Add(VolumeRow("Gesamt",output.Volume,output.Muted,
                v=>audio.DeviceVolume(id,v,null),m=>audio.DeviceVolume(id,null,m)));
            var keys=settings.Assignments.Where(x=>x.Value==id).Select(x=>x.Key).ToList();
            if(keys.Count==0)p.Children.Add(Label("Programm hierher ziehen",13,Brushes.LightGray));
            foreach(var key in keys)p.Children.Add(AppRow(key,id));
            var card=Card(p);
            if(output!=null)DropTarget(card,key=>Assign(key,id));
            devices.Children.Add(card);
        }
        if(settings.Outputs.Count==0)devices.Children.Add(Label("Wähle oben ein Audiogerät und füge es hinzu.",16));
        var free=new StackPanel();free.Children.Add(Label("Verfügbare Programme",17,accent));
        free.Children.Add(Label("Zum Ausgang ziehen",12,Brushes.LightGray));
        var unassigned=snapshot.SelectMany(x=>x.Apps).Where(a=>!a.Pids.Contains(0u)&&!a.Pids.Contains((uint)ownPid)&&!settings.Assignments.ContainsKey(a.Key))
            .GroupBy(a=>a.Key,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).OrderBy(a=>a.Name).ToList();
        foreach(var app in unassigned)free.Children.Add(DragHeader(app.Key,app.Name));
        if(unassigned.Count==0)free.Children.Add(Label("Keine freien Audiositzungen",12,Brushes.LightGray));
        free.Children.Add(Label("Hierher zurückziehen: Windows-Standard",12,Brushes.LightGray));
        var freeCard=Card(free);
        DropTarget(freeCard,key=>{if(settings.Assignments.ContainsKey(key))Assign(key,null);});
        available.Children.Add(freeCard);
    }

    void DropTarget(Border card,Action<string> assign)
    {
        card.AllowDrop=true;
        card.DragOver+=(_,e)=>{e.Effects=e.Data.GetDataPresent(DragFormat)?DragDropEffects.Move:DragDropEffects.None;e.Handled=true;};
        card.Drop+=(_,e)=>{
            e.Handled=true;
            if(e.Data.GetData(DragFormat) is string key)try{assign(key);}catch(Exception ex){status.Text="Routing fehlgeschlagen: "+ex.Message;}
        };
    }

    void Assign(string key,string? target)
    {
        if(target!=null&&!settings.Outputs.Contains(target))throw new InvalidOperationException("Ausgang nicht hinzugefügt.");
        if(target==null)settings.Assignments.Remove(key);
        else settings.Assignments[key]=target;
        applied.Remove(key);
        Save();Refresh(true);
        status.Text=active?"Zuweisung gespeichert. Falls nötig, Programm neu starten.":"Zuweisung gespeichert; wird erst bei aktivem Cable-Modus angewendet.";
    }

    void Remove(string id)
    {
        var keys=settings.Assignments.Where(x=>x.Value==id).Select(x=>x.Key).ToList();
        if(keys.Count>0 && MessageBox.Show("Zugeordnete Programme auf Windows-Standard zurücksetzen?","Ausgang entfernen",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
        foreach(var key in keys){settings.Assignments.Remove(key);applied.Remove(key);}
        settings.Outputs.RemoveAll(x=>x==id);Save();Refresh(true);
    }

    FrameworkElement DragHeader(string key,string name)
    {
        var panel=new DockPanel{Margin=new Thickness(0,3,0,3),Background=Brushes.Transparent,Cursor=Cursors.Hand,ToolTip="Ziehen: "+name};
        var image=AppIcon(key);
        if(image!=null){var icon=new Image{Source=image,Width=20,Height=20,Margin=new Thickness(0,0,8,0),VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(icon,Dock.Left);panel.Children.Add(icon);}
        else {var fallback=Label("♪",18,accent);fallback.Margin=new Thickness(0,0,8,0);DockPanel.SetDock(fallback,Dock.Left);panel.Children.Add(fallback);}
        var title=Label(name,14);title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;panel.Children.Add(title);
        Point? origin=null;
        panel.PreviewMouseLeftButtonDown+=(_,e)=>origin=e.GetPosition(panel);
        panel.PreviewMouseLeftButtonUp+=(_,_)=>origin=null;
        panel.MouseLeave+=(_,_)=>{if(Mouse.LeftButton!=MouseButtonState.Pressed)origin=null;};
        panel.PreviewMouseMove+=(_,e)=>{
            if(origin is not Point p || e.LeftButton!=MouseButtonState.Pressed || dragging)return;
            var at=e.GetPosition(panel);
            if(Math.Abs(at.X-p.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y-p.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            origin=null;dragging=true;
            try{DragDrop.DoDragDrop(panel,new DataObject(DragFormat,key),DragDropEffects.Move);}
            finally{dragging=false;}
        };
        return panel;
    }

    FrameworkElement AppRow(string key,string target)
    {
        var list=Sessions(key);
        var p=new StackPanel{Margin=new Thickness(0,5,0,3)};
        var row=new DockPanel();
        var clear=Button("×",()=>Assign(key,null));clear.ToolTip="Zuordnung entfernen";clear.IsEnabled=true;DockPanel.SetDock(clear,Dock.Right);row.Children.Add(clear);
        var name=list.FirstOrDefault()?.Name??Path.GetFileNameWithoutExtension(key);
        row.Children.Add(DragHeader(key,name));p.Children.Add(row);
        if(!active){p.Children.Add(Label("Gespeichert – Cable-Modus inaktiv",12,Brushes.LightGray));return p;}
        if(list.Count==0){p.Children.Add(Label("Momentan inaktiv",12,Brushes.LightGray));return p;}
        var actual=list.Where(a=>a.DeviceId==target).ToList();
        if(actual.Count!=list.Count)p.Children.Add(Label("Aktuelle Wiedergabe noch nicht vollständig am Ziel; ggf. Programm neu starten.",12,Brushes.LightGray));
        if(actual.Count==0)return p;
        var controls=actual;
        p.Children.Add(VolumeRow("Pegel",controls[0].Volume,controls.All(a=>a.Muted),
            v=>{foreach(var app in controls)audio.AppVolume(app,v,null);},m=>{foreach(var app in controls)audio.AppVolume(app,null,m);}));
        return p;
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
    static extern uint ExtractIconEx(string file,int index,IntPtr[]? large,IntPtr[]? small,uint count);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    ImageSource? AppIcon(string path)
    {
        if(icons.TryGetValue(path,out var cached))return cached;
        ImageSource? result=null;
        if(File.Exists(path)) {
            var handles=new IntPtr[1];
            try {
                if(ExtractIconEx(path,0,null,handles,1)>0&&handles[0]!=IntPtr.Zero){
                    var image=Imaging.CreateBitmapSourceFromHIcon(handles[0],Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(24,24));
                    image.Freeze();result=image;
                }
            }catch{}finally{if(handles[0]!=IntPtr.Zero)DestroyIcon(handles[0]);}
        }
        icons[path]=result;return result;
    }

    FrameworkElement VolumeRow(string name,float initial,bool muted,Action<float> apply,Action<bool> applyMute)
    {
        var row=new Grid{Margin=new Thickness(0,3,0,5),HorizontalAlignment=HorizontalAlignment.Left};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(69)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(126)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(48)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(94)});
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
        if(busy)return;
        if(cableSelected){if(manual)status.Text="Vor dem Update bitte ein normales Windows-Wiedergabegerät wählen.";return;}
        busy=true;
        try{
            if(manual)status.Text="Suche nach stabilen Updates …";
            var update=await Updater.Find();
            if(update==null){if(manual)status.Text="Keine neuere stabile Version gefunden.";return;}
            if(manual && MessageBox.Show("Version "+update.Version+" installieren?","Update",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            status.Text="Update wird heruntergeladen und geprüft …";
            var installer=await Updater.Download(update);
            status.Text="Geprüft. Windows fordert gegebenenfalls Administratorrechte an.";
            try{var id=audio.DefaultId();if(snapshot.Any(o=>o.Id==id&&CableBridge.IsCable(o.Name))){status.Text="Vor dem Update bitte ein normales Wiedergabegerät auswählen.";return;}}catch{}
            Updater.Install(installer);Application.Current.Shutdown();
        }catch(Exception ex){if(manual)status.Text="Update nicht möglich: "+ex.Message;}
        finally{busy=false;}
    }
}
