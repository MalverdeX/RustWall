using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Ellipse=System.Windows.Shapes.Ellipse;
using System.Windows.Shell;

internal static class RustFrame {
    [System.Runtime.InteropServices.DllImport("user32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern IntPtr FindWindow(string name,string caption);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr target,int message,IntPtr pid,IntPtr window);

    static void Minimize(Window host) {
        IntPtr dock=FindWindow("RustDock.Glass.1",null);
        var handle=new System.Windows.Interop.WindowInteropHelper(host).Handle;
        if(!host.IsActive || !SystemParameters.ClientAreaAnimation || dock==IntPtr.Zero ||
           !PostMessage(dock,0x8000+92,new IntPtr(System.Diagnostics.Process.GetCurrentProcess().Id),handle)){
            SystemCommands.MinimizeWindow(host);return;
        }
        // If the dock is busy or not tracking this window, retain ordinary minimize.
        var timeout=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(115)};
        EventHandler done=null;
        done=delegate{timeout.Stop();host.StateChanged-=done;host.Closed-=done;};
        host.StateChanged+=done;host.Closed+=done;
        timeout.Tick+=delegate{done(null,EventArgs.Empty);if(host.IsVisible && host.IsActive && host.WindowState!=WindowState.Minimized)SystemCommands.MinimizeWindow(host);};
        timeout.Start();
    }
    static void FadeClose(Window host) {
        IntPtr dock=FindWindow("RustDock.Glass.1",null);
        var handle=new System.Windows.Interop.WindowInteropHelper(host).Handle;
        if(!host.IsActive || !SystemParameters.ClientAreaAnimation || dock==IntPtr.Zero ||
           !PostMessage(dock,0x8000+93,new IntPtr(System.Diagnostics.Process.GetCurrentProcess().Id),handle)){
            host.Close();return;
        }
        // Let the dock prepare its transition. The app always owns the close decision.
        var timer=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromMilliseconds(25)};
        timer.Tick+=delegate{timer.Stop();if(host.IsVisible)host.Close();};
        timer.Start();
    }
    internal static void Attach(Window host) {
        var settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RustDock","captions.txt");
        try {
            if (!File.Exists(settings) && !File.Exists(Path.Combine(Path.GetDirectoryName(settings),"RustDock.exe"))) return;
            if (File.Exists(settings) && File.ReadAllText(settings).Trim()=="off") return;
        } catch (IOException) { return; } catch (UnauthorizedAccessException) { return; }
        var chrome=new WindowChrome {
            CaptionHeight=36, ResizeBorderThickness=new Thickness(6), GlassFrameThickness=new Thickness(0),
            UseAeroCaptionButtons=false, CornerRadius=new CornerRadius(0)
        };
        host.WindowStyle=WindowStyle.None;
        WindowChrome.SetWindowChrome(host,chrome);
        var body=(UIElement)host.Content;
        host.Content=null;
        var root=new DockPanel { LastChildFill=true };
        var bar=new DockPanel {Height=38,Background=new SolidColorBrush(Color.FromRgb(30,30,38))};
        DockPanel.SetDock(bar,Dock.Top);
        var controls=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,5,7,0) };
        WindowChrome.SetIsHitTestVisibleInChrome(controls,true);
        DockPanel.SetDock(controls,Dock.Right);
        bar.Children.Add(controls);
        bar.Children.Add(new TextBlock {Text=host.Title,Foreground=Brushes.White,FontSize=13,Margin=new Thickness(16,0,10,0),
            VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
        root.Children.Add(bar);
        root.Children.Add(body);
        host.Content=root;
        var names=new[]{"Minimizar","Maximizar","Cerrar"};
        var colors=new[]{Color.FromRgb(255,189,53),Color.FromRgb(49,206,112),Color.FromRgb(255,97,94)};
        var signs=new[]{"−","+","×"};
        var labels=new TextBlock[3];
        for(int i=0;i<3;i++){
            var surface=new Grid {Background=Brushes.Transparent};
            surface.Children.Add(new Ellipse {Width=16,Height=16,Fill=new SolidColorBrush(colors[i])});
            labels[i]=new TextBlock {Text=signs[i],FontFamily=new FontFamily("Segoe UI"),FontWeight=FontWeights.Bold,FontSize=14,
                Foreground=new SolidColorBrush(Color.FromArgb(185,10,10,15)),HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Center,Opacity=0,Margin=new Thickness(0,-2,0,0)};
            surface.Children.Add(labels[i]);
            var button=new Button {Style=null,Width=34,Height=32,Content=surface,ToolTip=names[i],
                Template=new ControlTemplate(typeof(Button)){VisualTree=new FrameworkElementFactory(typeof(ContentPresenter))}};
            AutomationProperties.SetName(button,names[i]);
            controls.Children.Add(button);
            if(i==0) button.Click+=delegate{Minimize(host);};
            if(i==1){
                button.Click+=delegate{if(host.WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(host);else SystemCommands.MaximizeWindow(host);};
                host.StateChanged+=delegate{
                    var text=host.WindowState==WindowState.Maximized?"Restaurar":"Maximizar";
                    button.ToolTip=text;AutomationProperties.SetName(button,text);
                };
            }
            if(i==2) button.Click+=delegate{FadeClose(host);};
        }
        controls.MouseEnter+=delegate{foreach(var label in labels)label.Opacity=1;};
        controls.MouseLeave+=delegate{foreach(var label in labels)label.Opacity=0;};
    }
}
