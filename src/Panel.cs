using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using System.Text;
using System.Globalization;

partial class RustWall {
 static string Home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"RustWall");
 static string Player=Path.Combine(Home,"RustWallPlayer.exe");
 static string Config=Path.Combine(Home,"playlist.cfg"),Draft=Path.Combine(Home,"draft.cfg"),State=Path.Combine(Home,"status.txt");
 static string Start=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"RustWall.lnk");
 static Window win,preview;
 static ListBox list;
 static bool test,loading=true,paused=false;
 static string note="";
 static DateTime until;
 static string[] descriptions={"Marca fondos para crear una lista o elige uno para ver sus detalles.","Elige el encuadre y cómo pasar de un fondo al siguiente.","Configura el audio del fondo.","Reduce el consumo cuando el escritorio no está a la vista.","Decide qué ocurre al iniciar sesión.","Pega un enlace de YouTube o recorta un video local."};
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr prev,string name,string text);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string name,string text);
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr h,int m,IntPtr a,IntPtr b);
 [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int cmd);
 [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
 static IntPtr Controller(){return FindWindowEx(new IntPtr(-3),IntPtr.Zero,"RustWall.Control.1",null);}
 static void Send(int n){var h=Controller();if(h!=IntPtr.Zero)PostMessage(h,0x8000+77,new IntPtr(n),IntPtr.Zero);}
 static T Get<T>(string id) where T:class{return win.FindName(id) as T;}
 static bool On(string id){return Get<System.Windows.Controls.Primitives.ToggleButton>(id).IsChecked==true;}
 static void Set(string id,bool b){Get<System.Windows.Controls.Primitives.ToggleButton>(id).IsChecked=b;}
 static void Click(string n,Action a){Get<Button>(n).Click+=delegate{try{a();}catch(Exception ex){Error(ex.Message);}};}
 static void Error(string msg){MessageBox.Show(win,msg,"RustWall",MessageBoxButton.OK,MessageBoxImage.Information);}
 static void Note(string msg){note=msg;until=DateTime.Now.AddSeconds(3);Refresh();}
 static void Refresh(){
 bool active=!test&&Controller()!=IntPtr.Zero;
 string s="Selecciona un fondo para empezar";
 if(list.Items.Count>0)s="Fondo de Windows activo";
 try{if(!test&&File.Exists(State)){var v=File.ReadAllText(State);if(active)paused=v.StartsWith("En pausa");if(active||!v.StartsWith("Reproduciendo")&&!v.StartsWith("En pausa"))s=v;}}catch(IOException){}
 Get<Button>("Pause").IsEnabled=active;
 Get<Button>("Next").IsEnabled=active&&!paused&&Items().Count(i=>i.Enabled.IsChecked==true)>1;
 Get<Button>("Pause").Content=paused?"\uE768":"\uE769";
 Get<TextBlock>("State").Text=DateTime.Now<until?note:s;
 Get<TextBlock>("State").ToolTip=Get<TextBlock>("State").Text;
 }
 class Item{
 public string FileName;
 public CheckBox Enabled;
 public Image Art=new Image{Stretch=Stretch.UniformToFill};
 public string Size;
 public ListBoxItem Row;
 public Item(string file,bool check){
 FileName=file;
 var grid=new StackPanel{Width=180};
 var frame=new Grid{Height=102,Background=Brushes.Black,ClipToBounds=true};
 frame.Children.Add(new TextBlock{Text=Path.GetExtension(file).ToUpperInvariant(),Foreground=Brushes.Gray,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
 frame.Children.Add(Art);
 Enabled=new CheckBox{IsChecked=check,ToolTip="Incluir en la lista de reproducción"};
 Enabled.Click+=delegate{list.SelectedItem=Row;Changed();};
 frame.Children.Add(new Border{Child=Enabled,Background=new SolidColorBrush(Color.FromArgb(184,18,18,26)),Width=27,Padding=new Thickness(4),CornerRadius=new CornerRadius(6),HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(6)});
 grid.Children.Add(frame);
 var info=new FileInfo(file);Size=info.Exists?(info.Length/1048576.0).ToString("0.#")+" MB":"No disponible";
 grid.Children.Add(new TextBlock{Text=Path.GetFileNameWithoutExtension(file),FontWeight=FontWeights.SemiBold,FontSize=13,TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Height=36,Margin=new Thickness(8,6,8,6)});
 Art.Loaded+=delegate{QueueArt();};
 Row=new ListBoxItem{Content=grid,Tag=this,ToolTip=file};Row.MouseDoubleClick+=delegate{list.SelectedItem=Row;Preview();};
 }}
 static IEnumerable<Item> Items(){return list.Items.Cast<ListBoxItem>().Select(x=>(Item)x.Tag);}
 static Item Selected(){return list.SelectedItem==null?null:(Item)((ListBoxItem)list.SelectedItem).Tag;}
 static void Changed(){
 if(loading)return;
 ResizeItems();int n=list.Items.Count;int i=list.SelectedIndex;
 Get<Border>("Empty").Visibility=n==0?Visibility.Visible:Visibility.Collapsed;
 Get<DockPanel>("Tools").Visibility=n==0?Visibility.Collapsed:Visibility.Visible;
 Get<TextBlock>("Count").Text=Items().Count(a=>a.Enabled.IsChecked==true)+" de "+n+" seleccionados";
 foreach(string key in new[]{"Only","Preview","Remove"})Get<Button>(key).IsEnabled=i>=0;
 Get<Button>("Up").IsEnabled=i>0;Get<Button>("Down").IsEnabled=i>=0&&i<n-1;
 Get<Button>("Apply").IsEnabled=Items().Any(a=>a.Enabled.IsChecked==true);
 if(!loading){
 string saved=Bundle();
 if(!test)Write(Draft,saved);
 SaveLibrary();Details();UpdateScreenNames();}}
 static void Write(string file,string text){
 string tmp=file+".tmp";File.WriteAllText(tmp,text,new UTF8Encoding(false));if(File.Exists(file))File.Replace(tmp,file,null);else File.Move(tmp,file);}
 static void Import(string[] paths){
 Set("Tab0",true);int count=0;
 foreach(string file in paths){
 if(!IsWallpaper(file)||!File.Exists(file)||Items().Any(a=>String.Equals(a.FileName,file,StringComparison.OrdinalIgnoreCase)))continue;
 list.Items.Add(new Item(file,true).Row);count++;}
 if(count>0){list.SelectedIndex=list.Items.Count-1;list.ScrollIntoView(list.SelectedItem);}
 Changed();Note(count>0?count+" añadidos. Pulsa Aplicar fondo.":"Elige videos o imágenes que no estén en la lista.");}
 static void AssignVideo(string file){
 if(!File.Exists(file))throw new IOException("El video ya no está disponible.");
 var chosen=Items().FirstOrDefault(i=>String.Equals(file,i.FileName,StringComparison.OrdinalIgnoreCase));
 if(chosen==null){chosen=new Item(file,true);list.Items.Add(chosen.Row);}
 foreach(var item in Items())item.Enabled.IsChecked=item==chosen;
 list.SelectedItem=chosen.Row;list.ScrollIntoView(chosen.Row);Changed();
 Note("Fondo asignado. Pulsa Aplicar fondo.");
 }
 static void Browse(){var dialog=new OpenFileDialog{Title="Añadir fondos",Filter=Filter,Multiselect=true};if(dialog.ShowDialog(win)==true)Import(dialog.FileNames);}
 static void Move(int amount){int i=list.SelectedIndex;if(i<0||i+amount<0||i+amount>=list.Items.Count)return;var item=list.SelectedItem;list.Items.RemoveAt(i);list.Items.Insert(i+amount,item);list.SelectedItem=item;list.ScrollIntoView(item);Changed();}
 static void Preview(){var item=Selected();if(item!=null)PreviewFile(item.FileName);}
 static void PreviewFile(string file,bool previewAudio=false){
 if(!File.Exists(file)){Error("Ya no se encuentra este fondo. Vuelve a añadirlo desde su nueva ubicación.");return;}
 if(preview!=null)preview.Close();
 if(IsImage(file)){
 var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.DecodePixelHeight=(int)Math.Ceiling(460*VisualTreeHelper.GetDpi(win).DpiScaleY);bitmap.UriSource=new Uri(file);bitmap.EndInit();
 preview=new Window{Owner=win,Width=760,Height=460,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title=Path.GetFileName(file),Background=Brushes.Black,Content=new Image{Source=bitmap,Stretch=Stretch.Uniform}};
 preview.Closed+=delegate{preview=null;};preview.KeyDown+=(s,e)=>{if(e.Key==Key.Escape)preview.Close();};RustFrame.Attach(preview);preview.Show();return;}
 var m=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,Volume=previewAudio?0.2:On("Audio")?Get<Slider>("Volume").Value/100:0,Stretch=System.Windows.Media.Stretch.Uniform,Source=new Uri(file)};
 preview=new Window{Owner=win,Width=700,Height=430,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title=Path.GetFileName(file),Background=Brushes.Black,Content=m};
 preview.Closed+=delegate{m.Close();preview=null;};
 m.MediaEnded+=delegate{m.Position=TimeSpan.Zero;m.Play();};
 m.MediaFailed+=delegate{if(preview!=null)preview.Close();Error("Windows no pudo reproducir este archivo. Prueba un MP4 con video H.264.");};
 preview.KeyDown+=(s,e)=>{if(e.Key==Key.Escape)preview.Close();};RustFrame.Attach(preview);preview.Show();m.Play();}
 static string Serialize(){
 var values=new[]{On("Audio")?1:0,(int)Get<Slider>("Volume").Value,On("Cut")?0:On("Fade")?1:2,(int)(Get<Slider>("Seconds").Value*1000),On("Cover")?0:On("Fit")?1:2,On("Shuffle")?1:0,On("Full")?1:0,On("Battery")?1:0,Rate(),On("ExactResume")?1:0};
 return String.Join(" ",values)+"\n"+String.Join("\n",Items().Select(i=>(i.Enabled.IsChecked==true?"1|":"0|")+i.FileName));}

 static List<string[]> displays=new List<string[]>();
 static Dictionary<string,string> profiles=new Dictionary<string,string>();
 static bool separate;
 static string current="";
 static void Detect(){
 var info=new ProcessStartInfo(Player,"--screens"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Home};
 using(var proc=Process.Start(info)){if(!proc.WaitForExit(3500))throw new Exception("No se pudieron detectar los monitores.");}
 var fresh=File.ReadAllLines(Path.Combine(Home,"screens.txt")).Select(v=>v.Split('|')).Where(v=>v.Length==7).ToList();
 if(fresh.Count>0)displays=fresh;
 if(displays.Count==0)throw new Exception("No hay pantallas disponibles.");
 }
 static bool Valid(string body){return body.Split('\n').Any(l=>l.StartsWith("1|")&&File.Exists(l.Substring(2)));}
 static string Muted(string body){return "0"+body.Substring(1);}
 static string Bundle(){
 profiles[current]=Serialize();
 foreach(var id in profiles.Keys.ToArray())if(id!=current)profiles[id]=SharedBody(profiles[id]);
 string fallback=profiles[""];
 if(separate&&!Valid(fallback))fallback=profiles.Values.FirstOrDefault(Valid)??fallback;
 return fallback+"\n@"+(separate?"separate":"mirror")+"\n"+String.Join("",profiles.Where(k=>k.Key!="").Select(k=>"@"+k.Key+"\n"+k.Value+"\n"));
 }
 static Brush Tint(bool active){return new SolidColorBrush(active?Color.FromRgb(137,38,84):Color.FromRgb(47,54,64));}
 static Dictionary<string,Button> screenFiles=new Dictionary<string,Button>();
 static void UpdateScreenNames(){
 foreach(var pair in screenFiles){
 string body;
 if(!profiles.TryGetValue(pair.Key,out body))body=profiles.ContainsKey(displays[0][0])?profiles[displays[0][0]]:profiles[""];
 var files=body.Split('\n').Where(l=>l.StartsWith("1|")).Select(l=>l.Substring(2)).ToArray();
 string text=files.Length==0?"Elegir fondo":Path.GetFileName(files[0])+(files.Length>1?" +"+(files.Length-1):"");
 var m=displays.First(d=>d[0]==pair.Key);
 var box=new StackPanel{Width=191};
 box.Children.Add(new TextBlock{Text="Pantalla "+(displays.IndexOf(m)+1)+(m[6]=="1"?" · Principal":"")+"  "+m[2]+"×"+m[3],FontSize=12,FontWeight=FontWeights.SemiBold});
 box.Children.Add(new TextBlock{Text=text,FontSize=12,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,0),Foreground=Brushes.Gainsboro});
 pair.Value.Content=box;
 pair.Value.ToolTip="Editar esta pantalla\n"+String.Join("\n",files);
 }}
 static void PickScreen(string key){
 var dialog=new OpenFileDialog{Title="Asignar fondo a pantalla "+(displays.FindIndex(m=>m[0]==key)+1),Filter=Filter};
 if(dialog.ShowDialog(win)==true){SwitchTo(key);Set("Tab0",true);AssignVideo(dialog.FileName);}}
 static void DrawScreens(){
 screenFiles.Clear();
 Get<Button>("Mirror").Background=Tint(!separate);Get<Button>("Separate").Background=Tint(separate);
 Get<Button>("Assign").Visibility=separate?Visibility.Visible:Visibility.Collapsed;
 Get<Button>("CopyMain").Visibility=separate&&current!=displays[0][0]?Visibility.Visible:Visibility.Collapsed;
 var row=Get<StackPanel>("Screens");row.Children.Clear();
 if(!separate){row.Children.Add(new TextBlock{Text="Un fondo en "+displays.Count+(displays.Count==1?" pantalla":" pantallas")+Environment.NewLine+String.Join("  ·  ",displays.Select(m=>m[2]+" × "+m[3])),TextWrapping=TextWrapping.Wrap,Foreground=Brushes.Gainsboro});return;}
 foreach(var m in displays){
 string key=m[0];var b=new Button{Margin=new Thickness(0,3,0,3),Padding=new Thickness(6,9,6,9),Background=Tint(current==key)};
 b.Click+=delegate{SwitchTo(key);};screenFiles[key]=b;row.Children.Add(b);}
 UpdateScreenNames();
 }
 static void SwitchTo(string id){
 if(!loading)profiles[current]=Serialize();
 loading=true;current=id;separate=id!="";
 if(!profiles.ContainsKey(id)){
 var first=displays[0][0];
 profiles[id]=id==first?profiles[""]:Muted(profiles.ContainsKey(first)?profiles[first]:profiles[""]);}
 ReadBody(profiles[id]);DrawScreens();loading=false;Update();Refresh();}
 static void Load(){
 Detect();
 string src=File.Exists(Draft)?Draft:Config;
 string raw=(!test&&File.Exists(src))?File.ReadAllText(src).Replace("\r",""):Serialize();
 Restore(raw);
 Set("Startup",File.Exists(Start));}
 static void Restore(string raw){
 loading=true;profiles.Clear();current="";separate=false;
 var parts=raw.Split(new[]{"\n@"},StringSplitOptions.None);profiles[""]=parts[0];
 foreach(string part in parts.Skip(1)){
 // The delimiter before the next monitor consumes the mode's trailing newline.
 if(part.Trim()=="separate"){separate=true;continue;}
 if(part.Trim()=="mirror"){separate=false;continue;}
 int pos=part.IndexOf('\n');if(pos<1)continue;
 string id=part.Substring(0,pos);
 profiles[id]=part.Substring(pos+1).TrimEnd('\n');}
 if(separate)current=displays[0][0];
 if(!profiles.ContainsKey(current))profiles[current]=profiles[""];
 LoadLibrary();ReadBody(profiles[current]);DrawScreens();}
 static void ReadBody(string body){
 var lines=body.Split('\n');
 int[] a=lines[0].Split(' ').Select(Int32.Parse).ToArray();
 Set("Audio",a[0]==1);Get<Slider>("Volume").Value=a[1];Set(new[]{"Cut","Fade","Dark"}[a[2]],true);Get<Slider>("Seconds").Value=a[3]/1000.0;
 Set(a[4]==1?"Fit":a[4]==2?"Stretch":"Cover",true);Set("Shuffle",a[5]==1);Set("Full",a[6]==1);Set("Battery",a[7]==1);SetRate(a.Length>8?a[8]:0);Set("ExactResume",a.Length>9&&a[9]==1);
 var active=new HashSet<string>(FilesIn(body,true),Paths);
 foreach(var item in Items())item.Enabled.IsChecked=active.Contains(item.FileName);
 var firstActive=Items().FirstOrDefault(i=>i.Enabled.IsChecked==true);
 if(firstActive!=null)list.SelectedItem=firstActive.Row;else if(list.Items.Count>0)list.SelectedIndex=0;}
 static void Startup(){
 if(test)return;
 if(On("Startup"))File.Copy(Path.Combine(Home,"Inicio.lnk"),Start,true);
 else if(File.Exists(Start))File.Delete(Start);}
 static void Update(){
 Get<TextBlock>("Level").Text=Get<Slider>("Volume").Value.ToString("0")+" %";
 Get<TextBlock>("FadeTime").Text=Get<Slider>("Seconds").Value.ToString("0.0")+" s";
 Get<Slider>("Seconds").IsEnabled=!On("Cut");Get<Slider>("Volume").IsEnabled=On("Audio");Changed();}
 static string Updater {get{return Path.Combine(test?AppDomain.CurrentDomain.BaseDirectory:Home,"Actualizador.exe");}}
 static void CheckUpdates(bool automatic){
 if(test)return;
 try{
 var proc=Process.Start(new ProcessStartInfo(Updater,automatic?"--auto":""){WorkingDirectory=Home,UseShellExecute=false,CreateNoWindow=true});
 proc.EnableRaisingEvents=true;
 proc.Exited+=delegate{if(!win.Dispatcher.HasShutdownStarted)win.Dispatcher.BeginInvoke(new Action(UpdateLabel));proc.Dispose();};
 }catch(Exception ex){if(!automatic)Error(ex.Message);}}
 static void UpdateLabel(){
 try{
 var version=System.Reflection.AssemblyName.GetAssemblyName(Updater).Version;
 Get<TextBlock>("Build").Text="RustWall   ·   v"+version.ToString(3);
 string state=Path.Combine(Home,"update-version.txt");
 string v=!test&&File.Exists(state)?File.ReadAllText(state).Trim():"";
 Version next;
 bool newer=v.StartsWith("v")&&Version.TryParse(v.Substring(1),out next)&&next>version;
 Get<Button>("Updates").Content=newer?"Actualizar a "+v:"Buscar actualizaciones";
 Get<TextBlock>("UpdateNote").Text=newer?"Hay una versión disponible en GitHub.":"Busca versiones en GitHub cada 12 horas.";
 }catch(Exception){Get<TextBlock>("Build").Text="Actualizaciones";}}
 static void Page(int i){
 QueueArt();
 Get<Border>("Inspector").Visibility=i==4||i==5?Visibility.Collapsed:Visibility.Visible;
 Get<Button>("Add").Visibility=i==0?Visibility.Visible:Visibility.Collapsed;
 if(i==4)UpdateLabel();if(i==5)CheckTools();
 for(int j=0;j<6;j++)if(j!=2)Get<FrameworkElement>("Page"+j).Visibility=j==i?Visibility.Visible:Visibility.Collapsed;
 Get<TextBlock>("Title").Text=Get<RadioButton>("Tab"+i).Content.ToString();Get<TextBlock>("Subtitle").Text=descriptions[i];}
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
 static async System.Threading.Tasks.Task StopEngine(){
 var handle=Controller();
 for(int i=0;i<40&&handle==IntPtr.Zero;i++){
  bool found=false;
  foreach(var proc in Process.GetProcessesByName("RustWallPlayer"))using(proc){
   try{if(proc.SessionId==Process.GetCurrentProcess().SessionId&&String.Equals(proc.MainModule.FileName,Player,StringComparison.OrdinalIgnoreCase))found=true;}catch(InvalidOperationException){}
  }
  if(!found)break;
  await System.Threading.Tasks.Task.Delay(50);handle=Controller();
 }
 if(handle!=IntPtr.Zero){
  uint pid;GetWindowThreadProcessId(handle,out pid);
  Process old=null;
  try{old=Process.GetProcessById((int)pid);}catch(ArgumentException){}
  using(old){
   Send(3);
   // The session mutex lives until process exit, longer than the control window.
   if(old!=null&&!await System.Threading.Tasks.Task.Run(()=>old.WaitForExit(8000)))
    throw new Exception("El reproductor anterior sigue cerrándose. Vuelve a aplicar el fondo.");
  }
 }
 if(Controller()!=IntPtr.Zero)throw new Exception("El reproductor sigue activo. Vuelve a intentarlo.");
 paused=false;}
 static void StartPlayer(){
 using(var p=Process.Start(new ProcessStartInfo(Player){WorkingDirectory=Home,UseShellExecute=false,CreateNoWindow=true})){}}
 static async System.Threading.Tasks.Task StartAndCheck(){
 for(int attempt=0;attempt<2;attempt++){
  StartPlayer();
  for(int i=0;i<60;i++){
   await System.Threading.Tasks.Task.Delay(50);
   if(Controller()!=IntPtr.Zero)return;
  }
  if(File.Exists(State)&&!File.ReadAllText(State).StartsWith("Preparando"))break;
 }
 throw new Exception("No se pudo iniciar el reproductor. Revisa los archivos seleccionados.");
 }
 static async void Apply(bool start,bool autoStart=false){
 if(test)return;
 if(start&&!Items().Any(i=>i.Enabled.IsChecked==true&&File.Exists(i.FileName))){Error("Selecciona al menos un fondo disponible.");return;}
 try{
 win.IsEnabled=false;
 if(preview!=null)preview.Close();
 Changed();
 if(start&&separate){foreach(var m in displays){
 if(!profiles.ContainsKey(m[0]))profiles[m[0]]=Muted(Serialize());
 if(!Valid(profiles[m[0]])){Error("Asigna un fondo a la pantalla "+(displays.IndexOf(m)+1)+" desde Biblioteca.");return;}}}
 await StopEngine();
 if(start){
 Write(Config,Bundle());Write(State,"Preparando el fondo…");
 await StartAndCheck();
 if(autoStart){
 Set("Startup",true);
 try{Startup();}finally{Set("Startup",File.Exists(Start));}
 Note("Fondo aplicado · Inicio automático activado");
 }else Note("Preparando el fondo…");
 }else{if(File.Exists(Config))File.Delete(Config);Write(State,"Fondo detenido");Note("Fondo de Windows restaurado");}
 }catch(Exception ex){Error(ex.Message);}finally{win.IsEnabled=true;}}
 static void Capture(string file){
 win.UpdateLayout();var root=(FrameworkElement)win.Content;var r=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);r.Render(root);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(r));using(var f=File.Create(file))encoder.Save(f);}
 [STAThread] static void Main(string[] args){
 if(args.Contains("--check-media")){MediaTest();return;}
 test=args.Contains("--check");if(test)Player=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"RustWallPlayer.exe");
 try{
 Directory.CreateDirectory(Home);
 bool unique; using(var mutex=new Mutex(true,"Local\\RustWall.Settings."+Environment.UserName+(test?".test":""),out unique)){
 if(!unique){var old=FindWindow(null,"RustWall");if(old!=IntPtr.Zero){ShowWindow(old,9);SetForegroundWindow(old);}return;}
 var app=new Application();
 using(var f=typeof(RustWall).Assembly.GetManifestResourceStream("Panel.xaml"))win=(Window)XamlReader.Load(f);
 RustFrame.Attach(win);
 list=Get<ListBox>("Videos");list.SelectionChanged+=delegate{Changed();};
 win.SourceInitialized+=delegate{int on=1;DwmSetWindowAttribute(new WindowInteropHelper(win).Handle,20,ref on,4);};
 for(int j=0;j<6;j++){if(j==2)continue;int i=j;Get<RadioButton>("Tab"+i).Checked+=delegate{Page(i);};}
 Click("PlayCard",Preview);Click("UseHere",()=>{var item=Selected();if(item!=null)AssignVideo(item.FileName);});
 list.SizeChanged+=delegate{ResizeItems();QueueArt();};
 LibrarySetup();MediaSetup();Click("Optimize",Optimize);Get<ComboBox>("Rate").SelectionChanged+=delegate{if(!loading)Changed();};
 Click("AutoApply",()=>Apply(true,true));
 bool ending=false;
 app.SessionEnding+=delegate{ending=true;};
 win.Closing+=(sender,e)=>{
 if(test||ending)return;
 if(!win.IsEnabled){e.Cancel=true;return;}
 // Only the applied playlist may resume. Stop removes it and keeps the draft.
 if(Controller()==IntPtr.Zero&&File.Exists(Config)){
 try{StartPlayer();}catch(Exception ex){Error(ex.Message);}
 }};
 Click("Add",Browse);Click("Choose",ChooseFolder);Click("Apply",()=>Apply(true));Click("Stop",()=>Apply(false));
 Click("Pause",()=>{Send(1);paused=!paused;Refresh();});Click("Next",()=>Send(separate?100+displays.FindIndex(m=>m[0]==current):2));
 Click("All",()=>{foreach(var item in Items())item.Enabled.IsChecked=true;Changed();});
 Click("Only",()=>{foreach(var item in Items())item.Enabled.IsChecked=item==Selected();Changed();});
 Click("Up",()=>Move(-1));Click("Down",()=>Move(1));Click("Preview",Preview);
 Click("Remove",()=>{int i=list.SelectedIndex;if(i>=0)list.Items.RemoveAt(i);list.SelectedIndex=Math.Min(i,list.Items.Count-1);Changed();});
 win.DragOver+=(s,e)=>{e.Effects=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;};
 win.Drop+=(s,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop))Import((string[])e.Data.GetData(DataFormats.FileDrop));};
 Load();
 Click("Updates",()=>CheckUpdates(false));
 UpdateLabel();
 if(!test){
 var checkTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
 checkTimer.Tick+=delegate{checkTimer.Interval=TimeSpan.FromHours(12);CheckUpdates(true);};checkTimer.Start();}
 Click("Assign",()=>PickScreen(current));
 Click("Mirror",()=>SwitchTo(""));
 Click("Separate",()=>SwitchTo(displays[0][0]));
 Click("CopyMain",()=>{var id=displays[0][0];var source=profiles.ContainsKey(id)?profiles[id]:profiles[""];if(!Valid(source)){Error("Selecciona primero un fondo en la pantalla principal.");return;}
 loading=true;ReadBody(Muted(source));loading=false;Update();Note("Lista copiada sin audio. Aplica el fondo para guardar.");});
 if(!test)SystemEvents.DisplaySettingsChanged+=delegate{win.Dispatcher.BeginInvoke(new Action(()=>{try{Detect();SwitchTo(separate&&!displays.Any(m=>m[0]==current)?displays[0][0]:current);}catch(Exception ex){Note(ex.Message);}}));};
 Page(0);loading=false;
 foreach(var n in new[]{"Seconds","Volume"})Get<Slider>(n).ValueChanged+=delegate{Update();};
 foreach(var n in new[]{"Audio","Full","Battery","ExactResume","Shuffle","Cover","Fit","Stretch","Cut","Fade","Dark"})Get<System.Windows.Controls.Primitives.ToggleButton>(n).Click+=delegate{Update();};
 Get<CheckBox>("Startup").Click+=delegate{try{Startup();Note(On("Startup")?"Inicio automático activado":"Inicio automático desactivado");}catch(Exception ex){Set("Startup",File.Exists(Start));Error(ex.Message);}};
 Update();Refresh();
 if(!test)win.Loaded+=delegate{if(root!="")Scan(root);};
 var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};timer.Tick+=delegate{Refresh();};timer.Start();
 list.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((o,e)=>QueueArt()));
 win.StateChanged+=delegate{
  if(win.WindowState==WindowState.Minimized){timer.Stop();ReleaseArt();}
  else{timer.Start();Refresh();QueueArt();}
 };
 if(test){win.ShowInTaskbar=false;win.ShowActivated=false;win.Left=-5000;win.Top=-4000;win.WindowStartupLocation=WindowStartupLocation.Manual;
 win.ContentRendered+=async delegate{Capture("library.png");Import(new[]{Path.GetFullPath("test-wall.mp4"),Path.GetFullPath("test-wall2.mp4")});await System.Threading.Tasks.Task.Delay(800);Capture("list.png");SwitchTo(displays[0][0]);if(displays.Count>1){SwitchTo(displays[1][0]);Items().First().Enabled.IsChecked=false;Set("Cover",true);Update();}Capture("screens.png");Set("Tab1",true);Capture("settings.png");Set("Tab3",true);Capture("perf.png");Set("Tab4",true);Capture("startup.png");Set("Tab5",true);ShowSource(new SourceInfo{title="Prueba de intervalo",duration=597,audio=new StreamInfo(),formats=new[]{new StreamInfo{height=720}}},false);
 Box("InTime").Text="02:04";Box("OutTime").Text="02:07.500";
 if(!Get<Button>("Export").IsEnabled||Get<ComboBox>("Resolution").SelectedIndex!=0)throw new Exception("Intervalo incorrecto");
 Capture("downloads.png");Set("Tab0",true);if(displays.Count>1){
 var first=displays[0][0];var second=displays[1][0];
 var a=Path.GetFullPath("test-wall.mp4");var b=Path.GetFullPath("test-wall2.mp4");
 AssignTo(first,a);AssignTo(second,b);if(Items().Count()!=2)throw new Exception("Biblioteca incorrecta");
 string saved=Bundle();Capture("assigned.png");SwitchTo("");Restore(saved);loading=false;
 if(Items().Count()!=2||!separate||current!=first||Items().Single(i=>i.Enabled.IsChecked==true).FileName!=a)throw new Exception("Principal incorrecta");
 SwitchTo(second);
 if(Items().Count()!=2||Items().Single(i=>i.Enabled.IsChecked==true).FileName!=b)throw new Exception("Secundaria incorrecta");
 File.WriteAllText("check.cfg",Bundle());
 SwitchTo("");Restore(Bundle());loading=false;
 if(separate)throw new Exception("Modo duplicado incorrecto");
 Restore(saved);loading=false;
 }
 if(File.Exists("still.png")&&displays.Count>1){
 string pic=Path.GetFullPath("still.png");
 AssignTo(displays[0][0],pic);await System.Threading.Tasks.Task.Delay(350);
 if(Get<CheckBox>("Audio").IsEnabled||Selected().Art.Source==null)throw new Exception("Imagen incorrecta");
 Capture("picture.png");SwitchTo(displays[1][0]);
 if(!Get<CheckBox>("Audio").IsEnabled)throw new Exception("Audio desactivado");
 Set("Audio",true);Update();string both=Bundle();Restore(both);loading=false;Update();
 if(Selected().FileName!=pic||Get<CheckBox>("Audio").IsEnabled)throw new Exception("Imagen no guardada");
 SwitchTo(displays[1][0]);if(!On("Audio"))throw new Exception("Audio no guardado");
 await System.Threading.Tasks.Task.Delay(900);Capture("video.png");}
 if(File.Exists("watch-test.txt")){
  var folder=Path.Combine(Environment.CurrentDirectory,"watch-test");
  Directory.CreateDirectory(folder);
  Scan(folder);
  await System.Threading.Tasks.Task.Delay(600);
  var sample=Path.Combine(folder,"sample.MP4");
  int before=list.Items.Count;
  File.Copy("test-wall.mp4",sample);
  await System.Threading.Tasks.Task.Delay(1400);
  bool added=list.Items.Count==before+1;
  File.Move(sample,sample+".done");
  await System.Threading.Tasks.Task.Delay(1400);
  File.WriteAllText("watch-result.txt",added&&list.Items.Count==before?"PASS":"FAIL");
 }
 File.WriteAllText("ui-ok.txt",Bundle());win.Close();};}
 app.Run(win);}
 }catch(Exception ex){if(test)File.WriteAllText("ui-error.txt",ex.ToString());else MessageBox.Show(ex.Message,"RustWall");}
 }}


partial class RustWall{
 [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
 interface Factory{[PreserveSig]int GetImage(Dim d,uint flags,out IntPtr bitmap);}
 [StructLayout(LayoutKind.Sequential)]struct Dim{public int x,y;}
 [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
 static extern int SHCreateItemFromParsingName(string file,IntPtr ctx,ref Guid id,out Factory factory);
 [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr h);
 static SemaphoreSlim artSlots=new SemaphoreSlim(2);
 static DispatcherTimer artTimer;
 static void QueueArt(){
  if(artTimer==null){
   artTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(60)};
   artTimer.Tick+=delegate{artTimer.Stop();RefreshArt();};
  }
  if(!artTimer.IsEnabled)artTimer.Start();
 }
 static void ReleaseArt(){
  if(artTimer!=null)artTimer.Stop();
  Get<Image>("Poster").Source=null;
  foreach(var item in Items()){item.Art.Tag=null;item.Art.Source=null;}
 }
 static void RefreshArt(){
  if(win.WindowState==WindowState.Minimized||win.Dispatcher.HasShutdownStarted)return;
  var selected=Selected();
  foreach(var item in Items()){
   bool visible=item==selected||test;
   if(!visible&&item.Row.IsVisible&&item.Row.IsDescendantOf(list)){
    double y=item.Row.TranslatePoint(new Point(0,0),list).Y;
    visible=y>=-2*item.Row.ActualHeight&&y<=list.ActualHeight+item.Row.ActualHeight;
   }
   if(visible)LoadArt(item);
   else{item.Art.Tag=null;item.Art.Source=null;}
  }
  Details();
 }
 static async void LoadArt(Item item){
 if(item.Art.Tag!=null)return;var request=new object();item.Art.Tag=request;
 await artSlots.WaitAsync();
 try{
 if(item.Art.Tag!=request||!list.Items.Contains(item.Row))return;
 var result=await System.Threading.Tasks.Task.Run<BitmapSource>(()=>{
 Factory f=null;IntPtr h=IntPtr.Zero;
 try{var id=typeof(Factory).GUID;
 if(SHCreateItemFromParsingName(item.FileName,IntPtr.Zero,ref id,out f)!=0)return null;
 if(f.GetImage(new Dim{x=400,y=225},8,out h)!=0||h==IntPtr.Zero)return null;
 var img=Imaging.CreateBitmapSourceFromHBitmap(h,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());img.Freeze();return img;
 }finally{if(h!=IntPtr.Zero)DeleteObject(h);if(f!=null)Marshal.ReleaseComObject(f);}
 });
 if(item.Art.Tag!=request)return;
 item.Art.Source=result;
 if(Selected()==item)Details();
 }catch(Exception){ }finally{artSlots.Release();}
 }
 static void ResizeItems(){
 double width=Math.Max(360,list.ActualWidth-26);
 double w=Math.Floor(width/Math.Max(2,Math.Floor(width/190)))-16;
 foreach(var item in Items()){var panel=(StackPanel)item.Row.Content;panel.Width=w;((Grid)panel.Children[0]).Height=Math.Round(w*9/16);}
 }
 static void Details(){
 bool hasVideo=Items().Any(i=>i.Enabled.IsChecked==true&&IsVideo(i.FileName));
 Get<TextBlock>("AudioScope").Text=(separate?"Pantalla "+(displays.FindIndex(m=>m[0]==current)+1):"Todas las pantallas")+(hasVideo?"":" · Sin videos");
 Get<CheckBox>("Audio").IsEnabled=hasVideo;
 Get<Slider>("Volume").IsEnabled=hasVideo&&On("Audio");
 Get<TextBlock>("Level").Text=hasVideo?((int)Get<Slider>("Volume").Value)+" %":"—";
 var item=Selected();Get<StackPanel>("Details").Visibility=item==null?Visibility.Collapsed:Visibility.Visible;
 if(item==null){Get<Image>("Poster").Source=null;return;}
 if(item.Art.Tag==null&&win.WindowState!=WindowState.Minimized)LoadArt(item);
 Get<Image>("Poster").Source=item.Art.Source;
 Get<TextBlock>("FullName").Text=Path.GetFileName(item.FileName);
 Get<TextBlock>("FullName").ToolTip=item.FileName;
 Get<TextBlock>("SizeInfo").Text=Path.GetExtension(item.FileName).TrimStart('.').ToUpperInvariant()+"   ·   "+item.Size;
 Get<Button>("PlayCard").Content=IsImage(item.FileName)?"\uE8B9":"\uE768";Get<Button>("UseHere").ToolTip="Reemplaza la lista del destino por este fondo. Pulsa Aplicar fondo para confirmar.";Get<Button>("UseHere").Content=separate?"Asignar a pantalla "+(displays.FindIndex(m=>m[0]==current)+1):"Usar en todas las pantallas";
 }
}
